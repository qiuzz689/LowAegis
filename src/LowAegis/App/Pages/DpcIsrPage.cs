using System;
using System.Drawing;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using LowAegis.Core;

namespace LowAegis.App.Pages;

/// <summary>v0.1.32: DPC / ISR 延迟诊断页（ETW，按驱动汇总 + 最慢单次事件）。</summary>
public sealed class DpcIsrPage : UserControl
{
    private readonly NumericUpDown _seconds = new() { Minimum = 3, Maximum = 60, Value = 10, Width = 62 };
    private readonly Button _start = new() { Text = "开始诊断", Width = 96 };
    private readonly Button _stop = new() { Text = "停止", Width = 66, Enabled = false };
    private readonly Label _status = new() { AutoSize = true, Margin = new Padding(14, 9, 0, 0), Tag = "dim" };
    private readonly Label _summary = new() { Dock = DockStyle.Fill, Height = 54, Text = "尚未开始。点击「开始诊断」采集指定秒数的 DPC/ISR 数据。", Tag = "dim" };
    private readonly DataGridView _drivers = NewGrid();
    private readonly DataGridView _slow = NewGrid();
    private CancellationTokenSource? _cts;
    private bool _diagnosing;

    public DpcIsrPage(Form host)
    {
        var title = new Label
        {
            Text = "DPC / ISR 延迟诊断（ETW）",
            AutoSize = true,
            Font = new Font("Microsoft YaHei UI", 11.5f, FontStyle.Bold),
            Margin = new Padding(0, 0, 0, 4),
        };
        var desc = new Label
        {
            Text = "统计每个驱动在高 IRQL 运行的 DPC / ISR 耗时（LatencyMon 式，用 Windows 内置 ETW，无需 WPR/xperf）。DPC/ISR 会阻塞普通线程：总耗时高、单次耗时长的驱动就是延迟尖刺的嫌疑。采集时请正常玩游戏或复现卡顿，结束后看「最慢的单次事件」的时间与卡顿时刻是否对得上。",
            Dock = DockStyle.Fill, Height = 44, Tag = "dim",
        };
        var controls = new FlowLayoutPanel
        {
            AutoSize = false, Dock = DockStyle.Fill, Height = 40, WrapContents = false, Padding = new Padding(0, 2, 0, 0),
        };
        controls.Controls.AddRange(new Control[]
        {
            new Label { Text = "采集时长（秒）：", AutoSize = true, Margin = new Padding(0, 9, 2, 0) },
            _seconds,
            _start,
            _stop,
            _status,
        });
        _start.Click += async (_, _) => await StartCapture();
        _stop.Click += (_, _) =>
        {
            _cts?.Cancel();
            _status.Text = "正在停止…";
        };

        var hint = new Label
        {
            Text = "需要管理员权限（本程序已请求）；请勿同时运行 LatencyMon / WPR 等内核 ETW 采集程序。诊断只读取 ETW 事件，不修改系统或驱动设置。",
            Dock = DockStyle.Fill, Height = 26, Tag = "dim",
        };

        InitDriverGrid();
        InitSlowGrid();

        var grids = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 2, Margin = new Padding(0) };
        grids.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        grids.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        grids.RowStyles.Add(new RowStyle(SizeType.Absolute, 190));
        grids.Controls.Add(WrapGroup("按驱动汇总（按 DPC + ISR 总耗时降序）", _drivers), 0, 0);
        grids.Controls.Add(WrapGroup("最慢的单次 DPC / ISR 事件（Top 20，可用于对照卡顿发生时刻）", _slow), 0, 1);

