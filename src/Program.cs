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

        var exe = Path.GetFullPath(Application.ExecutablePath);
        var dir = Path.GetDirectoryName(exe)!;
        var installed = Installer.FindInstallDir(dir);
        var action = Installer.Decide(dir, installed);

        // 安装目录里已是更新的版本：不降级覆盖
        if (action == InstallAction.AutoInstall && Installer.InstalledVersion(installed!) is { } iv && Updater.IsNewer(iv, Updater.CurrentVersion))
        {
            MessageBox.Show($"安装目录「{installed}」中已是更新的版本 v{iv.ToString(3)}（当前 v{Updater.CurrentVersionText}），未覆盖安装。",
                "MaxDesktop", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return 0;
        }

        string? relaunch = null, cleanup = null;
        bool updated = false;
        using (var mutex = new Mutex(false, MutexName))
        {
            bool owned = TryAcquire(mutex, 0);
            // 手动运行新版本覆盖安装：先通知正在运行的旧版本退出（它会把窗口放回原桌面）
            if (!owned && action == InstallAction.AutoInstall && ExitSignal.Send()) owned = TryAcquire(mutex, 15000);
            if (!owned)
            {
                MessageBox.Show("MaxDesktop 已在运行（见系统托盘）。\n如需更新，请先右键托盘图标退出旧版本。", "MaxDesktop",
                    MessageBoxButtons.OK, MessageBoxIcon.Information);
                return 0;
            }
            try
            {
                if (action == InstallAction.AutoInstall)
                {
                    relaunch = Installer.TryAutoInstall(exe, installed!);
                    updated = relaunch != null;
                    if (relaunch == null) action = InstallAction.Prompt;
                }
                if (action == InstallAction.Prompt && Installer.PromptInstall(exe, installed, out relaunch)) action = InstallAction.RunHere;
                if (action == InstallAction.RunHere)
                {
                    Installer.OnRunHere(args, exe, dir);
                    Run(args.Contains(UpdatedArg));
                    relaunch = _restartExe;
                    cleanup = _restartCleanup;
                    updated = relaunch != null;
                }
            }
            finally { try { mutex.ReleaseMutex(); } catch { /* 未持有 */ } }
        }

        // 释放单实例锁后再启动新进程，由新进程删除旧文件
        if (relaunch != null)
        {
            cleanup ??= exe;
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

    private static bool TryAcquire(Mutex m, int timeoutMs)
    {
        try { return m.WaitOne(timeoutMs); }
        catch (AbandonedMutexException) { return true; } // 旧进程未释放就退出，所有权已转给我们
    }

    private static int SelfTest()
    {
        Log.Verbose = true;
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
        Log.Verbose = true;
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
