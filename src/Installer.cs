using System.Diagnostics;
using Microsoft.Win32;

namespace MaxDesktop;

/// <summary>
/// 首次运行（或从安装目录以外的位置运行）时弹窗选择安装目录，把 exe 移过去并迁移配置。
/// 安装目录记录在 HKCU\Software\MaxDesktop\InstallDir，配置/日志与 exe 同目录。
/// </summary>
internal static class Installer
{
    public const string CleanupArg = "--cleanup";
    public const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    public const string AppName = "MaxDesktop";
    private const string AppKey = @"Software\MaxDesktop";
    private const string ExeName = "MaxDesktop.exe";

    /// <summary>
    /// 返回 true 表示在当前进程继续运行；false 时若 <paramref name="relaunch"/> 非空，
    /// 调用方需释放单实例锁后启动它，然后退出。
    /// </summary>
    public static bool EnsureInstalled(string[] args, out string? relaunch)
    {
        relaunch = null;
        var exe = Path.GetFullPath(Application.ExecutablePath);
        var dir = Path.GetDirectoryName(exe)!;

        int i = Array.IndexOf(args, CleanupArg);
        if (i >= 0 && i + 1 < args.Length) DeleteOldCopy(args[i + 1], exe);

        var installed = ReadInstallDir();
        if (installed != null && SamePath(installed, dir)) return true;

        var defaultDir = ChooseDefaultDir(installed, ParseRunValue(ReadRunValue()),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", AppName));

        while (true)
        {
            var target = PromptDir(defaultDir);
            if (target == null) return false;
            try
            {
                if (SamePath(target, dir))
                {
                    Register(target, exe);
                    return true;
                }
                Directory.CreateDirectory(target);
                var dest = Path.Combine(target, ExeName);
                File.Copy(exe, dest, true);
                Register(target, dest);
                relaunch = dest;
                return false;
            }
            catch (Exception ex)
            {
                MessageBox.Show($"无法安装到「{target}」：\n{ex.Message}\n\n请换一个目录（没有管理员权限时不要选 Program Files）。",
                    AppName, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                defaultDir = target;
            }
        }
    }

    private static string? PromptDir(string defaultDir)
    {
        // 默认目录不存在时先建出来以便对话框选中，用户没选它且为空则删掉
        bool created = false;
        try
        {
            if (!Directory.Exists(defaultDir)) { Directory.CreateDirectory(defaultDir); created = true; }
        }
        catch { /* 建不了就让对话框从上级开始 */ }

        using var dlg = new FolderBrowserDialog
        {
            Description = "选择 MaxDesktop 的安装目录\n程序、配置文件和日志都会放在这个目录",
            SelectedPath = defaultDir,
            ShowNewFolderButton = true,
        };
        var ok = dlg.ShowDialog() == DialogResult.OK && !string.IsNullOrWhiteSpace(dlg.SelectedPath);
        var chosen = ok ? Path.GetFullPath(dlg.SelectedPath) : null;

        if (created && (chosen == null || !SamePath(chosen, defaultDir)))
        {
            try { if (!Directory.EnumerateFileSystemEntries(defaultDir).Any()) Directory.Delete(defaultDir); }
            catch { /* 忽略 */ }
        }
        return chosen;
    }

    /// <summary>记录安装目录、迁移旧配置、把开机自启指向新位置。</summary>
    private static void Register(string dir, string exePath)
    {
        MigrateConfig(dir, AppConfig.LegacyDir, AppConfig.Dir);
        using (var key = Registry.CurrentUser.CreateSubKey(AppKey)) key.SetValue("InstallDir", dir);
        using var run = Registry.CurrentUser.OpenSubKey(RunKey, true);
        if (run?.GetValue(AppName) != null) run.SetValue(AppName, $"\"{exePath}\"");
    }

    /// <summary>目标目录还没有配置时，从旧位置复制一份（优先当前 exe 目录，其次旧版 %APPDATA%）。</summary>
    internal static void MigrateConfig(string targetDir, params string[] sourceDirs)
    {
        var dest = Path.Combine(targetDir, AppConfig.FileName);
        if (File.Exists(dest)) return;
        foreach (var src in sourceDirs.Reverse())
        {
            var path = Path.Combine(src, AppConfig.FileName);
            if (!SamePath(src, targetDir) && File.Exists(path))
            {
                File.Copy(path, dest);
                return;
            }
        }
    }

    /// <summary>新进程删掉移动前的旧 exe（旧进程可能还没完全退出，后台重试几秒）。</summary>
    private static void DeleteOldCopy(string oldExe, string currentExe)
    {
        if (SamePath(oldExe, currentExe) || !oldExe.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) return;
        ThreadPool.QueueUserWorkItem(_ =>
        {
            for (int n = 0; n < 50 && File.Exists(oldExe); n++)
            {
                try { File.Delete(oldExe); }
                catch { Thread.Sleep(200); }
            }
            try { File.Delete(oldExe + ".config"); } catch { /* 忽略 */ }
        });
    }

    private static string? ReadInstallDir()
    {
        using var key = Registry.CurrentUser.OpenSubKey(AppKey);
        return key?.GetValue("InstallDir") as string;
    }

    private static string? ReadRunValue()
    {
        using var key = Registry.CurrentUser.OpenSubKey(RunKey);
        return key?.GetValue(AppName) as string;
    }

    /// <summary>默认安装目录：已记录的安装目录 → 旧版开机自启所在目录 → %LOCALAPPDATA%\Programs\MaxDesktop。</summary>
    internal static string ChooseDefaultDir(string? installedDir, string? autoStartExe, string fallback)
    {
        if (!string.IsNullOrWhiteSpace(installedDir) && Directory.Exists(installedDir)) return installedDir!;
        if (!string.IsNullOrWhiteSpace(autoStartExe))
        {
            var d = Path.GetDirectoryName(autoStartExe);
            if (!string.IsNullOrEmpty(d) && Directory.Exists(d)) return d!;
        }
        return fallback;
    }

    /// <summary>开机自启注册表值形如 "C:\x\MaxDesktop.exe" 或带参数，取出 exe 路径。</summary>
    internal static string? ParseRunValue(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        var v = value!.Trim();
        if (v[0] == '"')
        {
            int end = v.IndexOf('"', 1);
            return end > 1 ? v.Substring(1, end - 1) : null;
        }
        int exe = v.IndexOf(".exe", StringComparison.OrdinalIgnoreCase);
        return exe > 0 ? v.Substring(0, exe + 4) : v;
    }

    internal static bool SamePath(string a, string b)
    {
        try
        {
            return string.Equals(Path.GetFullPath(a).TrimEnd('\\', '/'), Path.GetFullPath(b).TrimEnd('\\', '/'),
                StringComparison.OrdinalIgnoreCase);
        }
        catch
        {
            return false;
        }
    }
}
