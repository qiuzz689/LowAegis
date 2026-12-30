using System;
using System.Linq;
using System.Windows.Forms;
using LowAegis.App.Controls;
using LowAegis.Core;

namespace LowAegis.App.Pages;

/// <summary>热隔离页: 引导预留(ReservedCpuSets) + 运行时动态摘核(class168)；核心选择与规则页一致（含 CCD/主/SMT 快捷按钮）。</summary>
public sealed class IsolationPage : UserControl
{
    private readonly CoreSelector _coreSelector;
    private readonly CheckedListBox _markedList = new() { Dock = DockStyle.Fill, CheckOnClick = true, IntegralHeight = false };
    private readonly System.Collections.Generic.List<Rule> _markedRules = new();
    private readonly Button _refreshMarkedBtn = new() { Text = "刷新规则列表", Width = 110 };
    private bool _fillingMarked;
    private readonly Label _dynStatus = new() { AutoSize = true, ForeColor = Theme.TextDim };
    private readonly Button _activateBtn = new() { Text = "保存并应用", Width = 140 };
    private readonly Button _releaseBtn = new() { Text = "关闭所有热隔离", Width = 130 };
    private readonly System.Windows.Forms.Timer _statusTimer = new() { Interval = 1500 };
    private readonly Button _writeReserveBtn = new() { Text = "写入引导预留(重启生效)", Width = 170 };
    private readonly Button _clearReserveBtn = new() { Text = "清除引导预留", Width = 120 };

