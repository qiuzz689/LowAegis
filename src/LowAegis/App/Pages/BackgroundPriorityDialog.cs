using System;
using System.Drawing;
using System.Windows.Forms;
using LowAegis.Core;

namespace LowAegis.App.Pages;

/// <summary>v0.1.32 后台成员自定义参数：CPU/GPU/内存/IO 四个优先级 + 效率模式（EcoQoS）。</summary>
public sealed class BackgroundPriorityDialog : Form
{
    private readonly ComboBox _cpu = NewCombo();
    private readonly ComboBox _gpu = NewCombo();
    private readonly ComboBox _memory = NewCombo();
    private readonly ComboBox _io = NewCombo();
    private readonly CheckBox _eco = new()
    {
        Text = "启用效率模式（EcoQoS）", AutoSize = true,
    };

    public int CpuValue => PriorityOptions.IndexToCpu(_cpu.SelectedIndex);
    public int GpuValue => PriorityOptions.IndexToGpu(_gpu.SelectedIndex);
    public int MemoryValue => PriorityOptions.IndexToMemory(_memory.SelectedIndex);
    public int IoValue => PriorityOptions.IndexToIo(_io.SelectedIndex);
    public bool EcoQoSEnabled => _eco.Checked;

    private static ComboBox NewCombo() => new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 190 };

    public BackgroundPriorityDialog(Rule rule, int selectedCount = 1)
    {
        if (selectedCount < 1) selectedCount = 1;
        Text = selectedCount > 1 ? $"后台成员自定义参数（{selectedCount} 个）" : "后台成员自定义参数";
        Width = 560;
        Height = selectedCount > 1 ? 506 : 450;
        StartPosition = FormStartPosition.CenterParent;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;

        _cpu.Items.AddRange(PriorityOptions.Cpu);
        _cpu.SelectedIndex = PriorityOptions.CpuToIndex(rule.Cpu);
        _gpu.Items.AddRange(PriorityOptions.Gpu);
        _gpu.SelectedIndex = PriorityOptions.GpuToIndex(rule.Gpu);
        _memory.Items.AddRange(PriorityOptions.Memory);
        _memory.SelectedIndex = PriorityOptions.MemoryToIndex(rule.Memory);
        _io.Items.AddRange(PriorityOptions.Io);
        _io.SelectedIndex = PriorityOptions.IoToIndex(rule.Io);
        _eco.Checked = rule.EcoQoS;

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
        AddRow("成员", new Label
        {
            Text = selectedCount > 1 ? $"{rule.Name} 等 {selectedCount} 个成员" : rule.Name,
            AutoSize = true, Margin = new Padding(0, 6, 0, 0),
        });
        AddRow("进程 CPU 优先级", _cpu);
        AddRow("GPU 优先级", _gpu);
        AddRow("内存优先级", _memory);
        AddRow("IO 优先级", _io);
        AddRow("", _eco);

        var hint = new Label
        {
            Text = (selectedCount > 1
                       ? $"将把下面对话框里的四项优先级与效率模式统一应用到所选 {selectedCount} 个成员（不同成员的原有参数会被覆盖）。\r\n"
                       : "") +
                   "「保持原值」= 不修改该进程的该项（不是设为默认）。效率模式（EcoQoS）会让 Windows 对后台进程降频、优先使用能效核；不要给游戏进程启用。",
            Dock = DockStyle.Bottom,
            Height = selectedCount > 1 ? 100 : 52,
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
        ok.Click += (_, _) =>
        {
            // 在后台成员上保存时不走 Rule.Validate：保持原值（-1）是合法状态，锚点等其它字段与此对话框无关。
            DialogResult = DialogResult.OK;
            Close();
        };
        buttons.Controls.Add(ok);
        buttons.Controls.Add(cancel);

        Controls.Add(grid);
        Controls.Add(hint);
        Controls.Add(buttons);
        Theme.Apply(this);
    }

    /// <summary>把对话框里的选择写回规则（只改四个优先级与效率模式）。</summary>
    public void ApplyTo(Rule r)
    {
        r.Cpu = CpuValue;
        r.Gpu = GpuValue;
        r.Memory = MemoryValue;
        r.Io = IoValue;
        r.EcoQoS = EcoQoSEnabled;
    }
}
