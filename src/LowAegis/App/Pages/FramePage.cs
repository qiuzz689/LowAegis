using System;
using System.Diagnostics;
using System.Linq;
using System.Windows.Forms;
using LowAegis.Core;
using LowAegis.App;

namespace LowAegis.App.Pages;

/// <summary>抽帧诊断页: PresentMon 录制 + 帧统计 + 双次对比</summary>
public sealed class FramePage : UserControl
{
    private readonly ComboBox _procBox = new() { Width = 220, DropDownStyle = ComboBoxStyle.DropDown };
    private readonly NumericUpDown _duration = new() { Minimum = 5, Maximum = 600, Value = 60, Width = 60 };
    private readonly NumericUpDown _delay = new() { Minimum = 0, Maximum = 60, Value = 5, Width = 50 };
    private readonly Button _startBtn = new() { Text = "开始录制", Width = 92 };
    private readonly Button _stopBtn = new() { Text = "取消/提前停止", Width = 110, Enabled = false };
    private readonly ListBox _runs = new() { Dock = DockStyle.Fill };
    private readonly Label _toolStatus = new() { AutoSize = true, Tag = "dim" };
    private readonly TextBox _result = new()
    {
        Multiline = true, ReadOnly = true, Dock = DockStyle.Fill,
        ScrollBars = ScrollBars.Vertical,
    };
    private Process? _cap;
    private string? _csv;
    private int _captureGen;   // 倒计时取消用的代数
    private readonly List<(string Label, FrameCapture.FrameStats Stats, DateTime At)> _history = new();

    public FramePage(Form host)
    {
        var top = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 44, Padding = new Padding(4) };
        var ensure = new Button { Text = "检查工具", Width = 84 };
        ensure.Click += async (_, _) =>
        {
            var (ok, msg) = await System.Threading.Tasks.Task.Run(Program.FrameCap!.EnsureTool);
            _toolStatus.Text = msg;      // 工具状态放独立标签，不再覆盖「统计结果」
        };
        var refreshProc = new Button { Text = "刷新", Width = 60 };
        refreshProc.Click += (_, _) => RefreshProcList();
        var clearBtn = new Button { Text = "清空记录", Width = 84 };
        clearBtn.Click += (_, _) =>
        {
            if (_cap != null) return;    // 录制中不清
            _history.Clear();
            _runs.Items.Clear();
            _result.Clear();
        };
        top.Controls.AddRange(new Control[]
        {
            new Label { Text = "游戏进程:", AutoSize = true, Margin = new Padding(4, 8, 0, 0) },
            _procBox,
            refreshProc,
            new Label { Text = "时长(秒):", AutoSize = true, Margin = new Padding(8, 8, 0, 0) },
            _duration,
            new Label { Text = "开始前延迟(秒):", AutoSize = true, Margin = new Padding(8, 8, 0, 0) },
            _delay,
            _startBtn, _stopBtn, ensure, clearBtn, _toolStatus,
        });
        _startBtn.Click += async (_, _) => await StartCapture();
        _stopBtn.Click += async (_, _) => await StopCapture();
        _procBox.DropDown += (_, _) => RefreshProcList();

