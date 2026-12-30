using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Forms;
using LowAegis.App.Controls;
using LowAegis.Core;

namespace LowAegis.App.Pages;

/// <summary>后台分流页: 后台进程分到独立核组（可选仅游戏运行时启用）。</summary>
public sealed class BackgroundPage : UserControl
{
    // v0.1.28: 改成 class + Pick 属性 → DataGridView 自动生成一个「选」复选框列（不用按 Ctrl 就能多选）
    private sealed class ProcRow
    {
        public bool Pick { get; set; }
        public string Name { get; set; } = "";
        public int Pid { get; set; }
        public string Cpu { get; set; } = "";
    }
    private readonly HashSet<int> _pickedPids = new();   // 跨 2 秒刷新保留勾选（按 PID 记）
    // v0.1.33: 成员行也支持「选」列多选（批量改参数 / 批量移出），按 Rule.Id 保留勾选
    private sealed class MemberRow
    {
        public string Id { get; set; } = "";
        public bool Pick { get; set; }
        public string Name { get; set; } = "";
        public string Image { get; set; } = "";
        public string Cpus { get; set; } = "";
        public string Params { get; set; } = "";
    }
    private readonly HashSet<string> _pickedMemberIds = new();

    private readonly BufferedDataGridView _procGrid = new();
    private readonly DataGridView _memberGrid = new();
    private readonly TextBox _search = new() { Width = 110, PlaceholderText = "搜索进程名…" };
    private readonly CheckBox _onlyGames = new() { Text = "仅游戏运行时启用", Checked = true, AutoSize = true };
    private readonly CheckBox _sortCpu = new() { Text = "按CPU排序", AutoSize = true, Checked = false };
    private readonly Label _coreInfo = new() { AutoSize = true, Margin = new Padding(12, 10, 0, 0), Tag = "dim" };
    private readonly CoreSelector _coreSelector;
    private readonly System.Windows.Forms.Timer _ticker = new() { Interval = 2000 };
    private readonly ProcessSampler _sampler = new();
    private List<ProcessSampler.Entry> _samples = new();
    /// <summary>当前绑定到 _procGrid 的行；用于在进程集合/排序未变时只做单元格增量更新。</summary>
    private List<ProcRow> _procRows = new();
    private SplitContainer _mainSplit = null!;
    private SplitContainer _rightSplit = null!;
    private bool _mainSplitSet, _rightSplitSet;

    public BackgroundPage(Form host)
    {
        _coreSelector = new CoreSelector(Program.Topology);

        var hint = new Label
        {
            Text = "① 左侧搜索并勾选进程 →「加入后台组」；② 右侧勾核心 →「把所选核心应用到全部成员」。\r\n" +
                   "③ 成员行勾「选」可多选 →「自定义参数…」批量修改，或「移出所选」批量移出（双击单个编辑）。列表默认按进程名排序；「仅游戏运行时启用」= 只在游戏进程运行时生效。",
            Dock = DockStyle.Top, Height = 64, Padding = new Padding(4, 6, 0, 0), Tag = "dim",
        };

        _mainSplit = new SplitContainer
        {
            Dock = DockStyle.Fill,
            Orientation = Orientation.Vertical,
            IsSplitterFixed = true,
            FixedPanel = FixedPanel.Panel1,
        };
        _mainSplit.Panel1.Controls.Add(BuildLeft());
        _mainSplit.Panel2.Controls.Add(BuildRight());
        _mainSplit.SizeChanged += (_, _) =>
        {
            if (!_mainSplitSet && _mainSplit.Width >= 500)
            {
                _mainSplit.SplitterDistance = 320;
                _mainSplitSet = true;
            }
        };

        Controls.Add(_mainSplit);
        Controls.Add(hint);
        RefreshMembers();
        _coreSelector.SelectionChanged += UpdateCoreInfo;   // 先订阅，再赋初值 → 信息文字才会跟上
        _coreSelector.SelectedLps = Program.Store.Group.Cpus;
        UpdateCoreInfo();
        // 让复选框反映已有成员的 Timing（否则重启后显示与实际不一致）
        if (Program.Store.Background.Count > 0)
            _onlyGames.Checked = Program.Store.Background[0].Timing == 1;
        _ticker.Tick += (_, _) => TickCpu();
        _ticker.Start();
        TickCpu();
        VisibleChanged += (_, _) => { if (Visible) TickCpu(); };
        Theme.Apply(this);
    }

