using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Text.Json;
using System.Windows.Forms;
using LowAegis.App.Controls;
using LowAegis.Core;

namespace LowAegis.App.Pages;

/// <summary>自定义调度参数对话框：指定主/副/第三/第四核、钉核开关、优先级、时机等。</summary>
public sealed class RuleCustomDialog : Form
{
    private readonly ComboBox _first = NewCombo();
    private readonly ComboBox _second = NewCombo();
    private readonly ComboBox _third = NewCombo();
    private readonly ComboBox _fourth = NewCombo();
    private readonly CheckBox _pin = new() { Text = "主核钉核（CPU集 + Ideal + 硬亲和）", AutoSize = true };
    private readonly CheckBox _pinSec = new() { Text = "副核 / 第三 / 第四 线程也钉核", AutoSize = true };
    private readonly CheckBox _strong = new() { Text = "进程硬亲和（SetProcessAffinityMask 强绑游戏核心）", AutoSize = true };
    private readonly CheckBox _noBoost = new() { Text = "关动态提升 + 每秒热点线程动态调优", AutoSize = true };
    private readonly CheckBox _autoSecond = new() { Text = "自动副核（未指定副核时自动取另一物理核）", AutoSize = true };
    private readonly CheckBox _idealOnly = new() { Text = "只设 Ideal 处理器（不硬绑）", AutoSize = true };
    private readonly CheckBox _idealSecondary = new() { Text = "副核/第三/第四：只设 Ideal 软提示（不设 CPU 集、不钉核）", AutoSize = true };
    private readonly CheckBox _children = new() { Text = "同时匹配子进程（子进程也套用本规则）", AutoSize = true };
    private readonly ComboBox _cpu = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 170 };
    private readonly ComboBox _gpu = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 170 };
    private readonly ComboBox _memory = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 170 };
    private readonly ComboBox _io = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 170 };
    private readonly ComboBox _timing = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 170 };
    private readonly NumericUpDown _delay = new() { Minimum = 1, Maximum = 120, Width = 70 };
    private readonly NumericUpDown _verify = new() { Minimum = 5, Maximum = 60, Width = 70 };

    private readonly List<(int lp, string label)> _lpChoices = new();
    private readonly CpuTopology _t;
    private readonly CoreSelector? _coreSel;
    public Rule Result { get; private set; }

    // 对游戏规则 Timing=1(仅游戏时段) 与 0 等价(该进程运行即是游戏时段), 故只给 持续 / 仅手动
    private static readonly string[] TimingNames = { "持续（进程运行时生效）", "仅手动（点「立即应用」才生效）" };

    /// <param name="showCoreSelector">true = 编辑模式：对话框里多一个「核心范围」页（内嵌 CoreSelector），可一起改 Cpus。</param>
    public RuleCustomDialog(Rule template, CpuTopology t, int[] allowedLps, bool showCoreSelector = false)
    {
        _t = t;
        Result = template;
        Text = "自定义调度参数";
        Width = 580;   // v0.1.31: 520 时 IdealSecondary 勾选框文字会被截断（加宽到 580）
        Height = 780;   // v0.1.31: 640→720；v0.1.32 再加 GPU/内存两行 → 780（底部完整显示）
        StartPosition = FormStartPosition.CenterParent;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;

        // LP 候选项: 无 + 当前游戏核心选择里的 LP
        _lpChoices.Add((-1, "无"));
        var set = new HashSet<int>(allowedLps ?? Array.Empty<int>());
        foreach (var c in t.Cpus.OrderBy(c => c.Index))
        {
            if (!set.Contains(c.Index)) continue;
            _lpChoices.Add((c.Index, $"CPU{c.Index} · 核{c.CoreIndex} · CCD{c.CcdIndex}"));
        }
        FillCombo(_first, template.First);
        FillCombo(_second, template.Second);
        FillCombo(_third, template.Third);
        FillCombo(_fourth, template.Fourth);

        _pin.Checked = template.Pin;
        _pinSec.Checked = template.PinSecondary;
        _strong.Checked = template.Strong;
        _noBoost.Checked = template.NoBoost;
        _autoSecond.Checked = template.AutoSecond;
        _idealOnly.Checked = template.IdealOnly;
        _idealSecondary.Checked = template.IdealSecondary;
        _children.Checked = template.Children;

        // v0.1.32: CPU/GPU/内存/IO 统一用 PriorityOptions 的档位（含「保持原值」）
        _cpu.Items.AddRange(PriorityOptions.Cpu);
        _cpu.SelectedIndex = PriorityOptions.CpuToIndex(template.Cpu);
        _gpu.Items.AddRange(PriorityOptions.Gpu);
        _gpu.SelectedIndex = PriorityOptions.GpuToIndex(template.Gpu);
        _memory.Items.AddRange(PriorityOptions.Memory);
        _memory.SelectedIndex = PriorityOptions.MemoryToIndex(template.Memory);
        _io.Items.AddRange(PriorityOptions.Io);
        _io.SelectedIndex = PriorityOptions.IoToIndex(template.Io);
        _timing.Items.AddRange(TimingNames);
        _timing.SelectedIndex = template.Timing == 2 ? 1 : 0;
        _delay.Value = Math.Clamp(template.DelaySeconds, 1, 120);
        _verify.Value = Math.Clamp(template.VerifySeconds, 5, 60);

        if (showCoreSelector)
        {
            _coreSel = new CoreSelector(t) { Dock = DockStyle.Fill };
            _coreSel.SelectedLps = template.Cpus;
            _coreSel.SelectionChanged += RefreshLpChoicesFromCoreSel;
        }

        var grid = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 2,
            Padding = new Padding(14),
            AutoScroll = true,
        };
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        int row = 0;
        void AddRow(string label, Control c)
        {
            grid.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            grid.Controls.Add(new Label { Text = label, AutoSize = true, Margin = new Padding(0, 8, 10, 0) }, 0, row);
            grid.Controls.Add(c, 1, row);
            row++;
        }
        AddRow("主核（主线程）", _first);
        AddRow("副核（第二线程）", _second);
        AddRow("第三核", _third);
        AddRow("第四核", _fourth);
        AddRow("", _autoSecond);
        AddRow("", _pin);
        AddRow("", _pinSec);
        AddRow("", _strong);
        AddRow("", _noBoost);
        AddRow("", _idealOnly);
        AddRow("", _idealSecondary);
        AddRow("", _children);
        AddRow("进程 CPU 优先级", _cpu);
        AddRow("GPU 优先级", _gpu);
        AddRow("内存优先级", _memory);
        AddRow("IO 优先级", _io);
        AddRow("生效时机", _timing);
        AddRow("启动延迟（秒）", _delay);
        AddRow("复核周期（秒）", _verify);

        var hint = new Label
        {
            Text = showCoreSelector
                ? "编辑：在「① 核心范围」勾选游戏可用的 LP（至少 1 个）。「② 调度参数」的锚点核只能从已勾选的 LP 里选；选「无」=不指定该锚点。改完点确定。"
                : "说明：锚点核必须是「游戏核心选择」里勾选的 LP；选「无」=不指定该锚点。改完点确定 → 「添加(当前选择)」按此自定义参数建规则。",
            Dock = DockStyle.Bottom,
            Height = 40,
            Padding = new Padding(14, 8, 14, 0),
            Tag = "dim",
        };
        var buttons = new FlowLayoutPanel
        {
            Dock = DockStyle.Bottom, Height = 46, FlowDirection = FlowDirection.RightToLeft, Padding = new Padding(10),
        };
        var cancel = new Button { Text = "取消", Width = 84 };
        cancel.Click += (_, _) => { DialogResult = DialogResult.Cancel; Close(); };
        var ok = new Button { Text = "确定", Width = 84 };
        ok.Click += (_, _) => Apply();
        buttons.Controls.Add(ok);
        buttons.Controls.Add(cancel);

        if (showCoreSelector)
        {
            Width = 1180;
            Height = 800;
            var tabs = new TabControl { Dock = DockStyle.Fill };
            var coreTab = new TabPage("① 核心范围（勾选游戏可用的 CPU）");
            coreTab.Controls.Add(_coreSel!);
            var paramTab = new TabPage("② 调度参数（锚点 / 钉核 / 优先级…）");
            paramTab.Controls.Add(grid);
            tabs.TabPages.Add(coreTab);
            tabs.TabPages.Add(paramTab);
            Controls.Add(tabs);
        }
        else
        {
            Controls.Add(grid);
        }
        Controls.Add(hint);
        Controls.Add(buttons);
        Theme.Apply(this);
    }

    /// <summary>核心选择变化 → 重算锚点下拉（只列已勾选的 LP）；原先选的锚点还在就保留，否则变「无」。</summary>
    private void RefreshLpChoicesFromCoreSel()
    {
        if (_coreSel == null) return;
        var prev = new[]
        {
            ComboLp(_first, _lpChoices), ComboLp(_second, _lpChoices),
            ComboLp(_third, _lpChoices), ComboLp(_fourth, _lpChoices),
        };
        _lpChoices.Clear();
        _lpChoices.Add((-1, "无"));
        var set = new HashSet<int>(_coreSel.SelectedLps);
        foreach (var c in _t.Cpus.OrderBy(c => c.Index))
        {
            if (!set.Contains(c.Index)) continue;
            _lpChoices.Add((c.Index, $"CPU{c.Index} · 核{c.CoreIndex} · CCD{c.CcdIndex}"));
        }
        FillCombo(_first, prev[0]);
        FillCombo(_second, prev[1]);
        FillCombo(_third, prev[2]);
        FillCombo(_fourth, prev[3]);
    }

    private static ComboBox NewCombo() => new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 240 };

    private void FillCombo(ComboBox box, int lp)
    {
        box.Items.Clear();
        foreach (var (_, label) in _lpChoices) box.Items.Add(label);
        int idx = _lpChoices.FindIndex(x => x.lp == lp);
        box.SelectedIndex = idx >= 0 ? idx : 0;
    }

    private static int ComboLp(ComboBox box, List<(int lp, string label)> choices) =>
        box.SelectedIndex >= 0 && box.SelectedIndex < choices.Count ? choices[box.SelectedIndex].lp : -1;

    private void Apply()
    {
        var r = Clone(Result);
        r.First = ComboLp(_first, _lpChoices);
        r.Second = ComboLp(_second, _lpChoices);
        r.Third = ComboLp(_third, _lpChoices);
        r.Fourth = ComboLp(_fourth, _lpChoices);
        r.Pin = _pin.Checked;
        r.PinSecondary = _pinSec.Checked;
        r.Strong = _strong.Checked;
        r.NoBoost = _noBoost.Checked;
        r.AutoSecond = _autoSecond.Checked;
        r.IdealOnly = _idealOnly.Checked;
        r.IdealSecondary = _idealSecondary.Checked;
        r.Children = _children.Checked;
        r.Cpu = PriorityOptions.IndexToCpu(_cpu.SelectedIndex);
        r.Gpu = PriorityOptions.IndexToGpu(_gpu.SelectedIndex);
        r.Memory = PriorityOptions.IndexToMemory(_memory.SelectedIndex);
        r.Io = PriorityOptions.IndexToIo(_io.SelectedIndex);
        r.Timing = _timing.SelectedIndex == 1 ? 2 : 0;
        r.DelaySeconds = (int)_delay.Value;
        r.VerifySeconds = (int)_verify.Value;
        r.Mode = Rule.ModeCustom;   // 改过参数 → 记为自定义

        if (_coreSel != null)
        {
            var cpus = _coreSel.SelectedLps;
            if (cpus.Length == 0)
            {
                MessageBox.Show("请先在「① 核心范围」里至少勾选一个核心。", "LowAegis", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            r.Cpus = cpus;
            var (ok, err) = r.Validate(_t);
            if (!ok)
            {
                MessageBox.Show("参数无效：" + err, "LowAegis", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
        }

        Result = r;
        DialogResult = DialogResult.OK;
        Close();
    }

    /// <summary>深拷贝规则（JSON 往返）。</summary>
    public static Rule Clone(Rule r)
    {
        var opt = new JsonSerializerOptions { IncludeFields = true };
        return JsonSerializer.Deserialize<Rule>(JsonSerializer.Serialize(r, opt), opt)!;
    }
}