        var split = new SplitContainer { Dock = DockStyle.Fill, Orientation = Orientation.Vertical };
        split.Panel1.Controls.Add(WrapGroup("录制历史", _runs));
        split.Panel2.Controls.Add(WrapGroup("统计结果", _result));
        Controls.Add(split);
        Controls.Add(top);
        var hint = new Label
        {
            Text = "抽帧诊断：录制游戏帧数据统计 1% Low/0.1% Low/卡顿。先不开调度录一次、开调度再录一次，自动对比差值。",
            Dock = DockStyle.Top, Height = 26, Padding = new Padding(4, 6, 0, 0), Tag = "dim",
        };
        Controls.Add(hint);
        Theme.Apply(this);
        RefreshProcList();
    }

    /// <summary>进程下拉列表：当前所有运行中的进程名（去重、排序）。</summary>
    private void RefreshProcList()
    {
        var names = N.EnumerateProcesses().Select(p => p.name)
            .Where(n => !string.IsNullOrWhiteSpace(n))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(n => n, StringComparer.OrdinalIgnoreCase)
            .ToArray();
        string cur = _procBox.Text.Trim();
        _procBox.BeginUpdate();
        _procBox.Items.Clear();
        _procBox.Items.AddRange(names);
        _procBox.EndUpdate();
        if (cur.Length == 0)
        {
            _procBox.Text = names.FirstOrDefault(n => n.Equals("cs2.exe", StringComparison.OrdinalIgnoreCase))
                            ?? names.FirstOrDefault(n => n.Equals("HTGame.exe", StringComparison.OrdinalIgnoreCase))
                            ?? "";
        }
    }

    private static Control WrapGroup(string title, Control c)
    {
        var g = new GroupBox { Text = title, Dock = DockStyle.Fill, Padding = new Padding(4) };
        c.Dock = DockStyle.Fill;
        g.Controls.Add(c);
        return g;
    }

    private async System.Threading.Tasks.Task StartCapture()
    {
        string procName = _procBox.Text.Trim();
        if (procName.Length == 0)
        {
            _result.Text = "请先从下拉列表选择游戏进程（或输入进程名）。";
            return;
        }
        if (_cap != null) return;

        var (ok, msg) = await System.Threading.Tasks.Task.Run(Program.FrameCap!.EnsureTool);
        if (!ok)
        {
            _result.Text = msg;
            return;
        }

        int gen = ++_captureGen;
        _startBtn.Enabled = false;
        _stopBtn.Enabled = true;

        // 开始前倒计时：留时间切回游戏窗口（切换窗口的掉帧不应被录进统计）
        int delay = (int)_delay.Value;
        for (int t = delay; t > 0; t--)
        {
            if (gen != _captureGen) return;   // 被"取消"了
            _result.Text = $"{t} 秒后开始录制… 请现在切回游戏窗口（点「取消/提前停止」可取消）";
            await System.Threading.Tasks.Task.Delay(1000);
        }
        if (gen != _captureGen) return;

        _csv = System.IO.Path.Combine(AppPath.Root, "captures",
            $"frames-{DateTime.Now:yyyyMMdd-HHmmss}.csv");
        System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(_csv)!);
        try
        {
            _cap = Program.FrameCap!.Start(procName, _csv, (int)_duration.Value);
        }
        catch (Exception ex)
        {
            _result.Text = "启动失败: " + ex.Message;
            _startBtn.Enabled = true;
            _stopBtn.Enabled = false;
            return;
        }
        _runs.Items.Add($"录制中... {procName} {_duration.Value}s ({DateTime.Now:HH:mm:ss})");
        _result.Text = $"录制中（{_duration.Value} 秒后自动停止），请正常游玩。";

        var cap = _cap;
        // 等待 PresentMon 优雅退出后自动解析
        _ = System.Threading.Tasks.Task.Run(async () =>
        {
            try
            {
                await cap.WaitForExitAsync();
                if (IsDisposed) return;
                BeginInvoke(async () =>
                {
                    if (!ReferenceEquals(_cap, cap)) return;   // 已被手动停止/替换
                    _cap = null;
                    _startBtn.Enabled = true;
                    _stopBtn.Enabled = false;
                    await ParseResultAsync();
                });
            }
            catch { /* 已手动停止 */ }
        });
    }

    private async System.Threading.Tasks.Task StopCapture()
    {
        if (_cap != null)
        {
            Program.FrameCap!.Stop(_cap);
            _cap = null;
            await ParseResultAsync();
            return;
        }
        if (_stopBtn.Enabled)
        {
            // 倒计时阶段按了按钮 → 取消录制
            _captureGen++;
            _startBtn.Enabled = true;
            _stopBtn.Enabled = false;
            _result.Text = "已取消录制。";
        }
    }

    private async System.Threading.Tasks.Task ParseResultAsync()
    {
        if (_csv == null) return;
        _startBtn.Enabled = true;
        _stopBtn.Enabled = false;
        await System.Threading.Tasks.Task.Delay(500);
        try
        {
            var s = FrameCapture.Parse(_csv);
            _history.Add((_procBox.Text.Trim(), s, DateTime.Now));
            var sb = new System.Text.StringBuilder();
            // 最新的在最上面，并标「本次」「上次」+ 时间，避免两块 [HTGame.exe] 分不清
            var recent = _history.TakeLast(2).ToList();
            void Append(string tag, (string Label, FrameCapture.FrameStats Stats, DateTime At) e)
            {
                sb.AppendLine($"【{tag}】{e.Label}  {e.At:HH:mm:ss}");
                sb.AppendLine($"  总帧数: {e.Stats.Frames}");
                sb.AppendLine($"  平均帧时间: {e.Stats.Avg:F2} ms  ({1000.0 / e.Stats.Avg:F0} FPS)");
                sb.AppendLine($"  1% Low: {e.Stats.P1Low:F2} ms  ({1000.0 / e.Stats.P1Low:F0} FPS)");
                sb.AppendLine($"  0.1% Low: {e.Stats.P01Low:F2} ms  ({1000.0 / e.Stats.P01Low:F0} FPS)");
                sb.AppendLine($"  卡顿事件(>2×平均): {e.Stats.Stutters} 次");
                sb.AppendLine();
            }
            Append("本次", recent[^1]);
            if (recent.Count >= 2)
            {
                Append("上次", recent[0]);
                var (_, a, _) = recent[0];
                var (_, b, _) = recent[^1];
                double d1 = b.P1Low - a.P1Low;
                double d01 = b.P01Low - a.P01Low;
                sb.AppendLine("== 对比 (本次 - 上次) ==");
                sb.AppendLine($"  1% Low: {(d1 >= 0 ? "+" : "")}{d1:F2} ms  {(d1 > 0 ? "变差" : "改善")}");
                sb.AppendLine($"  0.1% Low: {(d01 >= 0 ? "+" : "")}{d01:F2} ms  {(d01 > 0 ? "变差" : "改善")}");
            }
            _result.Text = sb.ToString();
            _result.Select(0, 0);
            _result.ScrollToCaret();
            _runs.Items.Add($"{_procBox.Text}  avg={s.Avg:F2}ms  1%Low={s.P1Low:F2}ms  0.1%={s.P01Low:F2}ms  ({DateTime.Now:HH:mm})");
            L.Info($"帧统计完成 {_procBox.Text}: avg={s.Avg:F2} 1%Low={s.P1Low:F2} 0.1%={s.P01Low:F2} 卡顿={s.Stutters}");
        }
        catch (Exception ex)
        {
            _result.Text = "解析失败: " + ex.Message;
        }
    }
}
