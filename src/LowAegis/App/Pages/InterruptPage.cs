using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using LowAegis.Core;

namespace LowAegis.App.Pages;

/// <summary>选择中断核心范围（按 CPU 勾选，不用掩码）。</summary>
public sealed class CoreRangeDialog : Form
{
    private readonly List<CheckBox> _boxes = new();
    public ulong Mask { get; private set; }

    public CoreRangeDialog(CpuTopology t, ulong initial)
    {
        Text = "选择中断核心范围";
        Width = 790;
        Height = 430;
        StartPosition = FormStartPosition.CenterParent;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;

        // 固定 8 个一行：双CCD 32 线程 = 4 行，单CCD 16 线程 = 2 行
        const int cols = 8;
        var ordered = t.Cpus.OrderBy(c => c.Index).ToArray();
        int rows = Math.Max(1, (ordered.Length + cols - 1) / cols);
        var grid = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            AutoScroll = true,
            Padding = new Padding(8),
            ColumnCount = cols,
            RowCount = rows,
        };
        for (int i = 0; i < cols; i++) grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f / cols));
        for (int r = 0; r < rows; r++) grid.RowStyles.Add(new RowStyle(SizeType.Absolute, 30));
        // 尾部空白填充行: 让多余空间被它吸收, 避免最后一行 CPU 被拉到很远处
        grid.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        grid.RowCount = rows + 1;
        for (int i = 0; i < ordered.Length; i++)
        {
            var c = ordered[i];
            var cb = new CheckBox { Text = $"CPU{c.Index}", Dock = DockStyle.Fill, Tag = c.Index };
            cb.Checked = (initial & (1UL << c.Index)) != 0;
            _boxes.Add(cb);
            grid.Controls.Add(cb, i % cols, i / cols);
        }

        var quick = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, Padding = new Padding(6, 6, 0, 2) };
        void Q(string txt, Func<ulong> m) { var b = new Button { Text = txt, AutoSize = true }; b.Click += (_, _) => SetMask(m()); quick.Controls.Add(b); }
        Q("CCD0", () => MaskOfCcd(t, 0));
        Q("CCD1", () => MaskOfCcd(t, 1));
        Q("CCD0 除核0", () => MaskOfCcd(t, 0) & ~3UL);
        Q("全选", () => t.AllMask());
        Q("清空", () => 0UL);

        var okCancel = new FlowLayoutPanel { Dock = DockStyle.Bottom, FlowDirection = FlowDirection.RightToLeft, Height = 46, Padding = new Padding(8) };
        var ok = new Button { Text = "确定", Width = 84 };
        ok.Click += (_, _) => { Mask = CurrentMask(); DialogResult = DialogResult.OK; Close(); };
        var cancel = new Button { Text = "取消", Width = 84 };
        cancel.Click += (_, _) => { DialogResult = DialogResult.Cancel; Close(); };
        okCancel.Controls.Add(ok);
        okCancel.Controls.Add(cancel);
        AcceptButton = ok;
        CancelButton = cancel;

        var hint = new Label
        {
            Text = "勾选允许处理该设备中断的 CPU（可全不选 = 清除、恢复默认）；可用快捷按钮。",
            Dock = DockStyle.Top, Height = 26, Padding = new Padding(6, 4, 0, 0), Tag = "dim",
        };

        Controls.Add(grid);
        Controls.Add(quick);
        Controls.Add(okCancel);
        Controls.Add(hint);
        Theme.Apply(this);
    }

    private static ulong MaskOfCcd(CpuTopology t, int ccd)
    {
        ulong m = 0;
        foreach (var c in t.Cpus.Where(c => c.CcdIndex == ccd)) m |= 1UL << c.Index;
        return m;
    }

    private ulong CurrentMask()
    {
        ulong m = 0;
        foreach (var cb in _boxes) if (cb.Checked && cb.Tag is int i) m |= 1UL << i;
        return m;
    }

    private void SetMask(ulong m)
    {
        foreach (var cb in _boxes) if (cb.Tag is int i) cb.Checked = (m & (1UL << i)) != 0;
    }
}

/// <summary>硬件分流页（设备中断亲和）——仅白名单 7 个设备。
/// 设置项：MSI 开关 / 中断优先级 / 核心范围（按 CPU 勾选）。</summary>
public sealed class InterruptPage : UserControl
{
    private sealed class DevRow
    {
        public bool Sel { get; set; }
        public string Device { get; set; } = "";
        public string Msi { get; set; } = "";
        public string Priority { get; set; } = "";
        public string Range { get; set; } = "";
    }

