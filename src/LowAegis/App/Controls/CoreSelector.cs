using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using LowAegis.Core;

namespace LowAegis.App.Controls;

/// <summary>
/// 核心选择：快捷按钮（CCD0/CCD1/物理核/SMT）+ 每行 8 个物理核的大卡片网格。
/// 每张卡 = 一颗物理核（两行勾选: 主 / SMT），带 CPPC 金/银/排名徽标。
/// </summary>
public sealed class CoreSelector : UserControl
{
    private readonly CpuTopology _t;
    private readonly FlowLayoutPanel _quick = new()
    {
        Dock = DockStyle.Top,
        AutoSize = true,
        WrapContents = true,
        Padding = new Padding(2, 3, 2, 5),
    };
    private readonly Dictionary<int, (CheckBox main, CheckBox smt)> _boxes = new();
    private readonly Dictionary<int, Control> _cards = new();
    private readonly HashSet<int> _disabledLps = new();

    public event Action? SelectionChanged;

    /// <summary>在快捷按钮行最前面插入页面专属按钮（如「网游建议 / 3A建议」）。</summary>
    public void PrependQuick(string text, Action onClick)
    {
        var b = new Button { Text = text, AutoSize = true, Margin = new Padding(2), Height = 26 };
        b.Click += (_, _) => onClick();
        _quick.Controls.Add(b);
        _quick.Controls.SetChildIndex(b, 0);
        Theme.Apply(b);
    }

