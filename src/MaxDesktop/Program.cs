namespace MaxDesktop;

internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        if (args.Contains("--selftest")) return SelfTest();
        Run();
        return 0;
    }

    /// <summary>自检：初始化接口并新建/重命名/删除一个测试桌面（不切换），结果写入日志，返回码 0 表示成功。</summary>
    private static int SelfTest()
    {
        try
        {
            var cfg = AppConfig.Load();
            var vd = new VirtualDesktopService();
            vd.Initialize();
            var current = vd.GetCurrentDesktopId();
            var test = vd.CreateDesktop("MaxDesktop-SelfTest");
            bool exists = vd.DesktopExists(test);
            vd.RemoveDesktop(test, current);
            bool removed = !vd.DesktopExists(test);
            bool icon = Interop.Native.LoadAppIcon(16) != null;
            Log.Info($"自检：接口={vd.Variant} 当前桌面={current} 新建={exists} 删除={removed} 图标={icon} 配置(模式={cfg.Mode},排除={cfg.ExcludedProcesses.Count}项,延迟={cfg.SettleDelayMs}ms)");
            return exists && removed ? 0 : 2;
        }
        catch (Exception ex)
        {
            Log.Error("自检失败", ex);
            return 1;
        }
    }

    private static void Run()
    {
        using var mutex = new Mutex(true, @"Local\MaxDesktop.SingleInstance", out bool created);
        if (!created)
        {
            MessageBox.Show("MaxDesktop 已在运行（见系统托盘）。", "MaxDesktop", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        // DPI 感知已在 app.manifest 中声明（PerMonitorV2）
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        Application.ThreadException += (_, e) => Log.Error("未处理异常", e.Exception);
        AppDomain.CurrentDomain.UnhandledException += (_, e) => Log.Error("未处理异常", e.ExceptionObject as Exception);

        Log.Info("程序启动");
        Application.Run(new TrayApp());
    }
}
