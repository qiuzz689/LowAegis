using System;
using System.Windows.Forms;
using LowAegis.Core;
using LowAegis.App;
using Microsoft.Win32;

namespace LowAegis.App.Pages;

/// <summary>设置页: 系统计时器分辨率（自由调整 + 一键0.5ms）/ 开机自启 / 托盘 / 日志</summary>
public sealed class SettingsPage : UserControl
{
    private readonly CheckBox _timer = new()
    {
        Text = "一键 0.5ms（把系统计时器分辨率设为 0.500ms；降低输入/调度延迟，CPU 功耗略增）",
        AutoSize = true, Checked = false,
    };
    private readonly NumericUpDown _timerMs = new()
    {
        DecimalPlaces = 3, Minimum = 0.5m, Maximum = 15.625m, Increment = 0.001m,
        Width = 90, TextAlign = HorizontalAlignment.Right,
    };
    private readonly Button _timerApply = new() { Text = "应用到系统", Width = 106 };
    private readonly Button _timerRead = new() { Text = "重新读取", Width = 84 };
    private readonly Label _timerNow = new() { AutoSize = true, Tag = "dim" };
    private readonly Label _timerResult = new() { AutoSize = true };
    private bool _timerSync;

    private readonly CheckBox _autostart = new() { Text = "开机自启", AutoSize = true };
    private readonly CheckBox _tray = new() { Text = "关闭窗口时最小化到托盘", AutoSize = true, Checked = true };
    private readonly CheckBox _minStart = new() { Text = "启动时最小化到托盘", AutoSize = true, Checked = true };
    private readonly Label _info = new() { AutoSize = true, ForeColor = System.Drawing.Color.Gray };

    public bool TrayEnabled => _tray.Checked;

    private static string Ms(uint u) => (u / 10000.0).ToString("0.000") + " ms";

    public SettingsPage(Form host)
    {
        var panel = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, Padding = new Padding(16), AutoScroll = true };
        panel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        panel.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        panel.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        panel.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        panel.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        panel.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        panel.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        panel.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        panel.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        panel.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        panel.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        int row = 0;
        void Add(Control c) => panel.Controls.Add(c, 0, row++);

        // ───── 最上方：系统计时器分辨率（自由调整）─────
        Add(new Label
        {
            Text = "系统计时器分辨率（自由调整）",
            AutoSize = true,
            Font = new System.Drawing.Font("Microsoft YaHei UI", 10.5f, System.Drawing.FontStyle.Bold),
        });

