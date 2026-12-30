using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;
using LowAegis.App.Pages;
using LowAegis.Core;

namespace LowAegis.App;

public sealed class MainForm : Form
{
    private readonly Panel _content = new() { Dock = DockStyle.Fill, BackColor = Theme.WindowBg };
    private readonly NotifyIcon _tray = new();
    private readonly ProcessRulesPage _rulesPage;
    private readonly LogPage _logPage;      // 轻量 + 需尽早订阅 L.Message → 启动就建
    private BackgroundPage? _bgPage;        // 以下页面首次打开时才构造（v0.1.24：加快启动/省内存）
    private IsolationPage? _isoPage;
    private InterruptPage? _intPage;
    private FramePage? _framePage;
    private DpcIsrPage? _dpcPage;
    private SettingsPage? _settingsPage;
    private HelpPage? _helpPage;
    private readonly IsolationWatcher _isoWatcher = new();
    private readonly Button _watchBtn;
    private readonly List<(Button btn, string name)> _nav = new();
    private readonly Dictionary<string, Control> _pageByName = new();

    /// <summary>托盘开关：设置页尚未构造时取默认 true（与 _tray.Checked 的默认值一致）。</summary>
    private bool TrayEnabled => _settingsPage?.TrayEnabled ?? true;

    public MainForm(bool startMinimized = false)
    {
        Text = $"LowAegis · 极致游戏调度 v{Application.ProductVersion}";
        Width = 1400;
        Height = 860;
        StartPosition = FormStartPosition.CenterScreen;
        MinimumSize = new Size(1200, 720);
        BackColor = Theme.WindowBg;

        var swPerf = System.Diagnostics.Stopwatch.StartNew();
        _rulesPage = new ProcessRulesPage(this);   // 启动页
        _logPage = new LogPage(this);              // 轻量、需尽早订阅 L.Message
        L.Info($"启动阶段: 初始页面构建 {swPerf.ElapsedMilliseconds}ms（进程与规则 + 日志）；其它页面首次打开时才构建");

        var sidebar = BuildSidebar(out _watchBtn);
        Controls.Add(_content);
        Controls.Add(sidebar);
        ShowPage("进程与规则");

        InitTray();
        Resize += (_, _) =>
        {
            if (WindowState == FormWindowState.Maximized) _wasMaximized = true;
            else if (WindowState == FormWindowState.Normal) _wasMaximized = false;
            if (WindowState == FormWindowState.Minimized && TrayEnabled)
                HideToTray();
        };
        FormClosing += (_, e) =>
        {
            if (TrayEnabled && e.CloseReason == CloseReason.UserClosing)
            {
                e.Cancel = true;
                // WinForms 已知怪癖: 最大化时在 FormClosing 里同步 Hide 不生效,
                // 需延迟到关闭流程结束后再隐藏
                BeginInvoke(new Action(HideToTray));
            }
        };
        Shown += (_, _) =>
        {
            _rulesPage.RefreshAll();
            _isoWatcher.Start();
            if (Program.Store.Watching)
                Program.Engine?.Start();
            UpdateWatchButton();
            if (startMinimized)
            {
                HideToTray();
            }
        };
    }

    // ---- 侧边导航 ----
    private Panel BuildSidebar(out Button watchBtn)
    {
        var bar = new Panel { Dock = DockStyle.Left, Width = 176, BackColor = Theme.PanelBg };
        bar.Controls.Add(new Panel { Dock = DockStyle.Left, Width = 1, BackColor = Theme.CardBorder });

        var title = new Label
        {
            Text = "LowAegis",
            Dock = DockStyle.Top,
            Height = 52,
            TextAlign = ContentAlignment.MiddleCenter,
            Font = new Font("Microsoft YaHei UI", 13f, FontStyle.Bold),
            ForeColor = Theme.Accent,
        };
        var subtitle = new Label
        {
            Text = "极致游戏调度",
            Dock = DockStyle.Top,
            Height = 20,
            TextAlign = ContentAlignment.MiddleCenter,
            ForeColor = Theme.TextDim,
            Font = new Font("Microsoft YaHei UI", 8.5f),
        };

        watchBtn = new Button
        {
            Dock = DockStyle.Top,
            Height = 54,
            FlatStyle = FlatStyle.Flat,
            FlatAppearance = { BorderSize = 0 },
            BackColor = Theme.Accent,
            ForeColor = Color.White,
            TextAlign = ContentAlignment.MiddleCenter,
            Font = new Font("Microsoft YaHei UI", 10.5f, FontStyle.Bold),
            Cursor = Cursors.Hand,
        };
        watchBtn.Click += (_, _) => ToggleWatching();

        var ver = new Label
        {
            Text = $"v{Application.ProductVersion}",
            Dock = DockStyle.Bottom,
            Height = 22,
            TextAlign = ContentAlignment.MiddleCenter,
            ForeColor = Theme.TextDim,
            Font = new Font("Microsoft YaHei UI", 8f),
        };

        var navHost = new Panel { Dock = DockStyle.Fill, BackColor = Theme.PanelBg };
        var pageNames = new[] { "进程与规则", "后台分流", "热隔离", "硬件分流", "抽帧诊断", "延迟诊断", "使用说明", "设置", "日志" };
        foreach (var name in pageNames)
        {
            var b = Theme.NavButton(name);
            b.Click += (_, _) => ShowPage(name);
            navHost.Controls.Add(b);
            b.BringToFront();
            _nav.Add((b, name));
        }
        navHost.Controls.Add(new Panel { Dock = DockStyle.Bottom, Height = 1 });

        bar.Controls.Add(navHost);
        bar.Controls.Add(ver);
        bar.Controls.Add(watchBtn);
        bar.Controls.Add(subtitle);
        bar.Controls.Add(title);
        return bar;
    }

