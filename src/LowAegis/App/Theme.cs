using System.Drawing;
using System.Windows.Forms;

namespace LowAegis.App;

/// <summary>深色主题：递归着色 + 统一控件样式。</summary>
public static class Theme
{
    public static readonly Color WindowBg = Color.FromArgb(22, 23, 28);   // 窗口底
    public static readonly Color PanelBg = Color.FromArgb(29, 31, 38);    // 面板底
    public static readonly Color CardBg = Color.FromArgb(37, 40, 49);     // 卡片底
    public static readonly Color CardBorder = Color.FromArgb(58, 64, 78); // 卡片边框
    public static readonly Color Accent = Color.FromArgb(61, 155, 255);   // 主题蓝
    public static readonly Color AccentDim = Color.FromArgb(31, 59, 92);  // 选中蓝(暗)
    public static readonly Color Gold = Color.FromArgb(255, 194, 71);     // 金核
    public static readonly Color Silver = Color.FromArgb(201, 207, 219);  // 银核
    public static readonly Color TextFg = Color.FromArgb(230, 233, 240);
    public static readonly Color TextDim = Color.FromArgb(154, 161, 174);
    public static readonly Color Green = Color.FromArgb(63, 191, 111);    // 启用
    public static readonly Color Gray2 = Color.FromArgb(106, 113, 128);   // 停用
    public static readonly Color GridBack = Color.FromArgb(27, 29, 36);
    public static readonly Color GridLine = Color.FromArgb(44, 48, 59);
    public static readonly Color GridHeader = Color.FromArgb(37, 40, 49);
    public static readonly Color RowAlt = Color.FromArgb(32, 35, 43);

    /// <summary>递归应用深色主题。Tag 语义: "dim"=次要文字, "gold"=金, "silver"=银, "green"=绿, "gray"=灰。</summary>
    public static void Apply(Control root)
    {
        switch (root)
        {
            case Form f:
                f.BackColor = WindowBg;
                f.ForeColor = TextFg;
                break;
            case DataGridView g:
                StyleGrid(g);
                break;
            case Button b:
                b.FlatStyle = FlatStyle.Flat;
                b.FlatAppearance.BorderColor = CardBorder;
                b.BackColor = CardBg;
                b.ForeColor = TextFg;
                b.FlatAppearance.MouseOverBackColor = AccentDim;
                b.FlatAppearance.MouseDownBackColor = AccentDim;
                b.Cursor = Cursors.Hand;
                // 默认按钮高度 23px 装不下 9.5pt 中文字体(28~30px) → 按 PreferredSize 撑高/撑宽, 防止文字被裁
                int prefH = b.PreferredSize.Height;
                if (b.Height < prefH) b.Height = prefH;
                if (!b.AutoSize && b.Width < b.PreferredSize.Width) b.Width = b.PreferredSize.Width;
                break;
            case CheckBox or RadioButton:
                root.ForeColor = TextFg;
                root.BackColor = Color.Transparent;
                break;
            case Label l:
                l.BackColor = Color.Transparent;
                l.ForeColor = (l.Tag as string) switch
                {
                    "dim" => TextDim,
                    "gold" => Gold,
                    "silver" => Silver,
                    "green" => Green,
                    "gray" => Gray2,
                    _ => TextFg,
                };
                break;
            case GroupBox g:
                g.ForeColor = TextDim;
                g.BackColor = Color.Transparent;
                break;
            case TextBox t:
                t.BackColor = CardBg;
                t.ForeColor = TextFg;
                break;
            case ComboBox cb:
                cb.FlatStyle = FlatStyle.Flat;
                cb.BackColor = CardBg;
                cb.ForeColor = TextFg;
                break;
            case ListBox lb:
                lb.BackColor = CardBg;
                lb.ForeColor = TextFg;
                lb.BorderStyle = BorderStyle.FixedSingle;
                break;
            case NumericUpDown n:
                n.BackColor = CardBg;
                n.ForeColor = TextFg;
                break;
            case Panel or FlowLayoutPanel or TableLayoutPanel or SplitContainer:
                root.BackColor = PanelBg;
                break;
            case UserControl:
                root.BackColor = WindowBg;
                break;
        }

        foreach (Control c in root.Controls)
            Apply(c);
    }

    private static void StyleGrid(DataGridView g)
    {
        g.EnableHeadersVisualStyles = false;
        g.BackgroundColor = GridBack;
        g.ForeColor = TextFg;
        g.GridColor = GridLine;
        g.BorderStyle = BorderStyle.None;
        g.ColumnHeadersDefaultCellStyle = new DataGridViewCellStyle
        {
            BackColor = GridHeader,
            ForeColor = TextDim,
            SelectionBackColor = GridHeader,
            Font = new Font(g.Font, FontStyle.Bold),
        };
        g.DefaultCellStyle = new DataGridViewCellStyle
        {
            BackColor = GridBack,
            ForeColor = TextFg,
            SelectionBackColor = AccentDim,
            SelectionForeColor = Color.White,
        };
        g.AlternatingRowsDefaultCellStyle = new DataGridViewCellStyle
        {
            BackColor = RowAlt,
            ForeColor = TextFg,
            SelectionBackColor = AccentDim,
            SelectionForeColor = Color.White,
        };
        g.RowHeadersDefaultCellStyle = new DataGridViewCellStyle
        {
            BackColor = GridBack,
            ForeColor = TextDim,
            SelectionBackColor = AccentDim,
        };
        g.CellBorderStyle = DataGridViewCellBorderStyle.SingleHorizontal;
        g.ColumnHeadersBorderStyle = DataGridViewHeaderBorderStyle.Single;
        g.RowHeadersVisible = false;
        g.ShowCellToolTips = false;   // 防止截断单元格的 tooltip 在窗口隐藏后残留在桌面上
        g.AllowUserToAddRows = false;
        g.AllowUserToResizeRows = false;
        g.AllowUserToResizeColumns = false;
        g.AllowUserToOrderColumns = false;
        g.SelectionMode = DataGridViewSelectionMode.FullRowSelect;
        g.MultiSelect = false;
        g.ReadOnly = true;
    }

    /// <summary>侧边导航按钮：扁平 + 无边框。</summary>
    public static Button NavButton(string label)
    {
        return new Button
        {
            Text = label,
            Dock = DockStyle.Top,
            Height = 42,
            FlatStyle = FlatStyle.Flat,
            BackColor = PanelBg,
            ForeColor = TextDim,
            TextAlign = ContentAlignment.MiddleLeft,
            Padding = new Padding(16, 0, 0, 0),
            Cursor = Cursors.Hand,
            Font = new Font("Microsoft YaHei UI", 10f),
        };
    }
}