    public CoreSelector(CpuTopology t)
    {
        _t = t;
        BackColor = Theme.PanelBg;

        var quick = _quick;
        AddQuick(quick, "CCD0 全部", () => LpsOf(0));
        AddQuick(quick, "CCD0 物理核", () => PrimaryLps(0));
        AddQuick(quick, "CCD0 SMT", () => SmtLps(0));
        if (t.CcdCount >= 2)
        {
            AddQuick(quick, "CCD1 全部", () => LpsOf(1));
            AddQuick(quick, "CCD1 物理核", () => PrimaryLps(1));
            AddQuick(quick, "CCD1 SMT", () => SmtLps(1));
        }
        AddQuick(quick, "全选", () => _t.Cpus.Select(c => c.Index).OrderBy(i => i).ToArray());
        AddQuick(quick, "清空", () => Array.Empty<int>());

        var cores = t.Cpus.GroupBy(c => c.CoreIndex).OrderBy(g => g.Min(c => c.Index)).ToList();
        int cols = Math.Min(8, Math.Max(1, cores.Count));
        int rows = (cores.Count + cols - 1) / cols;
        var grid = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            AutoScroll = true,
            ColumnCount = cols,
            RowCount = rows,
            Padding = new Padding(0),
            BackColor = Theme.PanelBg,
        };
        for (int c = 0; c < cols; c++)
            grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f / cols));
        for (int r = 0; r < rows; r++)
            grid.RowStyles.Add(new RowStyle(SizeType.Absolute, 108));
        // 尾部加一个空白百分比填充行：容器比卡片总高度大时, 多余空间由它吸收,
        // 否则 TableLayoutPanel 会把最后一行(Absolute)拉长 → 第二行卡片"下巴"很长
        grid.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        grid.RowCount = rows + 1;

        var order = t.PreferredCoreOrder();
        var rankOf = new Dictionary<int, int>();
        for (int i = 0; i < order.Length; i++) rankOf[order[i]] = i;

        int idx = 0;
        foreach (var core in cores)
        {
            var lps = core.OrderBy(c => c.Index).ToArray();
            int rank = rankOf.TryGetValue(core.Key, out int rk) ? rk : 99;

            var card = new Panel
            {
                Dock = DockStyle.Fill,
                Margin = new Padding(4),
                BackColor = Theme.CardBg,
                BorderStyle = BorderStyle.FixedSingle,
            };

            var title = new Label
            {
                Text = $"核{core.Key}",
                Location = new Point(8, 4),
                AutoSize = true,
                Font = new Font("Microsoft YaHei UI", 9.5f, FontStyle.Bold),
                ForeColor = Theme.TextFg,
            };
            var badge = new Label
            {
                Text = rank switch { 0 => "金核", 1 => "银核", _ => $"#{rank + 1}" },
                AutoSize = true,
                Font = new Font("Microsoft YaHei UI", 8.5f, FontStyle.Bold),
                Tag = rank switch { 0 => "gold", 1 => "silver", _ => "dim" },
                ForeColor = rank switch { 0 => Theme.Gold, 1 => Theme.Silver, _ => Theme.TextDim },
            };
            card.Controls.Add(title);
            card.Controls.Add(badge);
            card.Resize += (_, _) => badge.Location = new Point(Math.Max(30, card.Width - badge.Width - 6), 6);

            var cb1 = new CheckBox
            {
                Text = $"CPU{lps[0].Index} 主",
                Tag = lps[0].Index,
                Location = new Point(6, 28),
                AutoSize = true,
                ForeColor = Theme.TextFg,
                Font = new Font("Microsoft YaHei UI", 9.5f),
            };
            card.Controls.Add(cb1);
            CheckBox? cb2 = null;
            if (lps.Length > 1)
            {
                cb2 = new CheckBox
                {
                    Text = $"CPU{lps[1].Index} SMT",
                    Tag = lps[1].Index,
                    Location = new Point(6, 56),
                    AutoSize = true,
                    ForeColor = Theme.TextFg,
                    Font = new Font("Microsoft YaHei UI", 9.5f),
                };
                card.Controls.Add(cb2);
                cb2.CheckedChanged += (_, _) => SelectionChanged?.Invoke();
            }
            cb1.CheckedChanged += (_, _) => SelectionChanged?.Invoke();
            _boxes[core.Key] = (cb1, cb2!);
            _cards[core.Key] = card;

            grid.Controls.Add(card, idx % cols, idx / cols);
            idx++;
        }

        Controls.Add(grid);
        Controls.Add(quick);
        Theme.Apply(this);
        // Theme.Apply 会把 CheckBox 前景统一成 TextFg — 徽标颜色重设
        foreach (Control c in quick.Controls)
            c.BackColor = Theme.CardBg;
    }

    private void AddQuick(FlowLayoutPanel host, string text, Func<int[]> lps)
    {
        var b = new Button { Text = text, AutoSize = true, Margin = new Padding(2), Height = 26 };
        b.Click += (_, _) => SelectedLps = lps();
        host.Controls.Add(b);
    }

    private int[] LpsOf(int ccd) =>
        _t.Cpus.Where(c => c.CcdIndex == ccd).Select(c => c.Index).OrderBy(i => i).ToArray();

    private int[] PrimaryLps(int ccd) =>
        _t.Cpus.Where(c => c.CcdIndex == ccd).GroupBy(c => c.CoreIndex)
            .Select(g => g.OrderBy(c => c.Index).First().Index).OrderBy(i => i).ToArray();

    private int[] SmtLps(int ccd)
    {
        var prim = new HashSet<int>(PrimaryLps(ccd));
        return LpsOf(ccd).Where(i => !prim.Contains(i)).ToArray();
    }

    public int[] SelectedLps
    {
        get
        {
            var list = new List<int>();
            foreach (var (_, (main, smt)) in _boxes)
            {
                if (main.Checked && main.Tag is int m) list.Add(m);
                if (smt != null && smt.Checked && smt.Tag is int s) list.Add(s);
            }
            return list.OrderBy(x => x).ToArray();
        }
        set
        {
            var set = new HashSet<int>(value ?? Array.Empty<int>());
            foreach (var kv in _boxes)
            {
                var lps = _t.Cpus.Where(c => c.CoreIndex == kv.Key).OrderBy(c => c.Index).ToArray();
                kv.Value.main.Checked = lps.Length > 0 && set.Contains(lps[0].Index) && !_disabledLps.Contains(lps[0].Index);
                if (lps.Length > 1)
                    kv.Value.smt.Checked = set.Contains(lps[1].Index) && !_disabledLps.Contains(lps[1].Index);
            }
        }
    }

    /// <summary>按 CoreIndex 停用整卡（如"游戏域排除核0"）。</summary>
    public void SetCardEnabled(int coreIndex, bool enabled)
    {
        if (!_cards.TryGetValue(coreIndex, out var card)) return;
        card.Enabled = enabled;
        foreach (var lp in _t.Cpus.Where(c => c.CoreIndex == coreIndex))
        {
            if (enabled) _disabledLps.Remove(lp.Index);
            else _disabledLps.Add(lp.Index);
        }
        foreach (Control c in card.Controls)
        {
            if (c is CheckBox cb)
            {
                cb.Enabled = enabled;
                if (!enabled) cb.Checked = false;
            }
        }
    }
}
