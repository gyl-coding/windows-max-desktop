using System.Diagnostics;

namespace MaxDesktop;

internal static class Program
{
    private const string MutexName = @"Local\MaxDesktop.SingleInstance";

    [STAThread]
    private static int Main(string[] args)
    {
        if (args.Contains("--selftest")) return SelfTest();

        // DPI 感知已在 app.manifest 中声明（PerMonitorV2）
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);

        string? relaunch;
        using (var mutex = new Mutex(true, MutexName, out bool created))
        {
            if (!created)
            {
                MessageBox.Show("MaxDesktop 已在运行（见系统托盘）。\n如需更新，请先右键托盘图标退出旧版本。", "MaxDesktop",
                    MessageBoxButtons.OK, MessageBoxIcon.Information);
                return 0;
            }

            if (Installer.EnsureInstalled(args, out relaunch))
            {
                Run();
                return 0;
            }
        }

        // 已复制到安装目录：释放单实例锁后从新位置启动，由新进程删除这里的旧文件
        if (relaunch != null)
            Process.Start(new ProcessStartInfo(relaunch, $"{Installer.CleanupArg} \"{Application.ExecutablePath}\"")
            {
                UseShellExecute = false,
                WorkingDirectory = Path.GetDirectoryName(relaunch)!,
            });
        return 0;
    }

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
        Application.ThreadException += (_, e) => Log.Error("未处理异常", e.Exception);
        AppDomain.CurrentDomain.UnhandledException += (_, e) => Log.Error("未处理异常", e.ExceptionObject as Exception);

        Log.Info($"程序启动：{Application.ExecutablePath}");
        Application.Run(new TrayApp());
    }
}