    public IsolationPage(Form host)
    {
        _coreSelector = new CoreSelector(Program.Topology);

        var root = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, Padding = new Padding(8) };
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 62));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 38));

        // 上: 核心选择
        var coreGroup = new GroupBox
        {
            Text = " 核心选择（勾选要保留给游戏的核心，下方两个功能共用此选择） ",
            Dock = DockStyle.Fill, Padding = new Padding(6),
        };
        _coreSelector.Dock = DockStyle.Fill;
        coreGroup.Controls.Add(_coreSelector);
        root.Controls.Add(coreGroup, 0, 0);

        // 下: 左 引导预留 / 右 动态隔离
        var bottom = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2 };
        bottom.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        bottom.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));

        var left = new GroupBox { Text = "引导预留（重启后生效 · ReservedCpuSets）", Dock = DockStyle.Fill };
        var lhint = new Label
        {
            Text = "选中的核心在重启后从系统调度中保留给游戏区使用。写前自动备份原值，可随时清除恢复。",
            Dock = DockStyle.Top, Height = 40, Tag = "dim",
        };
        var lbtns = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 40 };
        lbtns.Controls.Add(_writeReserveBtn);
        lbtns.Controls.Add(_clearReserveBtn);
        left.Controls.Add(lhint);
        left.Controls.Add(lbtns);

        var right = new GroupBox { Text = "动态热隔离（运行时 · NtSetSystemInformation 168）", Dock = DockStyle.Fill };
        var rgrid = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, Padding = new Padding(6) };
        rgrid.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        rgrid.RowStyles.Add(new RowStyle(SizeType.Absolute, 110));
        rgrid.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        rgrid.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        rgrid.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        rgrid.Controls.Add(new Label
        {
            Text = "标记游戏（从已有调度规则里勾选，可多选）：勾选的进程运行时才摘核，退出自动释放。",
            AutoSize = true, Tag = "dim",
        }, 0, 0);
        _markedList.ItemCheck += (_, _) =>
        {
            if (_fillingMarked) return;
            BeginInvoke((Action)SyncMarkedFromList);
        };
        rgrid.Controls.Add(_markedList, 0, 1);
        var btns = new FlowLayoutPanel { AutoSize = true };
        btns.Controls.Add(_activateBtn);
        btns.Controls.Add(_releaseBtn);
        btns.Controls.Add(_refreshMarkedBtn);
        rgrid.Controls.Add(btns, 0, 2);
        rgrid.Controls.Add(_dynStatus, 0, 3);
        rgrid.Controls.Add(new Label
        {
            Text = "说明：摘核 = 把保留核心从系统级 CPU 集移除，其他进程无法调度到这些核心，游戏经规则独占。",
            AutoSize = true, Tag = "dim",
        }, 0, 4);
        right.Controls.Add(rgrid);

        bottom.Controls.Add(left, 0, 0);
        bottom.Controls.Add(right, 1, 0);
        root.Controls.Add(bottom, 0, 1);

        Controls.Add(root);
        var hint = new Label
        {
            Text = "热隔离：选好保留核心 → 点「保存并应用」→ 只有标记的游戏运行时才自动摘核（内核级），退出自动释放；没游戏运行不隔离。",
            Dock = DockStyle.Top, Height = 26, Padding = new Padding(4, 6, 0, 0), Tag = "dim",
        };
        Controls.Add(hint);

        _writeReserveBtn.Click += (_, _) => WriteReserve();
        _clearReserveBtn.Click += (_, _) => ClearReserve();
        _activateBtn.Click += (_, _) => SaveApply();
        _releaseBtn.Click += (_, _) => CloseAll();
        _refreshMarkedBtn.Click += (_, _) => RefreshMarkedList();

        RefreshMarkedList();

        // 预填：优先用上次「保存并应用」的核心（每次打开一致）
        if (Program.Store.IsoCores.Length > 0)
        {
            _coreSelector.SelectedLps = Program.Store.IsoCores;
        }
        else
        {
            var cur = Program.Isolation?.ReadBootReservation();
            if (cur is { Length: > 0 })
                _coreSelector.SelectedLps = cur;
        }

        UpdateStatus();
        _statusTimer.Tick += (_, _) => { if (Visible) UpdateStatus(); };
        _statusTimer.Start();
        VisibleChanged += (_, _) => { if (Visible) UpdateStatus(); };
        Theme.Apply(this);
        _dynStatus.ForeColor = Theme.Accent;
    }

    /// <summary>标记游戏列表 = 已有调度规则的进程（Games.Image）；勾选状态来自 Store.Marked。</summary>
    private void RefreshMarkedList()
    {
        _fillingMarked = true;
        try
        {
            _markedRules.Clear();
            _markedList.Items.Clear();
            var marked = new System.Collections.Generic.HashSet<string>(
                (Program.Store.Marked ?? "").Split(new[] { ',', '，', ';', ' ' }, StringSplitOptions.RemoveEmptyEntries)
                    .Select(s => s.Trim()).Where(s => s.Length > 0),
                StringComparer.OrdinalIgnoreCase);
            foreach (var g in Program.Store.Games)
            {
                if (g == null || string.IsNullOrWhiteSpace(g.Image)) continue;
                _markedRules.Add(g);
                string text = g.Image.Trim();
                if (!string.IsNullOrWhiteSpace(g.Name) && !g.Name.Trim().Equals(g.Image.Trim(), StringComparison.OrdinalIgnoreCase))
                    text += "  —  " + g.Name.Trim();
                if (!g.Enabled) text += "   [规则未启用]";
                _markedList.Items.Add(text, marked.Contains(g.Image.Trim()));
            }
            if (_markedRules.Count == 0)
                _markedList.Items.Add("（还没有调度规则 — 请先到「进程与规则」添加）");
        }
        finally { _fillingMarked = false; }
    }

    /// <summary>把勾选结果写回 Store.Marked（与旧 Marked 的逗号分隔格式一致，watcher 不用改）。</summary>
    private void SyncMarkedFromList()
    {
        var imgs = new System.Collections.Generic.List<string>();
        for (int i = 0; i < _markedRules.Count && i < _markedList.Items.Count; i++)
            if (_markedList.GetItemChecked(i)) imgs.Add(_markedRules[i].Image.Trim());
        Program.Store.Marked = string.Join(",", imgs.Distinct(StringComparer.OrdinalIgnoreCase));
        Program.Store.Save();
    }

    private string[] CheckedMarked()
    {
        var imgs = new System.Collections.Generic.List<string>();
        for (int i = 0; i < _markedRules.Count && i < _markedList.Items.Count; i++)
            if (_markedList.GetItemChecked(i)) imgs.Add(_markedRules[i].Image.Trim());
        return imgs.Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
    }

    private void UpdateStatus()
    {
        if (Program.Store.IsoArmed && Program.Store.IsoCores.Length > 0)
        {
            _dynStatus.Text = Program.Isolation?.IsDynamicActive == true
                ? "动态隔离：已激活（标记进程运行中，已摘核）"
                : Program.Store.Watching
                    ? "已保存 · 仅标记进程运行时才隔离生效"
                    : "已保存 · 调度已暂停（总开关关），开启调度后才会隔离";
        }
        else
        {
            _dynStatus.Text = "动态隔离：未启用（选好核心 → 保存并应用）";
        }
        _dynStatus.ForeColor = Theme.Accent;
    }

    /// <summary>保存核心选择与标记名单（持久化）；只有标记进程运行时 watcher 才会激活隔离。</summary>
    private void SaveApply()
    {
        var lps = _coreSelector.SelectedLps;
        if (lps.Length == 0)
        {
            MessageBox.Show("请先勾选要保留给游戏的核心。", "LowAegis");
            return;
        }
        var marked = CheckedMarked();
        if (marked.Length == 0)
        {
            MessageBox.Show("请先在上面勾选要标记的调度规则进程（还没有规则的话，先到「进程与规则」添加）——只有它运行时才会热隔离生效。", "LowAegis");
            return;
        }
        Program.Store.Marked = string.Join(",", marked);
        Program.Store.IsoCores = lps;
        Program.Store.IsoArmed = true;
        Program.Store.Save();
        L.Info($"热隔离已保存: 保留 {lps.Length} 个 LP，标记游戏 {Program.Store.Marked} 运行时自动生效");
        UpdateStatus();
        MessageBox.Show($"已保存并应用。\n只有指定进程（{Program.Store.Marked}）运行且左侧「调度运行中」时才会热隔离生效，退出自动释放。", "LowAegis");
    }

    /// <summary>关闭所有热隔离：立即释放动态摘核，并停用自动隔离（下次「保存并应用」才重新启用）。</summary>
    private void CloseAll()
    {
        var (ok, msg) = Program.Isolation!.ReleaseDynamic();
        Program.Store.IsoArmed = false;
        Program.Store.Save();
        L.Info(ok ? "已关闭所有热隔离" : "关闭热隔离时释放异常: " + msg);
        UpdateStatus();
    }

    private int[] CheckedLps() => _coreSelector.SelectedLps;

    private void WriteReserve()
    {
        var (ok, msg) = Program.Isolation!.WriteBootReservation(CheckedLps());
        MessageBox.Show(msg, "LowAegis", MessageBoxButtons.OK,
            ok ? MessageBoxIcon.Information : MessageBoxIcon.Warning);
    }

    private void ClearReserve()
    {
        var (ok, msg) = Program.Isolation!.ClearBootReservation();
        MessageBox.Show(msg, "LowAegis", MessageBoxButtons.OK,
            ok ? MessageBoxIcon.Information : MessageBoxIcon.Warning);
        _coreSelector.SelectedLps = Array.Empty<int>();
    }
}