        var root = new TableLayoutPanel
        {
            Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 6, Padding = new Padding(10, 8, 10, 8),
        };
        root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        root.Controls.Add(title, 0, 0);
        root.Controls.Add(desc, 0, 1);
        root.Controls.Add(controls, 0, 2);
        root.Controls.Add(hint, 0, 3);
        root.Controls.Add(_summary, 0, 4);
        root.Controls.Add(grids, 0, 5);
        Controls.Add(root);
        Theme.Apply(this);
    }

    private static Control WrapGroup(string title, Control c)
    {
        var g = new GroupBox { Text = title, Dock = DockStyle.Fill, Padding = new Padding(4) };
        c.Dock = DockStyle.Fill;
        g.Controls.Add(c);
        return g;
    }

    private static DataGridView NewGrid() => new()
    {
        Dock = DockStyle.Fill,
        ReadOnly = true,
        AllowUserToAddRows = false,
        AllowUserToDeleteRows = false,
        AllowUserToResizeRows = false,
        AutoGenerateColumns = false,
        RowHeadersVisible = false,
        SelectionMode = DataGridViewSelectionMode.FullRowSelect,
        MultiSelect = false,
        AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill,
        ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.DisableResizing,
    };

    private static void AddColumn(DataGridView g, string header, int weight, bool rightAligned = false)
    {
        var col = new DataGridViewTextBoxColumn
        {
            HeaderText = header,
            FillWeight = weight,
            SortMode = DataGridViewColumnSortMode.NotSortable,
        };
        if (rightAligned)
            col.DefaultCellStyle.Alignment = DataGridViewContentAlignment.MiddleRight;
        g.Columns.Add(col);
    }

    private void InitDriverGrid()
    {
        AddColumn(_drivers, "驱动", 160);
        AddColumn(_drivers, "DPC 次数", 78, true);
        AddColumn(_drivers, "DPC 总耗时 ms", 100, true);
        AddColumn(_drivers, "DPC 最大 µs", 96, true);
        AddColumn(_drivers, "ISR 次数", 78, true);
        AddColumn(_drivers, "ISR 总耗时 ms", 100, true);
        AddColumn(_drivers, "ISR 最大 µs", 96, true);
        AddColumn(_drivers, "合计 ms", 86, true);
    }

    private void InitSlowGrid()
    {
        AddColumn(_slow, "时间（本地）", 110);
        AddColumn(_slow, "类型", 60);
        AddColumn(_slow, "驱动", 200);
        AddColumn(_slow, "耗时 µs", 90, true);
    }

    private async Task StartCapture()
    {
        if (_diagnosing) return;
        _diagnosing = true;
        _cts?.Dispose();
        _cts = new CancellationTokenSource();
        int sec = (int)_seconds.Value;
        _start.Enabled = false;
        _stop.Enabled = true;
        _status.Text = $"诊断中… 0.0/{sec} 秒";
        _summary.Text = "正在采集 DPC / ISR 事件…";
        _drivers.Rows.Clear();
        _slow.Rows.Clear();

        try
        {
            var progress = new Progress<DpcIsrSnapshot>(p =>
            {
                if (!_diagnosing) return;
                _status.Text = $"诊断中… {p.ElapsedSeconds:0.0}/{sec} 秒 · DPC {p.DpcCount:N0} · ISR {p.IsrCount:N0}";
            });
            var result = await Task.Run(() => DpcIsrDiagnostics.Capture(
                TimeSpan.FromSeconds(sec), progress, _cts.Token));
            _diagnosing = false;
            ShowResult(result);
        }
        catch (Exception ex)
        {
            _diagnosing = false;
            _summary.Text = "诊断异常：" + ex.Message;
            _status.Text = "失败";
        }
        finally
        {
            _diagnosing = false;
            _cts?.Dispose();
            _cts = null;
            _start.Enabled = true;
            _stop.Enabled = false;
        }
    }

    private void ShowResult(DpcIsrResult result)
    {
        if (!result.Ok)
        {
            _summary.Text = "诊断失败：" + result.Error;
            _status.Text = "失败";
            L.Warn("DPC/ISR 诊断失败: " + result.Error);
            return;
        }

        _drivers.Rows.Clear();
        foreach (var d in result.Drivers)
        {
            _drivers.Rows.Add(
                d.Driver,
                d.DpcCount.ToString("N0"),
                d.DpcTotalMs.ToString("0.0"),
                (d.DpcMaxMs * 1000).ToString("0"),
                d.IsrCount.ToString("N0"),
                d.IsrTotalMs.ToString("0.0"),
                (d.IsrMaxMs * 1000).ToString("0"),
                d.TotalMs.ToString("0.0"));
        }
        _slow.Rows.Clear();
        foreach (var e in result.Slowest.Take(20))
        {
            _slow.Rows.Add(e.Time.ToString("HH:mm:ss.fff"), e.IsIsr ? "ISR" : "DPC", e.Driver,
                (e.DurationMs * 1000).ToString("0"));
        }

        double cpuPct = result.CpuCount > 0 && result.DurationSeconds > 0
            ? result.TotalMs / (result.DurationSeconds * 1000.0 * result.CpuCount) * 100.0
            : 0;
        string top = result.Drivers.Count > 0 ? result.Drivers[0].Driver : "—";
        double topMs = result.Drivers.Count > 0 ? result.Drivers[0].TotalMs : 0;
        _summary.Text =
            $"完成：采集 {result.DurationSeconds:0.0} 秒（{result.CpuCount} 个逻辑处理器）· DPC {result.DpcCount:N0} 次 / 累计 {result.DpcTotalMs:0.0} ms · " +
            $"ISR {result.IsrCount:N0} 次 / 累计 {result.IsrTotalMs:0.0} ms · 约占全部 CPU 时间 {cpuPct:0.00}% · " +
            $"最重驱动：{top}（DPC+ISR {topMs:0.0} ms）· 未归因 {result.UnattributedEvents:N0} 次" +
            (result.DpcCount + result.IsrCount == 0 ? " · 未捕获到事件（可能被其它 ETW 采集程序占用）" : "");
        _status.Text = "完成";

        var top3 = string.Join("; ", result.Drivers.Take(3).Select(d => $"{d.Driver} {d.TotalMs:0.0}ms"));
        L.Info($"DPC/ISR 诊断完成: {result.DurationSeconds:0.0}s, DPC {result.DpcCount} 次/{result.DpcTotalMs:0.0}ms, ISR {result.IsrCount} 次/{result.IsrTotalMs:0.0}ms; Top: {top3}");
    }
}