    /// <summary>首次访问某页时才构造对应的 UserControl（启动只建 进程与规则 + 日志 两页）。</summary>
    private Control GetPage(string name)
    {
        if (_pageByName.TryGetValue(name, out var existing)) return existing;
        Control page = name switch
        {
            "进程与规则" => _rulesPage,
            "后台分流" => _bgPage ??= new BackgroundPage(this),
            "热隔离" => _isoPage ??= new IsolationPage(this),
            "硬件分流" => _intPage ??= new InterruptPage(this),
            "抽帧诊断" => _framePage ??= new FramePage(this),
            "延迟诊断" => _dpcPage ??= new DpcIsrPage(this),
            "使用说明" => _helpPage ??= new HelpPage(),
            "设置" => _settingsPage ??= new SettingsPage(this),
            "日志" => _logPage,
            _ => throw new ArgumentException("未知页面: " + name),
        };
        page.Dock = DockStyle.Fill;
        page.Visible = false;
        _content.Controls.Add(page);
        _pageByName[name] = page;
        return page;
    }

    private void ShowPage(string name)
    {
        var target = GetPage(name);   // 懒加载
        foreach (var (btn, n) in _nav)
        {
            bool active = n == name;
            btn.BackColor = active ? Theme.AccentDim : Theme.PanelBg;
            btn.ForeColor = active ? Color.White : Theme.TextDim;
            // 仅在状态变化时新建 Font（旧版每次 ShowPage 都 new Font → 泄漏 GDI 字体对象）
            if (btn.Font.Bold != active)
                btn.Font = new Font(btn.Font, active ? FontStyle.Bold : FontStyle.Regular);
            if (_pageByName.TryGetValue(n, out var page))
                page.Visible = active;
        }
        target.Visible = true;
        target.BringToFront();
    }

    // ---- 调度开关 ----
    internal void ToggleWatching()
    {
        Program.Store.Watching = !Program.Store.Watching;
        Program.Store.Save();
        if (Program.Store.Watching)
        {
            Program.Engine?.Start();
            L.Info("调度已开启");
        }
        else
        {
            Program.Engine?.Stop();
            L.Info("调度已暂停");
        }
        UpdateWatchButton();
        _rulesPage.OnWatchingChanged();
        _isoWatcher.Tick();   // 总开关变化立即同步热隔离：开启→按需摘核；暂停→立即释放
    }

    internal void UpdateWatchButton()
    {
        if (Program.Store.Watching)
        {
            _watchBtn.Text = "● 调度运行中\n点击暂停";
            _watchBtn.BackColor = Theme.Green;
            _watchBtn.ForeColor = Color.White;
        }
        else
        {
            _watchBtn.Text = "● 调度已暂停\n点击开始调度";
            _watchBtn.BackColor = Theme.Accent;
            _watchBtn.ForeColor = Color.White;
        }
    }

    // ---- 托盘 ----
    private void InitTray()
    {
        try
        {
            _tray.Icon = Icon.ExtractAssociatedIcon(Environment.ProcessPath!)!;
        }
        catch
        {
            _tray.Icon = SystemIcons.Application;
        }
        _tray.Text = "LowAegis";
        _tray.Visible = true;
        var menu = new ContextMenuStrip();
        menu.Items.Add("打开 LowAegis", null, (_, _) => ShowWindow());
        menu.Items.Add("暂停 / 开启调度", null, (_, _) => ToggleWatching());
        menu.Items.Add("退出并恢复", null, (_, _) => ExitAndRestore());
        _tray.ContextMenuStrip = menu;
        _tray.DoubleClick += (_, _) => ShowWindow();
    }

    // 拦截系统关闭命令(点右上角 X / Alt+F4 都走 WM_SYSCOMMAND SC_CLOSE):
    // 托盘开启时直接隐藏到托盘, 不走系统关闭流程, 避免最大化窗口"先还原再关闭"的闪烁怪癖
    private const int WM_SYSCOMMAND = 0x0112;
    private const int SC_CLOSE = 0xF060;

    private bool _wasMaximized;

    /// <summary>
    /// 隐藏到托盘：只 Hide()，绝不改 ShowInTaskbar。
    /// 若在 Hide() 之后再设 ShowInTaskbar=false，WinForms 会重建窗口句柄 →
    /// 最大化时点 X 的窗口"闪一下又弹回来"就是这个原因。Hide() 本身会去掉任务栏按钮。
    /// </summary>
    private void HideToTray()
    {
        if (WindowState == FormWindowState.Maximized) _wasMaximized = true;
        else if (WindowState == FormWindowState.Normal) _wasMaximized = false;
        Hide();
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == WM_SYSCOMMAND && (m.WParam.ToInt64() & 0xFFF0) == SC_CLOSE &&
            TrayEnabled)
        {
            BeginInvoke(new Action(HideToTray));
            return; // 吞掉关闭命令
        }
        base.WndProc(ref m);
    }

    private void ShowWindow()
    {
        Show();
        // 记住的最大化状态：隐藏前是最大化 → 重新打开仍是最大化
        WindowState = _wasMaximized ? FormWindowState.Maximized : FormWindowState.Normal;
        Activate();
    }

    private void ExitAndRestore()
    {
        _tray.Visible = false;
        Program.Engine?.Stop();
        Application.Exit();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _isoWatcher.Dispose();
            _tray.Dispose();
        }
        base.Dispose(disposing);
    }
}
