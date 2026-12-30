using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using LowAegis.App.Controls;
using LowAegis.Core;

namespace LowAegis.App.Pages;

/// <summary>进程与规则页: 搜索 + CPU% 排序 + 核心卡片选择 + 文字化启用状态 + 同进程规则去重。</summary>
public sealed class ProcessRulesPage : UserControl
{
    private sealed record ProcRow(string Name, int Pid, string Cpu);
    private sealed record RuleRow(string State, string Name, string Image, string Mode, string Pins, string Range, string Live);

    private readonly DataGridView _procGrid = new();
    private readonly DataGridView _ruleGrid = new();
    private readonly TextBox _search = new() { Width = 200, PlaceholderText = "搜索进程名…" };
    private readonly ComboBox _presetBox = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 210 };
    private readonly CheckBox _sortCpu = new() { Text = "按CPU排序", Checked = true, AutoSize = true };
    private readonly CheckBox _excludeCore0 = new() { Text = "游戏域排除核0（推荐，核0留给系统）", Checked = true, AutoSize = true };
    private readonly Label _presetInfo = new() { AutoSize = true, Tag = "dim" };
    private readonly CoreSelector _coreSelector;
    private readonly System.Windows.Forms.Timer _ticker = new() { Interval = 3000 };   // v0.1.24: 2s→3s（实测 5s 时整机 CPU 约减半）
    private readonly ProcessSampler _sampler = new();

    private List<ProcessSampler.Entry> _samples = new();
    private int _lastSelPid = -1;
    private Rule? _template;    // 自定义参数后的模板（null = 每次按预设重建）
    private readonly List<int> _presetIdx = new(); // 下拉索引 → PresetCatalog 索引（跳过「手动」）
    private SplitContainer _mainSplit = null!;
    private SplitContainer _rightSplit = null!;
    private bool _mainSplitSet, _rightSplitSet;
    private Button? _applyNowBtn;
    private Label? _watchHint;
    private bool _procGridConfigured, _ruleGridConfigured;
    private Font? _stateBoldFont;
    private List<RuleRow> _boundRules = new();   // 上次绑定的规则行（没变化就不重绑）

    public ProcessRulesPage(Form host)
    {
        _coreSelector = new CoreSelector(Program.Topology);

        var hint = new Label
        {
            Text = "给游戏建调度规则：搜索/选中进程 → 选预设 → 勾选游戏核心（金核=体质最好的核）→ 添加。已建规则可「编辑…」/双击（不需要游戏在跑）。规则启用且左侧「调度运行中」时生效。",
            Dock = DockStyle.Top, Height = 26, Padding = new Padding(4, 6, 0, 0), Tag = "dim",
        };

        _mainSplit = new SplitContainer
        {
            Dock = DockStyle.Fill,
            Orientation = Orientation.Vertical,
            IsSplitterFixed = true,   // 锁定比例, 不可拖动
            FixedPanel = FixedPanel.Panel1,
        };
        _mainSplit.Panel1.Controls.Add(BuildLeft());
        _mainSplit.Panel2.Controls.Add(BuildRight());
        // 注意: 不能在建控件时直接设 SplitterDistance(此时控件还是默认小尺寸会被钳成 100px)。
        // 等控件获得真实宽度后再设一次。
        _mainSplit.SizeChanged += (_, _) =>
        {
            if (!_mainSplitSet && _mainSplit.Width >= 500)
            {
                _mainSplit.SplitterDistance = 380;
                _mainSplitSet = true;
            }
        };

        Controls.Add(_mainSplit);
        Controls.Add(hint);

        // 「手动」预设与「自定义参数…」按钮重复 → 下拉里不列它
        for (int i = 0; i < PresetCatalog.Modes.Length; i++)
        {
            if (PresetCatalog.Modes[i] == Rule.ModeCustom) continue;
            _presetIdx.Add(i);
            _presetBox.Items.Add(PresetCatalog.ModeNames[i]);
        }
        _presetBox.SelectedIndex = 0;
        _presetBox.SelectedIndexChanged += (_, _) => { _template = null; UpdatePresetInfo(); };
        UpdatePresetInfo();

        RefreshProcesses(keepSel: false);
        RefreshRules();
        _ticker.Tick += (_, _) => TickCpu();
        _ticker.Start();
        TickCpu(); // 立即首帧填充进程列表
        // 页面不可见时不采样（省 CPU/分配）；切回本页立即刷新一次
        VisibleChanged += (_, _) => { if (Visible) TickCpu(); };
        _coreSelector.SetCardEnabled(0, !_excludeCore0.Checked);
        UpdateWatchGate();
        Theme.Apply(this);
    }

    // ---- 左区: 进程 ----
    private Control BuildLeft()
    {
        var g = new GroupBox { Text = " 系统进程 ", Dock = DockStyle.Fill, Padding = new Padding(6) };

        var top = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 42, Padding = new Padding(4, 6, 0, 6) };
        var refresh = new Button { Text = "刷新", Width = 66 };
        refresh.Click += (_, _) => RefreshProcesses(keepSel: true);
        _search.TextChanged += (_, _) => RefreshProcesses(keepSel: true);
        top.Controls.AddRange(new Control[] { _search, refresh, _sortCpu });

        _procGrid.Dock = DockStyle.Fill;
        _procGrid.DataBindingComplete += (_, _) =>
        {
            if (_procGridConfigured) return;   // v0.1.24: 列配置只需一次（旧版每 2 秒重绑都重设 AutoSizeMode → 触发列宽重算）
            _procGridConfigured = true;
            foreach (DataGridViewColumn c in _procGrid.Columns)
            {
                c.HeaderText = c.Name switch { "Name" => "进程名", "Pid" => "PID", "Cpu" => "CPU %", _ => c.HeaderText };
                c.Resizable = DataGridViewTriState.False;
                switch (c.Name)
                {
                    case "Pid": c.AutoSizeMode = DataGridViewAutoSizeColumnMode.None; c.Width = 62; break;
                    case "Cpu": c.AutoSizeMode = DataGridViewAutoSizeColumnMode.None; c.Width = 84; break;
                    default: c.AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill; break;
                }
            }
        };
        g.Controls.Add(_procGrid);
        g.Controls.Add(top);
        return g;
    }

    private void RefreshProcesses(bool keepSel)
    {
        if (keepSel && _procGrid.CurrentRow?.DataBoundItem is ProcRow cur)
            _lastSelPid = cur.Pid;

        var q = _search.Text.Trim();
        var filtered = _samples.Where(r => q.Length == 0 ||
                        r.Name.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                        r.Path.Contains(q, StringComparison.OrdinalIgnoreCase));
        if (_sortCpu.Checked)
            filtered = filtered.OrderByDescending(r => r.CpuPercent);
        var rows = filtered
            .Select(r => new ProcRow(r.Name, r.Pid, r.CpuPercent.ToString("0.0") + "%"))
            .ToList();

        _procGrid.DataSource = null;
        _procGrid.DataSource = rows;

        if (_lastSelPid >= 0)
        {
            foreach (DataGridViewRow row in _procGrid.Rows)
            {
                if (row.DataBoundItem is ProcRow r && r.Pid == _lastSelPid)
                {
                    row.Selected = true;
                    _procGrid.CurrentCell = row.Cells[0];
                    break;
                }
            }
        }
    }

    private static readonly bool PerfLog = Environment.GetEnvironmentVariable("LOWAEGIS_PERF") == "1";

    private void TickCpu()
    {
        if (!Visible) return;   // 隐藏页不采样（v0.1.24: 省掉每 2 秒的全进程采样/重绑）
        var swPerf = System.Diagnostics.Stopwatch.StartNew();
        _samples = _sampler.Sample();
        long tSample = swPerf.ElapsedMilliseconds;
        RefreshProcesses(keepSel: true);
        long tProc = swPerf.ElapsedMilliseconds;
        RefreshRules(); // 回读状态每 2 秒刷新
        if (PerfLog)
        {
            var me = System.Diagnostics.Process.GetCurrentProcess();
            long gc = GC.GetTotalMemory(false);
            L.Info($"perf tick: total {swPerf.ElapsedMilliseconds}ms = sample {tSample} + procGrid {tProc - tSample} + ruleGrid {swPerf.ElapsedMilliseconds - tProc}; ws={me.WorkingSet64 / 1048576}MB priv={me.PrivateMemorySize64 / 1048576}MB gc={gc / 1048576}MB");
            me.Dispose();
        }
    }

    private void PickSelectedProcess()
    {
        if (_procGrid.CurrentRow?.DataBoundItem is not ProcRow item) return;
        string mode = CurrentMode();
        Rule rule = _template != null
            ? RuleCustomDialog.Clone(_template)
            : (PresetCatalog.Build(Program.Topology, mode) ?? new Rule { Mode = mode });
        rule.Name = item.Name;
        rule.Image = item.Name;
        rule.Path = _samples.FirstOrDefault(s => s.Pid == item.Pid)?.Path ?? "";
        rule.Enabled = true;
        rule.Cpus = _coreSelector.SelectedLps;

        var (ok, err) = rule.Validate(Program.Topology);
        if (!ok)
        {
            MessageBox.Show("规则无法创建：" + err + "\n（请检查勾选的核心是否包含锚定核）", "LowAegis",
                MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        // 同一进程只保留一条规则: 已存在 → 就地替换(不会动其它进程的规则)
        int idx = Program.Store.Games.FindIndex(r =>
            string.Equals(r.Image, item.Name, StringComparison.OrdinalIgnoreCase));
        if (idx >= 0)
        {
            Program.Store.Games[idx] = rule;
            L.Info($"已更新规则(同进程替换): {item.Name} ({PresetCatalog.ModeNames[CurrentPresetIndex()]})");
        }
        else
        {
            Program.Store.Games.Add(rule);
            L.Info($"已添加规则: {item.Name} ({PresetCatalog.ModeNames[CurrentPresetIndex()]})");
        }
        Program.Store.Save();
        RefreshRules();
        Program.Engine?.ApplyNow();
    }

    /// <summary>打开自定义参数对话框，改完后「添加」按自定义模板建规则。</summary>
    private void CustomizeTemplate()
    {
        string mode = CurrentMode();
        var t = _template != null
            ? RuleCustomDialog.Clone(_template)
            : (PresetCatalog.Build(Program.Topology, mode) ?? new Rule { Mode = mode });
        if (_template == null)
        {
            // v0.1.33: 新建「自定义参数」的默认值：四个优先级取可设置的最高档，复核周期 10 秒。
            // 编辑已有规则 / 再次打开已自定义的模板时不动这些值。
            PriorityOptions.ApplyHighest(t);
            t.VerifySeconds = 10;
        }
        using var dlg = new RuleCustomDialog(t, Program.Topology, _coreSelector.SelectedLps);
        if (dlg.ShowDialog(this) != DialogResult.OK) return;
        _template = dlg.Result;
        _presetInfo.Text = $"已自定义：主核 {(dlg.Result.First >= 0 ? "CPU" + dlg.Result.First : "无")}，" +
                           $"副核 {(dlg.Result.Second >= 0 ? "CPU" + dlg.Result.Second : "无")}，" +
                           $"钉核 {(dlg.Result.Pin ? "开" : "关")}{(dlg.Result.PinSecondary ? "+副" : "")}，" +
                           $"硬亲和 {(dlg.Result.Strong ? "开" : "关")}，NoBoost {(dlg.Result.NoBoost ? "开" : "关")}，" +
                           $"CPU优先级 {dlg.Result.Cpu}，IO {dlg.Result.Io}（点「添加」生效）";
    }

    // ---- 右区: 核心选择 + 规则 ----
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
        _rightSplit.Panel2.Controls.Add(BuildRulePanel());
        _rightSplit.SizeChanged += (_, _) =>
        {
            if (!_rightSplitSet && _rightSplit.Height >= 450)
            {
                _rightSplit.SplitterDistance = 360;
                _rightSplitSet = true;
            }
        };
        return _rightSplit;
    }

    private Control BuildCorePanel()
    {
        var g = new GroupBox { Text = " 游戏核心选择（每张卡=一颗物理核，两行=主/SMT 线程） ", Dock = DockStyle.Fill, Padding = new Padding(6) };

        var top = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 42, Padding = new Padding(4, 6, 0, 6) };
        var preset = new Label { Text = "预设:", AutoSize = true, Margin = new Padding(0, 5, 0, 0) };
        var add = new Button { Text = "添加(当前选择)", Width = 118 };
        add.Click += (_, _) => PickSelectedProcess();
        var custom = new Button { Text = "自定义参数…", Width = 110 };
        custom.Click += (_, _) => CustomizeTemplate();
        top.Controls.AddRange(new Control[] { preset, _presetBox, custom, add });

        var mid = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 30, Padding = new Padding(4, 4, 0, 2) };
        mid.Controls.Add(_excludeCore0);
        _excludeCore0.CheckedChanged += (_, _) =>
            _coreSelector.SetCardEnabled(0, !_excludeCore0.Checked);
        // v0.1.30: 删掉「网游建议(CS2) / 3A建议(异环)」两个快捷按钮，换成文字建议
        mid.Controls.Add(new Label
        {
            Text = "建议：网游（单CCD）核心范围不含 CPU0、1（2–15）；3A 用全核（0–15）。",
            AutoSize = true, Tag = "dim", Margin = new Padding(12, 5, 0, 0),
        });

        var info = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 24, Padding = new Padding(4, 4, 0, 0) };
        info.Controls.Add(_presetInfo);

        _coreSelector.Dock = DockStyle.Fill;
        g.Controls.Add(_coreSelector);
        g.Controls.Add(info);
        g.Controls.Add(mid);
        g.Controls.Add(top);
        return g;
    }

    private Control BuildRulePanel()
    {
        var g = new GroupBox { Text = " 已建规则 ", Dock = DockStyle.Fill, Padding = new Padding(6) };

        var top = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 46, Padding = new Padding(4, 6, 0, 8) };
        var edit = new Button { Text = "编辑…", Width = 66 };
        edit.Click += (_, _) => EditRule();
        var del = new Button { Text = "删除", Width = 66 };
        del.Click += (_, _) => DeleteRule();
        var toggle = new Button { Text = "启用/停用", Width = 88 };
        toggle.Click += (_, _) => ToggleRule();
        var apply = new Button { Text = "立即应用", Width = 88 };
        apply.Click += (_, _) => ApplyNowClicked();
        _applyNowBtn = apply;
        top.Controls.AddRange(new Control[] { edit, del, toggle, apply });
        _watchHint = new Label { AutoSize = true, Margin = new Padding(12, 10, 0, 0) };
        top.Controls.Add(_watchHint);
        UpdateWatchGate();

        _ruleGrid.Dock = DockStyle.Fill;
        _ruleGrid.CellDoubleClick += (_, e) => { if (e.RowIndex >= 0) EditRule(); };
        _ruleGrid.DataBindingComplete += (_, _) =>
        {
            if (_ruleGridConfigured) return;   // v0.1.24: 只配置一次
            _ruleGridConfigured = true;
            foreach (DataGridViewColumn c in _ruleGrid.Columns)
            {
                c.AutoSizeMode = c.Name switch
                {
                    "State" or "Pins" or "Live" => DataGridViewAutoSizeColumnMode.AllCells,
                    _ => DataGridViewAutoSizeColumnMode.Fill,
                };
            }
        };
        _ruleGrid.CellFormatting += (_, e) =>
        {
            if (e.ColumnIndex < 0 || e.Value is not string s) return;
            string col = _ruleGrid.Columns[e.ColumnIndex].Name;
            if (col == "State")
            {
                e.CellStyle!.ForeColor = s == "启用" ? Theme.Green : Theme.Gray2;
                // v0.1.24: 缓存粗体字体（旧版每次绘制都 new Font → 每 2 秒重绘都泄漏 GDI 对象）
                _stateBoldFont ??= new Font(_ruleGrid.Font, FontStyle.Bold);
                e.CellStyle.Font = _stateBoldFont;
            }
            else if (col == "Live")
            {
                e.CellStyle!.ForeColor = s.StartsWith("✓") ? Theme.Green
                    : s.StartsWith("⚠") ? Color.FromArgb(255, 165, 61)
                    : Theme.TextDim;
            }
        };
        g.Controls.Add(_ruleGrid);
        g.Controls.Add(top);
        return g;
    }

    // ---- 规则操作 ----
    private void RefreshRules()
    {
        string? selImage = (_ruleGrid.CurrentRow?.DataBoundItem as RuleRow)?.Image;
        var live = Program.Engine?.GetLiveStatus() ?? new List<RuleEngine.LiveStatus>();
        var list = new List<RuleRow>();
        foreach (var r in Program.Store.Games)
        {
            string pins = "";
            if (r.First >= 0) pins += $"主{r.First}";
            if (r.Second >= 0) pins += $" 副{r.Second}";
            if (r.Third >= 0) pins += $" 三{r.Third}";
            if (r.Fourth >= 0) pins += $" 四{r.Fourth}";
            var st = live.FirstOrDefault(x => string.Equals(x.Image, r.Image, StringComparison.OrdinalIgnoreCase));
            string liveText;
            if (st == null)
                liveText = Program.Store.Watching ? "未运行" : "调度未开";
            else if (!st.HasVerify)
                liveText = "运行中 · 已应用(待复核)";
            else if (st.VerifiedOk)
                liveText = $"✓ 已生效 · 主LP{st.MainLp} · TID {st.MainTid}";
            else
                liveText = $"⚠ 不一致×{st.MismatchCount} · 自动修复中";
            list.Add(new RuleRow(
                r.Enabled ? "启用" : "停用",
                r.Name,
                r.Image,
                ModeDisplay(r.Mode),
                pins.Trim(),
                $"{r.Cpus.Length} 线程",
                liveText));
        }
        // v0.1.24: 内容没变就不重绑（旧版每次清空 DataSource 重绑 → 列宽/选择/重绘全来一遍）
        if (_boundRules.Count == list.Count && _boundRules.SequenceEqual(list)) return;
        _boundRules = list;
        _ruleGrid.DataSource = list;
        if (selImage != null)
        {
            foreach (DataGridViewRow row in _ruleGrid.Rows)
            {
                if (row.DataBoundItem is RuleRow rr && rr.Image == selImage)
                {
                    row.Selected = true;
                    _ruleGrid.CurrentCell = row.Cells[0];
                    break;
                }
            }
        }
    }

    private Rule? SelectedRule()
    {
        if (_ruleGrid.CurrentRow?.DataBoundItem is not RuleRow row) return null;
        return Program.Store.Games.FirstOrDefault(r => r.Image == row.Image);
    }

    /// <summary>编辑已建规则（不需要游戏在运行）：同一个「自定义参数」对话框 + 内嵌「核心范围」页（CoreSelector）。
    /// 自包含：不动主页面的核心选择；对话框里改了核心勾选会实时更新锚点下拉，确定时已 Validate。</summary>
    private void EditRule()
    {
        var r = SelectedRule();
        if (r == null) return;

        using var dlg = new RuleCustomDialog(RuleCustomDialog.Clone(r), Program.Topology, r.Cpus, showCoreSelector: true);
        dlg.Text = "编辑调度规则 — " + r.Name;
        if (dlg.ShowDialog(this) != DialogResult.OK) return;

        var edited = dlg.Result;
        int idx = Program.Store.Games.IndexOf(r);
        if (idx < 0) return;
        Program.Store.Games[idx] = edited;
        Program.Store.Save();
        L.Info($"已编辑规则: {edited.Name}");
        RefreshRules();
        Program.Engine?.ApplyNow();
    }

    private void DeleteRule()
    {
        var r = SelectedRule();
        if (r == null) return;
        Program.Store.Games.Remove(r);
        Program.Store.Save();
        L.Info("已删除规则: " + r.Name);
        RefreshRules();
    }

    private void ToggleRule()
    {
        var r = SelectedRule();
        if (r == null) return;
        r.Enabled = !r.Enabled;
        Program.Store.Save();
        L.Info($"规则 {(r.Enabled ? "启用" : "停用")}: {r.Name}");
        RefreshRules();
        if (Program.Engine?.ApplyNow() != true)
            L.Info("调度已暂停（总开关关闭）：规则改动已保存，但不会应用到系统");
    }

    /// <summary>左侧总开关变化后由 MainForm 调用：刷新「立即应用」可用性与闸门提示。</summary>
    public void OnWatchingChanged() => UpdateWatchGate();

    private void UpdateWatchGate()
    {
        bool on = Program.Store.Watching;
        if (_applyNowBtn != null) _applyNowBtn.Enabled = on;
        if (_watchHint != null)
        {
            _watchHint.Text = on
                ? "总开关：调度运行中 — 规则会生效"
                : "总开关：调度已暂停 — 启用/编辑只保存，不会应用到系统";
            _watchHint.ForeColor = on ? Theme.TextDim : Color.FromArgb(255, 165, 61);
        }
    }

    /// <summary>「立即应用」= 让引擎立刻跑一轮（不等启动延迟；「仅手动」规则此时才生效）。总开关暂停时不可用。</summary>
    private void ApplyNowClicked()
    {
        if (!Program.Store.Watching)
        {
            MessageBox.Show("调度已暂停（总开关关闭）。\n请先点左侧「点击开始调度」，规则才会应用。", "LowAegis",
                MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }
        Program.Engine?.ApplyNow();
    }

    private void UpdatePresetInfo()
    {
        string mode = CurrentMode();
        _presetInfo.Text = PresetDesc(mode);
        _presetInfo.ForeColor = Theme.TextDim;
    }

    private static string ModeDisplay(string mode) =>
        mode == Rule.ModeCustom
            ? "自定义"
            : PresetCatalog.ModeNames[Math.Max(0, Array.IndexOf(PresetCatalog.Modes, mode))];

    private int CurrentPresetIndex() => _presetIdx[_presetBox.SelectedIndex];

    private string CurrentMode() => PresetCatalog.Modes[CurrentPresetIndex()];

    /// <summary>CS2「轻量」建议：CPU2–15（14 LP，排除核0 留给系统）→ 勾上「游戏域排除核0」再应用建议范围。</summary>
    private void ApplyOnlineAdvice()
    {
        _excludeCore0.Checked = true;
        _coreSelector.SelectedLps = CoreAdvisor.ForOnlineGameLight(Program.Topology).GameLps;
    }

    internal void RefreshAll()
    {
        RefreshProcesses(keepSel: false);
        RefreshRules();
        ApplyOnlineAdvice();
    }

    private static string PresetDesc(string mode) => mode switch
    {
        Rule.ModeBalance => "均衡: 游戏6优选核+后台其余核, 主核钉金核, 轻干预",
        Rule.ModeBoost => "性能: 6优选核, 关动态提升+动态调优, 适合网游冲帧",
        Rule.ModeAnchor => "主核锚定: 主线程独占金核, 最激进单核保帧",
        Rule.ModeSteady => "单CCD稳帧: 除核0外全部7核, 稳定优先",
        Rule.ModeQuad => "双CCD稳帧: CCD0除核0外7核, 适合3A多线程",
        Rule.ModeCs2Single => "特调 CS2·单CCD（轻量）: CPU2–15（14 LP，核0留系统）+ 主线程钉金核 CPU6 + 副8/三2/四4 只设 Ideal 软提示（不钉核）+ 硬亲和/NoBoost/HIGH/IO3 + 复核10s",
        Rule.ModeCs2Dual => "特调 CS2·双CCD: 游戏锁CCD0+后台推CCD1, 6核游戏域",
        Rule.ModeEndfieldSingle => "特调 异环·单CCD（实测最优）: 全16LP + 主线程钉金核 CPU6 + 副8/三2/四4 只设 Ideal 软提示（不钉核）+ 硬亲和/NoBoost/HIGH/IO3 + 复核10s",
        Rule.ModeEndfieldDual => "特调 异环·双CCD: 游戏独占CCD0+后台推CCD1, 治跨CCD掉帧",
        _ => "自定义: 手动参数",
    };
}
