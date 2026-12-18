using System.Diagnostics;

namespace MaxDesktop;

internal static class Program
{
    private const string MutexName = @"Local\MaxDesktop.SingleInstance";
    private const string UpdatedArg = "--updated";

    private static string? _restartExe;
    private static string? _restartCleanup;

    internal static void RequestRestart(string exe, string cleanup)
    {
        _restartExe = exe;
        _restartCleanup = cleanup;
    }

    [STAThread]
    private static int Main(string[] args)
    {
        if (args.Contains("--selftest")) return SelfTest();
        if (args.Contains("--selftest-update")) return UpdateSelfTest();

        // DPI 感知已在 app.manifest 中声明（PerMonitorV2）
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);

        string? relaunch;
        string? cleanup = null;
        bool updated = false;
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
                Run(args.Contains(UpdatedArg));
                relaunch = _restartExe;
                cleanup = _restartCleanup;
                updated = relaunch != null;
                if (relaunch == null) return 0;
            }
        }

        // 释放单实例锁后再启动新进程，由新进程删除旧文件
        if (relaunch != null)
        {
            cleanup ??= Application.ExecutablePath;
            try
            {
                Process.Start(new ProcessStartInfo(relaunch,
                    $"{Installer.CleanupArg} \"{cleanup}\"{(updated ? " " + UpdatedArg : "")}")
                {
                    UseShellExecute = false,
                    WorkingDirectory = Path.GetDirectoryName(relaunch)!,
                });
            }
            catch (Exception ex)
            {
                Log.Error("重启失败", ex);
            }
        }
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

    private static int UpdateSelfTest()
    {
        var dir = Path.Combine(Path.GetTempPath(), "MaxDesktop.UpdateTest." + Guid.NewGuid().ToString("N"));
        try
        {
            int code = 0;
            foreach (var src in ReleaseSource.Default)
            {
                var r = new Updater(new WebUpdateHttp(), new[] { src }, new Version(0, 0, 0), dir).CheckAndDownload();
                Log.Info($"更新自检 {src.Name}：{r.Status} v{r.Version?.ToString(3)} {r.Error}");
                if (r.Status != UpdateStatus.Downloaded) code = 2;
                if (r.File != null && File.Exists(r.File)) File.Delete(r.File);
            }
            return code;
        }
        catch (Exception ex)
        {
            Log.Error("更新自检失败", ex);
            return 1;
        }
        finally
        {
            try { if (Directory.Exists(dir)) Directory.Delete(dir, true); } catch { /* 忽略 */ }
        }
    }

    private static void Run(bool updated)
    {
        Application.ThreadException += (_, e) => Log.Error("未处理异常", e.Exception);
        AppDomain.CurrentDomain.UnhandledException += (_, e) => Log.Error("未处理异常", e.ExceptionObject as Exception);

        Log.Info($"程序启动：{Application.ExecutablePath} (v{Updater.CurrentVersionText})");
        Application.Run(new TrayApp(updated));
    }
}