    private readonly DataGridView _grid = new();
    private List<DevRow> _rows = new();
    private readonly ComboBox _msiBox = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 110 };
    private readonly ComboBox _prioBox = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 120 };
    private readonly Button _rangeBtn = new() { Text = "选择核心…", AutoSize = true };
    private readonly Label _rangeLabel = new() { Text = "核心范围：不改", AutoSize = true, Tag = "dim" };
    private readonly Label _status = new() { AutoSize = true, Tag = "dim" };
    private List<IntDevice> _devices = new();
    private ulong? _chosenMask;   // null=不改, 0=清除(默认), >0=指定范围

    public InterruptPage(Form host)
    {
        var hint = new Label
        {
            Text = "硬件分流：只列经过保守验证的 7 个设备。可设 MSI 开关、中断优先级、核心范围（按 CPU 勾选）。应用后设备会重启生效（屏幕可能闪一下）。",
            Dock = DockStyle.Top, Height = 26, Padding = new Padding(4, 6, 0, 0), Tag = "dim",
        };

        _msiBox.Items.AddRange(new object[] { "不改", "开启", "关闭" });
        _msiBox.SelectedIndex = 0;
        _prioBox.Items.AddRange(new object[] { "不改", "低(1)", "中(2)", "高(3)", "清除(默认)" });
        _prioBox.SelectedIndex = 0;

        var top = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 44, Padding = new Padding(4, 4, 0, 4) };
        top.Controls.Add(new Label { Text = "MSI:", AutoSize = true, Margin = new Padding(0, 8, 0, 0) });
        top.Controls.Add(_msiBox);
        top.Controls.Add(new Label { Text = "  中断优先级:", AutoSize = true, Margin = new Padding(0, 8, 0, 0) });
        top.Controls.Add(_prioBox);
        top.Controls.Add(_rangeBtn);
        top.Controls.Add(_rangeLabel);

        _rangeBtn.Click += (_, _) => PickRange();

        var acts = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 40, Padding = new Padding(4, 2, 0, 4) };
        var apply = new Button { Text = "应用到所选", AutoSize = true };
        apply.Click += (_, _) => ApplySelected();
        var resetSel = new Button { Text = "恢复所选(默认)", AutoSize = true };
        resetSel.Click += (_, _) => ResetSelected();
        var resetAll = new Button { Text = "恢复全部(默认)", AutoSize = true };
        resetAll.Click += (_, _) => ResetAll();
        var refresh = new Button { Text = "刷新", AutoSize = true };
        refresh.Click += (_, _) => RefreshDevices();
        var selAll = new Button { Text = "全选", AutoSize = true };
        selAll.Click += (_, _) => SetAllSel(true);
        var selNone = new Button { Text = "清空选择", AutoSize = true };
        selNone.Click += (_, _) => SetAllSel(false);
        acts.Controls.AddRange(new Control[] { apply, resetSel, resetAll, refresh, selAll, selNone, _status });

        _grid.Dock = DockStyle.Fill;
        _grid.DataBindingComplete += (_, _) =>
        {
            foreach (DataGridViewColumn c in _grid.Columns)
            {
                c.HeaderText = c.Name switch
                {
                    "Sel" => "选",
                    "Device" => "设备",
                    "Msi" => "MSI",
                    "Priority" => "优先级",
                    "Range" => "核心范围",
                    _ => c.HeaderText,
                };
                c.ReadOnly = c.Name != "Sel";
                c.Resizable = DataGridViewTriState.False;
                c.AutoSizeMode = c.Name switch
                {
                    "Sel" => DataGridViewAutoSizeColumnMode.None,
                    "Msi" or "Priority" => DataGridViewAutoSizeColumnMode.AllCells,
                    _ => DataGridViewAutoSizeColumnMode.Fill,
                };
                if (c.Name == "Sel") c.Width = 46;   // 固定宽度, 「选」字完整显示
            }
        };

        Controls.Add(_grid);
        Controls.Add(acts);
        Controls.Add(top);
        Controls.Add(hint);
        Theme.Apply(this);
        _grid.MultiSelect = false;
        _grid.ReadOnly = false;                    // 只有「选」列可编辑（DataBindingComplete 里逐列设）
        _grid.AllowUserToResizeColumns = false;    // 列宽锁定
        _grid.AllowUserToResizeRows = false;
        _grid.EditMode = DataGridViewEditMode.EditOnEnter;
        _grid.CurrentCellDirtyStateChanged += (_, _) =>
        {
            if (_grid.IsCurrentCellDirty)
                _grid.CommitEdit(DataGridViewDataErrorContexts.Commit);
        };

        RefreshDevices();
    }

    private void SetAllSel(bool value)
    {
        foreach (var r in _rows) r.Sel = value;
        _grid.DataSource = null;
        _grid.DataSource = _rows;
    }

    private ulong MaskOfCcd(int ccd)
    {
        ulong m = 0;
        foreach (var c in Program.Topology.Cpus.Where(c => c.CcdIndex == ccd)) m |= 1UL << c.Index;
        return m;
    }

    private string RangeText(ulong? m)
    {
        if (m == null) return "默认";
        ulong mm = m.Value;
        if (mm == 0) return "（清除）";
        ulong m0 = MaskOfCcd(0), m1 = MaskOfCcd(1);
        if (mm == m1) return "CCD1 (" + LpSyntax.Format(Bits(mm)) + ")";
        if (mm == m0) return "CCD0 (" + LpSyntax.Format(Bits(mm)) + ")";
        if (mm == (m0 & ~3UL)) return "CCD0 除核0 (" + LpSyntax.Format(Bits(mm)) + ")";
        return "CPU " + LpSyntax.Format(Bits(mm));
    }

    private static int[] Bits(ulong m)
    {
        var list = new List<int>();
        for (int i = 0; i < 64; i++) if ((m & (1UL << i)) != 0) list.Add(i);
        return list.ToArray();
    }

    private void RefreshDevices()
    {
        _devices = Program.Interrupts?.Enumerate() ?? new List<IntDevice>();
        _rows = _devices.Select(d => new DevRow
        {
            Sel = false,
            Device = d.Name,
            Msi = d.MsiText,
            Priority = d.PriorityText,
            Range = RangeText(d.CurrentMask),
        }).ToList();
        _grid.DataSource = null;
        _grid.DataSource = _rows;
        _status.Text = $"共 {_devices.Count} 个白名单设备";
    }

    private List<IntDevice> SelectedDevices()
    {
        _grid.EndEdit();
        var list = new List<IntDevice>();
        for (int i = 0; i < _rows.Count && i < _devices.Count; i++)
            if (_rows[i].Sel) list.Add(_devices[i]);
        return list;
    }

    private void PickRange()
    {
        using var dlg = new CoreRangeDialog(Program.Topology, _chosenMask ?? 0);
        if (dlg.ShowDialog(this) != DialogResult.OK) return;
        _chosenMask = dlg.Mask;
        _rangeLabel.Text = "核心范围：" + (dlg.Mask == 0 ? "清除(默认)" : RangeText(dlg.Mask));
    }

    private void ApplySelected()
    {
        var sel = SelectedDevices();
        if (sel.Count == 0) { _status.Text = "请先在列表里选择设备（可多选）"; return; }

        bool? msi = _msiBox.SelectedIndex switch { 1 => true, 2 => false, _ => null };
        int? prio = _prioBox.SelectedIndex switch
        {
            1 => 1, 2 => 2, 3 => 3, 4 => -1, _ => null
        };
        var change = new IntApply(msi, prio, _chosenMask);
        if (change.IsEmpty) { _status.Text = "请先设置 MSI / 优先级 / 核心范围 中至少一项"; return; }

        var parts = new List<string>();
        if (msi != null) parts.Add("MSI " + (msi.Value ? "开" : "关"));
        if (prio != null) parts.Add("优先级 " + (prio == -1 ? "清除" : prio.ToString()));
        if (_chosenMask != null) parts.Add("核心范围 " + (_chosenMask == 0 ? "清除(默认)" : RangeText(_chosenMask)));

        if (MessageBox.Show($"将为 {sel.Count} 个设备应用：{string.Join("、", parts)}。\n会重启这些设备（屏幕闪一下 / USB 短暂断开）。继续？",
                "LowAegis", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes) return;

        int ok = 0; string last = "";
        foreach (var d in sel)
        {
            var (good, msg) = Program.Interrupts!.Apply(d, change);
            if (good) ok++; else last = msg;
        }
        RefreshDevices();
        _status.Text = $"已应用 {ok}/{sel.Count} 个设备" + (ok < sel.Count ? " · " + last : "");
        if (ok < sel.Count) MessageBox.Show(last, "LowAegis");
    }

    private void ResetSelected()
    {
        var sel = SelectedDevices();
        if (sel.Count == 0) { _status.Text = "请先在列表里选择设备（可多选）"; return; }
        if (MessageBox.Show($"将把 {sel.Count} 个设备的中断亲和/优先级恢复为系统默认并重启设备。继续？",
                "LowAegis", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes) return;
        int ok = 0;
        foreach (var d in sel)
        {
            var (good, _) = Program.Interrupts!.ResetToDefault(d);
            if (good) ok++;
        }
        RefreshDevices();
        _status.Text = $"已恢复默认 {ok}/{sel.Count} 个设备";
    }

    private void ResetAll()
    {
        if (_devices.Count == 0) return;
        if (MessageBox.Show($"将把全部 {_devices.Count} 个白名单设备的中断亲和/优先级恢复为系统默认并重启设备。继续？",
                "LowAegis", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes) return;
        int ok = 0;
        foreach (var d in _devices)
        {
            var (good, _) = Program.Interrupts!.ResetToDefault(d);
            if (good) ok++;
        }
        RefreshDevices();
        _status.Text = $"已恢复全部默认 {ok}/{_devices.Count} 个设备";
    }
}