    // ---- 左: 进程 ----
    private Control BuildLeft()
    {
        var g = new GroupBox { Text = " 系统进程 ", Dock = DockStyle.Fill, Padding = new Padding(6) };
        var top = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 36, Padding = new Padding(4, 6, 0, 0) };
        var refresh = new Button { Text = "刷新", Width = 66 };
        refresh.Click += (_, _) => RefreshProcesses(keepSel: true);
        var add = new Button { Text = "加入后台组", Width = 96 };
        add.Click += (_, _) => AddSelected();
        _search.TextChanged += (_, _) => RefreshProcesses(keepSel: true);
        top.Controls.AddRange(new Control[] { _search, refresh, add });

        var top2 = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 32, Padding = new Padding(4, 2, 0, 2) };
        var all = new Button { Text = "全选当前列表", Width = 110 };
        all.Click += (_, _) => PickAllVisible();
        var none = new Button { Text = "清空选择", Width = 80 };
        none.Click += (_, _) => { _pickedPids.Clear(); RefreshProcesses(keepSel: false); };
        _sortCpu.CheckedChanged += (_, _) => RefreshProcesses(keepSel: true);
        top2.Controls.AddRange(new Control[] { all, none, _sortCpu });

        _procGrid.Dock = DockStyle.Fill;
        _procGrid.SelectionMode = DataGridViewSelectionMode.FullRowSelect;   // 整行高亮；多选用「选」列复选框
        _procGrid.DataBindingComplete += (_, _) =>
        {
            foreach (DataGridViewColumn c in _procGrid.Columns)
            {
                c.HeaderText = c.Name switch { "Pick" => "选", "Name" => "进程名", "Pid" => "PID", "Cpu" => "CPU %", _ => c.HeaderText };
                c.Resizable = DataGridViewTriState.False;
                switch (c.Name)
                {
                    case "Pick": c.AutoSizeMode = DataGridViewAutoSizeColumnMode.None; c.Width = 36; break;
                    case "Pid": c.AutoSizeMode = DataGridViewAutoSizeColumnMode.None; c.Width = 62; break;
                    case "Cpu": c.AutoSizeMode = DataGridViewAutoSizeColumnMode.None; c.Width = 84; break;
                    default: c.AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill; break;
                }
            }
        };
        // 绑定 CheckBox 列必须立刻 Commit，否则勾选只在“编辑中”、DataBoundItem 的 Pick 还是旧值，
        // 2 秒刷新重建 ProcRow 时就会被还原成未勾 → 勾一直“勾不住”。
        _procGrid.CurrentCellDirtyStateChanged += (_, _) =>
        {
            if (_procGrid.IsCurrentCellDirty)
                _procGrid.CommitEdit(DataGridViewDataErrorContexts.Commit);
        };
        // v0.1.28: 不依赖 DataGridView 的绑定 CheckBox 编辑/commit（该控件在此场景点不上）。
        // 点「选」列任意处 → 自己翻转 _pickedPids，再按它重建行（Pick 值来自这个集合）。
        _procGrid.CellClick += (_, e) =>
        {
            if (e.RowIndex < 0 || e.ColumnIndex < 0) return;
            if (_procGrid.Columns[e.ColumnIndex].Name != "Pick") return;
            if (_procGrid.Rows[e.RowIndex].DataBoundItem is not ProcRow p) return;
            if (!_pickedPids.Remove(p.Pid)) _pickedPids.Add(p.Pid);
            RefreshProcesses(keepSel: true);
        };
        _procGrid.CellValueChanged += (_, e) =>
        {
            if (e.RowIndex < 0 || e.ColumnIndex < 0) return;
            if (_procGrid.Columns[e.ColumnIndex].Name != "Pick") return;
            if (_procGrid.Rows[e.RowIndex].DataBoundItem is ProcRow p)
            {
                bool picked = Convert.ToBoolean(_procGrid.Rows[e.RowIndex].Cells[e.ColumnIndex].Value);
                p.Pick = picked;
                if (picked) _pickedPids.Add(p.Pid); else _pickedPids.Remove(p.Pid);
            }
        };
        g.Controls.Add(_procGrid);
        g.Controls.Add(top2);
        g.Controls.Add(top);
        return g;
    }

    /// <summary>勾选当前过滤结果里的所有进程（配合搜索使用，如搜 chrome 后一键全选）。</summary>
    private void PickAllVisible()
    {
        foreach (DataGridViewRow row in _procGrid.Rows)
            if (row.DataBoundItem is ProcRow p) _pickedPids.Add(p.Pid);
        RefreshProcesses(keepSel: false);
    }

    private void RefreshProcesses(bool keepSel)
    {
        // v0.1.28: 刷新时【不再恢复行选中/CurrentCell】——那会把滚动条强行拉回选中的行。
        // 多选靠「选」列复选框（_pickedPids，按 PID），与行选中无关。
        // 改为记录并恢复滚动位置；默认按进程名稳定排序，勾「按CPU排序」才按占用降序。
        int topIndex = 0;
        if (_procGrid.RowCount > 0) topIndex = Math.Max(0, _procGrid.FirstDisplayedScrollingRowIndex);

        var q = _search.Text.Trim();
        var filtered = _samples
            .Where(r => q.Length == 0 ||
                        r.Name.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                        r.Path.Contains(q, StringComparison.OrdinalIgnoreCase));
        if (_sortCpu.Checked)
            filtered = filtered.OrderByDescending(r => r.CpuPercent);
        else
            filtered = filtered.OrderBy(r => r.Name, StringComparer.OrdinalIgnoreCase).ThenBy(r => r.Pid);
        var rows = filtered
            .Select(r => new ProcRow { Name = r.Name, Pid = r.Pid, Cpu = r.CpuPercent.ToString("0.0") + "%", Pick = _pickedPids.Contains(r.Pid) })
            .ToList();

        // v0.1.36: 默认按名称排序时，进程集合与顺序在绝大多数 2 秒刷新里都不变，只有 CPU% 在变。
        // 旧版每次都 DataSource=null → DataSource=rows，重建所有行并恢复滚动条；滚动到底部时
        // DataGridView 会短暂重绘出一条白色底边（实测每 2 秒闪一帧）。这里改为只更新发生变化的
        // 单元格；只有进程增减、搜索过滤或「按CPU排序」导致顺序变化时才真正重绑。
        if (SameProcRows(rows))
        {
            UpdateProcCells(rows);
            return;
        }

        // v0.1.36: 即使需要重绑（按CPU排序导致顺序变化、进程增减），也在一次 WM_SETREDRAW
        // 暂停/恢复之间完成“换数据源 + 恢复滚动位置”。否则 DataGridView 会把中间态
        // （只画了部分行/滚动条在顶部）提交到屏幕，呈现为底部白条和瞬间跳动。
        bool suspendPaint = _procGrid.IsHandleCreated;
        if (suspendPaint) N.SendMessage(_procGrid.Handle, N.WM_SETREDRAW, IntPtr.Zero, IntPtr.Zero);
        try
        {
            _procRows = rows;
            _procGrid.DataSource = rows;
            if (topIndex > 0 && _procGrid.RowCount > 0)
            {
                try { _procGrid.FirstDisplayedScrollingRowIndex = Math.Min(topIndex, _procGrid.RowCount - 1); } catch { }
            }
        }
        finally
        {
            if (suspendPaint)
            {
                N.SendMessage(_procGrid.Handle, N.WM_SETREDRAW, new IntPtr(1), IntPtr.Zero);
                _procGrid.Invalidate();
                _procGrid.Update();
            }
        }
    }

    /// <summary>新采样结果与当前表格的进程集合及顺序是否完全一致（按 PID + 进程名判断）。</summary>
    private bool SameProcRows(List<ProcRow> rows)
    {
        if (_procRows.Count != rows.Count || _procGrid.Rows.Count != rows.Count) return false;
        for (int i = 0; i < rows.Count; i++)
        {
            if (_procRows[i].Pid != rows[i].Pid ||
                !string.Equals(_procRows[i].Name, rows[i].Name, StringComparison.Ordinal))
                return false;
        }
        return true;
    }

    /// <summary>
    /// 只更新变化单元格，不重绑数据源。CPU% 每 2 秒变化，其余列/勾选基本不变；
    /// 原地赋 Cell.Value 只重绘对应单元格，滚动位置、选中行和底部边线都保持不动。
    /// </summary>
    private void UpdateProcCells(List<ProcRow> rows)
    {
        for (int i = 0; i < rows.Count; i++)
        {
            var src = rows[i];
            var dst = _procRows[i];
            if (dst.Pick != src.Pick)
            {
                dst.Pick = src.Pick;
                var cell = _procGrid.Rows[i].Cells["Pick"];
                if (cell.Value is not bool b || b != src.Pick) cell.Value = src.Pick;
            }
            if (!string.Equals(dst.Cpu, src.Cpu, StringComparison.Ordinal))
            {
                dst.Cpu = src.Cpu;
                var cell = _procGrid.Rows[i].Cells["Cpu"];
                if (!string.Equals(cell.Value as string, src.Cpu, StringComparison.Ordinal))
                    cell.Value = src.Cpu;
            }
        }
    }

    private void TickCpu()
    {
        if (!Visible) return;   // 隐藏页不采样（v0.1.24）
        _samples = _sampler.Sample();
        RefreshProcesses(keepSel: true);
    }

    private void AddSelected()
    {
        // v0.1.28: 用左侧「选」列的复选框多选（不用按 Ctrl）；全选当前列表按钮也可
        var items = new List<ProcRow>();
        foreach (DataGridViewRow row in _procGrid.Rows)
            if (row.DataBoundItem is ProcRow r && r.Pick) items.Add(r);
        if (items.Count == 0)
        {
            MessageBox.Show("请先在左侧勾选要加入后台组的进程「选」列（可多选；也可用「全选当前列表」）。", "LowAegis");
            return;
        }

        var cores = _coreSelector.SelectedLps;
        if (cores.Length == 0)
        {
            MessageBox.Show("请先在右侧「后台核选择」里勾选要给后台程序用的核心，再点「加入后台组」。", "LowAegis");
            return;
        }

        int added = 0, skipGame = 0, skipDup = 0;
        var names = new List<string>();
        foreach (var item in items)
        {
            if (Program.Store.Games.Any(r => r.Image.Equals(item.Name, StringComparison.OrdinalIgnoreCase))) { skipGame++; continue; }
            if (Program.Store.Background.Any(r => r.Image.Equals(item.Name, StringComparison.OrdinalIgnoreCase))) { skipDup++; continue; }
            var rule = new Rule
            {
                Name = item.Name,
                Image = item.Name,
                Path = _samples.FirstOrDefault(s => s.Pid == item.Pid)?.Path ?? "",
                Enabled = true,
                Cpus = cores,
                Cpu = 0,
                Memory = 1,     // v0.1.32 后台默认：内存 极低
                Io = 0,         // IO 极低
                Gpu = 0,        // GPU 空闲
                EcoQoS = true,  // 效率模式启用
                ReviewLeads = false, // v0.1.34: 后台规则没有锚点/钉核，不需要线程角色复核（否则引擎每秒枚举全部线程）
                Timing = _onlyGames.Checked ? 1 : 0,
                Mode = Rule.ModeCustom,
            };
            Program.Store.Background.Add(rule);
            added++;
            names.Add(item.Name);
        }

        foreach (var it in items) _pickedPids.Remove(it.Pid);
        RefreshProcesses(keepSel: false);

        if (added > 0)
        {
            Program.Store.Save();
            L.Info($"已加入后台组: {added} 个进程 [{string.Join(", ", names)}]，核心 {LpSyntax.Format(cores)}");
            RefreshMembers();
            Program.Engine?.ApplyNow();
            var extra = (skipDup > 0 || skipGame > 0) ? $"\n跳过：已在后台组 {skipDup} 个、是游戏规则 {skipGame} 个。" : "";
            MessageBox.Show($"已加入后台组 {added} 个进程，核心 {LpSyntax.Format(cores)}。" + extra, "LowAegis");
        }
        else if (skipDup > 0 || skipGame > 0)
        {
            MessageBox.Show($"没有新增成员（已在后台组 {skipDup} 个、是游戏规则 {skipGame} 个）。", "LowAegis");
        }
    }

    // ---- 右: 后台核 + 成员 ----
    private Control BuildRight()
    {
        _rightSplit = new SplitContainer
        {
            Dock = DockStyle.Fill,
            Orientation = Orientation.Horizontal,
            IsSplitterFixed = true,
            FixedPanel = FixedPanel.Panel1,
        };
        _rightSplit.Panel1.Controls.Add(BuildCorePanel());
        _rightSplit.Panel2.Controls.Add(BuildMemberPanel());
        _rightSplit.SizeChanged += (_, _) =>
        {
            if (!_rightSplitSet && _rightSplit.Height >= 450)
            {
                _rightSplit.SplitterDistance = 330;
                _rightSplitSet = true;
            }
        };
        return _rightSplit;
    }

    private Control BuildCorePanel()
    {
        var g = new GroupBox { Text = " 后台核选择 ", Dock = DockStyle.Fill, Padding = new Padding(6) };
        var top = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 36, Padding = new Padding(4, 6, 0, 0) };
        var save = new Button { Text = "把所选核心应用到全部成员", Width = 200 };
        save.Click += (_, _) => ApplyToGroup();
        top.Controls.Add(save);
        top.Controls.Add(_coreInfo);

        _coreSelector.Dock = DockStyle.Fill;
        g.Controls.Add(_coreSelector);
        g.Controls.Add(top);
        return g;
    }

    private void ApplyToGroup()
    {
        var cores = _coreSelector.SelectedLps;
        if (cores.Length == 0)
        {
            MessageBox.Show("请先在「后台核选择」里勾选要给后台程序用的核心。", "LowAegis",
                MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }
        var n = Program.Store.Background.Count;
        if (n == 0)
        {
            MessageBox.Show("后台组还没有成员：请先在左侧选中进程，点「加入后台组」，再回来应用核心。", "LowAegis",
                MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }
        Program.Store.Group.Cpus = cores;
        foreach (var r in Program.Store.Background) r.Cpus = cores;
        Program.Store.Save();
        L.Info($"后台组核心已更新: {LpSyntax.Format(cores)}（{n} 个成员）");
        RefreshMembers();   // v0.1.28: 旧版没刷新 → 成员表看不出变化
        var applied = Program.Engine?.ApplyNow() == true;
        MessageBox.Show($"已把核心 {LpSyntax.Format(cores)} 应用到全部 {n} 个后台成员。" +
                        (applied ? "\n已立即应用。" : Program.Store.Watching ? "\n已保存。" : "\n调度已暂停：开启调度后生效。"),
                        "LowAegis", MessageBoxButtons.OK, MessageBoxIcon.Information);
    }

    private void UpdateCoreInfo()
    {
        var cores = _coreSelector?.SelectedLps ?? Array.Empty<int>();
        string shown = cores.Length == 0 ? "未勾选" : LpSyntax.Format(cores);
        _coreInfo.Text = $"当前所选核心：{shown}（{cores.Length} 线程） · 后台组成员 {Program.Store.Background.Count} 个";
    }

    private Control BuildMemberPanel()
    {
        var g = new GroupBox { Text = " 后台组成员 ", Dock = DockStyle.Fill, Padding = new Padding(6) };
        var top = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 36, Padding = new Padding(4, 6, 0, 0) };
        top.Controls.Add(_onlyGames);
        _onlyGames.CheckedChanged += (_, _) =>
        {
            foreach (var r in Program.Store.Background)
            {
                r.Timing = _onlyGames.Checked ? 1 : 0;
            }
            Program.Store.Save();
            RefreshMembers();
            Program.Engine?.ApplyNow();
        };
        var all = new Button { Text = "全选当前列表", Width = 110 };
        all.Click += (_, _) => PickAllMembers();
        var none = new Button { Text = "清空选择", Width = 80 };
        none.Click += (_, _) => { _pickedMemberIds.Clear(); RefreshMembers(); };
        var custom = new Button { Text = "自定义参数…", Width = 104 };
        custom.Click += (_, _) => EditSelectedParams();
        var remove = new Button { Text = "移出所选", Width = 80 };
        remove.Click += (_, _) => RemoveSelected();
        var clear = new Button { Text = "清空全部", Width = 80 };
        clear.Click += (_, _) =>
        {
            Program.Store.Background.Clear();
            _pickedMemberIds.Clear();
            Program.Store.Save();
            L.Info("后台组已清空");
            RefreshMembers();
            Program.Engine?.ApplyNow();
        };
        top.Controls.AddRange(new Control[] { all, none, custom, remove, clear });

        _memberGrid.Dock = DockStyle.Fill;
        // 勾选由 CellClick 自己翻转（与系统进程列表同一套做法），避免数据绑定 CheckBox 的编辑/Commit 问题
        _memberGrid.ReadOnly = true;
        _memberGrid.SelectionMode = DataGridViewSelectionMode.FullRowSelect;
        _memberGrid.CellClick += (_, e) =>
        {
            if (e.RowIndex < 0 || e.ColumnIndex < 0) return;
            if (_memberGrid.Columns[e.ColumnIndex].Name != "Pick") return;
            if (_memberGrid.Rows[e.RowIndex].DataBoundItem is not MemberRow m) return;
            if (!_pickedMemberIds.Remove(m.Id)) _pickedMemberIds.Add(m.Id);
            RefreshMembers();
        };
        _memberGrid.CellDoubleClick += (_, e) =>
        {
            if (e.RowIndex < 0 || e.ColumnIndex < 0) return;
            if (_memberGrid.Columns[e.ColumnIndex].Name == "Pick") return;
            if (_memberGrid.Rows[e.RowIndex].DataBoundItem is not MemberRow m) return;
            var rule = Program.Store.Background.FirstOrDefault(x => x.Id == m.Id);
            if (rule != null) OpenParamsDialog(new List<Rule> { rule });   // 双击只编辑这一行
        };
        _memberGrid.DataBindingComplete += (_, _) =>
        {
            foreach (DataGridViewColumn c in _memberGrid.Columns)
            {
                if (c.Name == "Id") { c.Visible = false; continue; }
                c.HeaderText = c.Name switch
                {
                    "Pick" => "选", "Name" => "名称", "Image" => "进程", "Cpus" => "核心范围", "Params" => "自定义参数", _ => c.HeaderText,
                };
                c.Resizable = DataGridViewTriState.False;
                switch (c.Name)
                {
                    case "Pick": c.AutoSizeMode = DataGridViewAutoSizeColumnMode.None; c.Width = 36; break;
                    case "Cpus": c.AutoSizeMode = DataGridViewAutoSizeColumnMode.AllCells; break;
                    default: c.AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill; break;
                }
                if (c.Name == "Name") c.FillWeight = 60;
                else if (c.Name == "Image") c.FillWeight = 110;
                else if (c.Name == "Params") c.FillWeight = 160;
            }
        };
        g.Controls.Add(_memberGrid);
        g.Controls.Add(top);
        return g;
    }

    private void RefreshMembers()
    {
        // v0.1.33: 多选按 Rule.Id 保留；刷新后勾选还在。只清掉已不存在的成员。
        int topIndex = 0;
        if (_memberGrid.RowCount > 0) topIndex = Math.Max(0, _memberGrid.FirstDisplayedScrollingRowIndex);
        var live = Program.Store.Background.Select(r => r.Id).ToHashSet();
        _pickedMemberIds.RemoveWhere(id => !live.Contains(id));

        _memberGrid.DataSource = null;
        var rows = new List<MemberRow>();
        foreach (var r in Program.Store.Background)
        {
            rows.Add(new MemberRow
            {
                Id = r.Id,
                Pick = _pickedMemberIds.Contains(r.Id),
                Name = r.Name,
                Image = r.Image,
                Cpus = r.Cpus.Length == 0 ? "未设置" : $"{LpSyntax.Format(r.Cpus)}（{r.Cpus.Length} 线程）",
                Params = PriorityOptions.Summary(r),
            });
        }
        _memberGrid.DataSource = rows;
        if (topIndex > 0 && _memberGrid.RowCount > 0)
        {
            try { _memberGrid.FirstDisplayedScrollingRowIndex = Math.Min(topIndex, _memberGrid.RowCount - 1); } catch { }
        }
        UpdateCoreInfo();
    }

    private void PickAllMembers()
    {
        foreach (var r in Program.Store.Background) _pickedMemberIds.Add(r.Id);
        RefreshMembers();
    }

    /// <summary>按钮用：优先取成员列表勾选的行（可多选）；一个都没勾则取当前行（兼容单个操作）。</summary>
    private List<Rule> SelectedMemberRules()
    {
        var picked = Program.Store.Background.Where(r => _pickedMemberIds.Contains(r.Id)).ToList();
        if (picked.Count > 0) return picked;
        if (_memberGrid.CurrentRow?.DataBoundItem is MemberRow row)
        {
            var r = Program.Store.Background.FirstOrDefault(x => x.Id == row.Id);
            if (r != null) return new List<Rule> { r };
        }
        return new List<Rule>();
    }

    private void RemoveSelected()
    {
        var targets = SelectedMemberRules();
        if (targets.Count == 0)
        {
            MessageBox.Show("请先在成员列表里勾选要移出的成员（可多选），或点选一行再点「移出所选」。", "LowAegis",
                MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }
        var names = targets.Select(r => r.Name).ToList();
        foreach (var r in targets)
        {
            Program.Store.Background.Remove(r);
            _pickedMemberIds.Remove(r.Id);
        }
        Program.Store.Save();
        L.Info($"已移出后台组: {targets.Count} 个 [{string.Join(", ", names)}]");
        RefreshMembers();
        Program.Engine?.ApplyNow();
    }

    /// <summary>按钮：编辑勾选的一个/多个成员（没有勾选则按当前行）。</summary>
    private void EditSelectedParams()
    {
        var targets = SelectedMemberRules();
        if (targets.Count == 0)
        {
            MessageBox.Show("请先在成员列表里勾选一个或多个成员（或点选一行），再点「自定义参数…」。", "LowAegis",
                MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }
        OpenParamsDialog(targets);
    }

    /// <summary>批量编辑：以第一个成员为基准显示，确定后把四优先级与效率模式统一写入全部 targets。</summary>
    private void OpenParamsDialog(List<Rule> targets)
    {
        var first = targets[0];
        using var dlg = new BackgroundPriorityDialog(first, targets.Count);
        if (dlg.ShowDialog(FindForm()) != DialogResult.OK) return;
        foreach (var r in targets)
        {
            dlg.ApplyTo(r);
            L.Info($"后台成员参数已更新: {r.Name} [{PriorityOptions.Summary(r)}]");
        }
        Program.Store.Save();
        RefreshMembers();
        var applied = Program.Engine?.ApplyNow() == true;
        var names = targets.Count == 1 ? targets[0].Name : $"{targets.Count} 个成员";
        MessageBox.Show($"已保存 {names} 的自定义参数。\n{PriorityOptions.Summary(first)}" +
                        (targets.Count > 1 ? $"\n（以上参数已统一应用到全部 {targets.Count} 个所选成员）" : "") +
                        (applied ? "\n已立即应用。" : Program.Store.Watching ? "\n已保存。" : "\n调度已暂停：开启调度后生效。"),
                        "LowAegis", MessageBoxButtons.OK, MessageBoxIcon.Information);
    }
}
