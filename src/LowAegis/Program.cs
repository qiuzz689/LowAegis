using System;
using System.Threading;
using System.Windows.Forms;
using LowAegis.App;
using LowAegis.Core;

namespace LowAegis;

internal static class Program
{
    public static CpuTopology Topology = null!;
    public static RuleStore Store = null!;
    public static RuleEngine? Engine;
    public static IsolationService? Isolation;
    public static InterruptService? Interrupts;
    public static FrameCapture? FrameCap;

    [STAThread]
    private static void Main(string[] args)
    {
        ApplicationConfiguration.Initialize();
        // 全局中文字体: 避免默认英文字体渲染中文时按钮文字底部被裁
        Application.SetDefaultFont(new System.Drawing.Font("Microsoft YaHei UI", 9.5f));

        using var mutex = new Mutex(true, "LowAegis.SingleInstance", out bool createdNew);
        if (!createdNew)
        {
            MessageBox.Show("LowAegis 已在运行，请从系统托盘打开。", "LowAegis",
                MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        bool startMinimized = args.Contains("--minimized", StringComparer.OrdinalIgnoreCase);

        try
        {
            AppPath.Ensure();
            L.Info($"LowAegis 启动 ({AppPath.Root})");
            // 需要的特权: 系统级摘核(SeSystemProfilePrivilege) / Io 优先级(SeIncreaseBasePriorityPrivilege) / 受保护进程(SeDebugPrivilege)
            foreach (var priv in new[] { "SeSystemProfilePrivilege", "SeIncreaseBasePriorityPrivilege", "SeDebugPrivilege" })
            {
                bool ok = N.EnablePrivilege(priv);
                L.Info($"特权 {priv}: {(ok ? "已启用" : "不可用(可回退模式)")}");
            }
            Topology = CpuTopology.Capture();
            L.Info($"拓扑: {Topology.PhysicalCores} 物理核 / {Topology.Cpus.Length} 逻辑处理器 / {Topology.CcdCount} 个 CCD");
            Store = RuleStore.Load();
            if (Store.NeedsSave)
            {
                Store.Save();
                L.Info($"配置已迁移到 v{Store.SchemaVersion}: 后台成员默认优先级/效率模式，并关闭后台规则的线程角色复核（降低引擎空转）");
            }
            // v0.1.24: 设置页改为懒加载（首次打开才构造），它原先在构造时的"启动即应用 0.5ms 计时器"副作用挪到这里。
            if (Store.TimerOn)
            {
                try
                {
                    uint want = Store.TimerResolutionU >= 5000 && Store.TimerResolutionU <= 156250 ? Store.TimerResolutionU : 5000u;
                    uint back = TimerResolutionControl.Apply(want);
                    L.Info($"计时器分辨率已请求 {want / 10000.0:0.000}ms → 回读 {back / 10000.0:0.000}ms");
                }
                catch (Exception ex) { L.Warn("启动时应用计时器分辨率失败: " + ex.Message); }
            }
            Isolation = new IsolationService(Topology, Store);
            Isolation.RecoverFromJournal();
            Interrupts = new InterruptService();
            FrameCap = new FrameCapture();
            Engine = new RuleEngine(Topology, Store);

            Application.Run(new MainForm(startMinimized));
        }
        catch (Exception ex)
        {
            L.Error("启动失败: " + ex);
            MessageBox.Show("LowAegis 启动失败：\n" + ex.Message, "LowAegis",
                MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
        finally
        {
            try
            {
                Engine?.Dispose();
                Isolation?.ReleaseDynamic();
                Store?.Save();
            }
            catch (Exception ex)
            {
                L.Error("退出清理失败: " + ex.Message);
            }
        }
    }
}