        var timerRow = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(0, 2, 0, 0) };
        timerRow.Controls.Add(new Label { Text = "目标分辨率：", AutoSize = true, Margin = new Padding(0, 7, 0, 0) });
        timerRow.Controls.Add(_timerMs);
        timerRow.Controls.Add(new Label { Text = "ms", AutoSize = true, Margin = new Padding(2, 7, 12, 0) });
        timerRow.Controls.Add(_timerApply);
        timerRow.Controls.Add(_timerRead);
        Add(timerRow);

        Add(_timerNow);
        Add(_timerResult);
        Add(_timer);

        // ───── 其它设置 ─────
        _autostart.Checked = IsAutostart();
        _autostart.CheckedChanged += (_, _) => SetAutostart(_autostart.Checked);
        Add(_autostart);

        Add(_tray);

        _minStart.CheckedChanged += (_, _) => SetAutostart(_autostart.Checked);
        Add(_minStart);

        _info.Text = $"拓扑: {Program.Topology.PhysicalCores} 物理核 / {Program.Topology.Cpus.Length} 逻辑处理器 / " +
                     $"{Program.Topology.CcdCount} 个 CCD" +
                     (Program.Topology.IsSingleCcd ? "（单 CCD 形态）" : "（双 CCD 形态）") +
                     $"\n配置目录: {AppPath.Root}";
        _info.Margin = new Padding(0, 24, 0, 0);
        Add(_info);

        Controls.Add(panel);
        var hint = new Label
        {
            Text = "设置：系统计时器分辨率（自由调整 / 一键0.5ms）、开机自启、最小化启动、托盘开关。",
            Dock = DockStyle.Top, Height = 26, Padding = new Padding(4, 6, 0, 0), Tag = "dim",
        };
        Controls.Add(hint);

        // 初值：数值 = 保存的 TimerResolutionU（100ns → ms）；「一键 0.5ms」勾选 = 当前请求正是 0.5ms
        _timerMs.Value = ClampTimerMs((decimal)Program.Store.TimerResolutionU / 10000m);
        _timerSync = true;
        _timer.Checked = Program.Store.TimerOn && Program.Store.TimerResolutionU == 5000;
        _timerSync = false;

        _timerRead.Click += (_, _) => RefreshTimerReadout();
        _timerApply.Click += (_, _) => ApplyTimerFromUi();
        _timer.CheckedChanged += (_, _) =>
        {
            if (_timerSync) return;
            if (_timer.Checked)
            {
                _timerSync = true;
                try { _timerMs.Value = ClampTimerMs(0.5m); }
                finally { _timerSync = false; }
                ApplyTimerFromUi();
            }
            else
            {
                ReleaseTimerFromUi();
            }
        };

        VisibleChanged += (_, _) => { if (Visible) RefreshTimerReadout(); };
        RefreshTimerReadout();
        Theme.Apply(this);
    }

    private decimal ClampTimerMs(decimal v) =>
        v < _timerMs.Minimum ? _timerMs.Minimum : v > _timerMs.Maximum ? _timerMs.Maximum : v;

    /// <summary>读取当前系统计时器分辨率（NtQueryTimerResolution）并显示。</summary>
    private void RefreshTimerReadout()
    {
        try
        {
            var (finestU, coarsestU, curU) = TimerResolutionControl.Query();
            _timerNow.Text = $"读取到的当前系统计时器分辨率：{Ms(curU)}（系统可请求范围 {Ms(finestU)} – {Ms(coarsestU)}）";
        }
        catch (Exception ex)
        {
            _timerNow.Text = "读取系统计时器分辨率失败：" + ex.Message;
        }
    }

    /// <summary>把自由调整的数值应用到系统；显示 应用前读到 → 应用后回读。</summary>
    private void ApplyTimerFromUi()
    {
        uint desiredU = (uint)Math.Round(_timerMs.Value * 10000m);
        uint beforeU = 0;
        try { beforeU = TimerResolutionControl.QueryCurrent(); } catch { }
        try
        {
            uint afterU = TimerResolutionControl.Apply(desiredU);
            Program.Store.TimerOn = true;
            Program.Store.TimerResolutionU = desiredU;
            Program.Store.Save();
            _timerSync = true;
            _timer.Checked = desiredU == 5000;   // 一键0.5ms 与自由调整同步：正好 0.5 才勾
            _timerSync = false;
            _timerResult.Text = $"应用前读到 {Ms(beforeU)} → 应用后回读 {Ms(afterU)}（已请求 {Ms(desiredU)}）";
            RefreshTimerReadout();
            L.Info($"计时器分辨率已请求 {Ms(desiredU)} → 回读 {Ms(afterU)}");
        }
        catch (Exception ex)
        {
            _timerResult.Text = "应用失败：" + ex.Message;
            L.Warn("设置计时器分辨率失败: " + ex.Message);
        }
    }

    /// <summary>取消请求：释放本进程的计时器分辨率请求（未勾选一键0.5ms 时）。</summary>
    private void ReleaseTimerFromUi()
    {
        uint beforeU = 0;
        try { beforeU = TimerResolutionControl.QueryCurrent(); } catch { }
        try
        {
            uint afterU = TimerResolutionControl.Release();
            Program.Store.TimerOn = false;
            Program.Store.Save();
            _timerResult.Text = $"已取消请求：释放前读到 {Ms(beforeU)} → 释放后回读 {Ms(afterU)}";
            RefreshTimerReadout();
            L.Info($"计时器分辨率已释放请求 → 回读 {Ms(afterU)}");
        }
        catch (Exception ex)
        {
            _timerResult.Text = "取消请求失败：" + ex.Message;
            L.Warn("释放计时器分辨率失败: " + ex.Message);
        }
    }

    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ValueName = "LowAegis";

    private static bool IsAutostart()
    {
        using var k = Registry.CurrentUser.OpenSubKey(RunKey);
        return k?.GetValue(ValueName) is string s && s.Contains("LowAegis");
    }

    private void SetAutostart(bool on)
    {
        using var k = Registry.CurrentUser.CreateSubKey(RunKey);
        if (on)
        {
            string arg = _minStart.Checked ? " --minimized" : "";
            k!.SetValue(ValueName, $"\"{Environment.ProcessPath}\"{arg}");
        }
        else
        {
            k!.DeleteValue(ValueName, false);
        }
        L.Info(on ? "已添加开机自启" : "已移除开机自启");
    }
}
