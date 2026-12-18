using Microsoft.Win32;

namespace MaxDesktop;

internal enum InstallAction { RunHere, AutoInstall, Prompt }

/// <summary>
/// 首次运行时弹窗选择安装目录，把 exe 移过去并迁移配置；之后再运行新版本自动覆盖到原目录。
/// 安装目录同时记录在 HKCU\Software\MaxDesktop\InstallDir 与配置文件的 InstallDir，配置/日志与 exe 同目录。
/// </summary>
internal static class Installer
{
    public const string CleanupArg = "--cleanup";
    public const string AppName = "MaxDesktop";
    internal const string AppKey = @"Software\MaxDesktop";
    private const string ExeName = "MaxDesktop.exe";

    /// <summary>已安装目录：注册表记录 → 当前目录配置文件里记录的就是当前目录（便携拷贝） → 开机自启指向的目录（含 MaxDesktop.exe）。</summary>
    public static string? FindInstallDir(string exeDir) =>
        ResolveInstallDir(ReadInstallDir(), AppConfig.ReadInstallDir(Path.Combine(exeDir, AppConfig.FileName)),
            exeDir, ParseRunValue(AutoStart.Read()));

    internal static string? ResolveInstallDir(string? registryDir, string? localConfigDir, string exeDir, string? autoStartExe)
    {
        if (!string.IsNullOrWhiteSpace(registryDir) && Directory.Exists(registryDir)) return Path.GetFullPath(registryDir!);
        if (!string.IsNullOrWhiteSpace(localConfigDir) && SamePath(localConfigDir!, exeDir)) return exeDir;
        if (!string.IsNullOrWhiteSpace(autoStartExe))
        {
            var d = Path.GetDirectoryName(autoStartExe);
            if (!string.IsNullOrEmpty(d) && Directory.Exists(d) && File.Exists(Path.Combine(d, ExeName))) return d;
        }
        return null;
    }

    internal static InstallAction Decide(string exeDir, string? installedDir) =>
        installedDir == null ? InstallAction.Prompt
            : SamePath(installedDir, exeDir) ? InstallAction.RunHere
            : InstallAction.AutoInstall;

    /// <summary>安装目录里 exe 的版本；读取失败返回 null。</summary>
    public static Version? InstalledVersion(string dir)
    {
        try
        {
            var p = Path.Combine(dir, ExeName);
            return File.Exists(p) ? Updater.Normalize(System.Reflection.AssemblyName.GetAssemblyName(p).Version) : null;
        }
        catch { return null; }
    }

    /// <summary>在安装目录运行：清理旧文件，必要时补记安装目录（注册表 + 配置文件）。</summary>
    public static void OnRunHere(string[] args, string exe, string dir)
    {
        int i = Array.IndexOf(args, CleanupArg);
        if (i >= 0 && i + 1 < args.Length) DeleteOldCopy(args[i + 1], exe);
        DeleteOldCopy(Path.Combine(dir, UpdateApplier.OldFileName), exe); // 上次更新/覆盖安装留下的旧文件
        var reg = ReadInstallDir();
        var cfg = AppConfig.ReadInstallDir(Path.Combine(dir, AppConfig.FileName));
        if (reg == null || !SamePath(reg, dir) || cfg == null || !SamePath(cfg, dir)) Register(dir, exe);
    }

    /// <summary>已安装过：直接覆盖安装到原目录（不弹窗），返回新位置；失败提示后返回 null（调用方改为弹窗选择）。</summary>
    public static string? TryAutoInstall(string exe, string dir)
    {
        try
        {
            var dest = CopyInto(dir, exe);
            Register(dir, dest);
            return dest;
        }
        catch (Exception ex)
        {
            Log.Error($"自动安装到「{dir}」失败", ex);
            MessageBox.Show($"无法自动安装到「{dir}」：\n{ex.Message}\n\n请重新选择安装目录。",
                AppName, MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return null;
        }
    }

    /// <summary>首次安装弹窗选择目录。返回 true 表示就在当前目录运行；false 时 relaunch 非空表示已复制到新目录需重启，为空表示用户取消。</summary>
    public static bool PromptInstall(string exe, string? installedDir, out string? relaunch)
    {
        relaunch = null;
        var exeDir = Path.GetDirectoryName(exe)!;
        var defaultDir = ChooseDefaultDir(installedDir, ParseRunValue(AutoStart.Read()),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", AppName));

        while (true)
        {
            var target = PromptDir(defaultDir);
            if (target == null) return false;
            try
            {
                if (SamePath(target, exeDir))
                {
                    Register(target, exe);
                    return true;
                }
                var dest = CopyInto(target, exe);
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

    /// <summary>复制到安装目录。旧进程可能还没完全退出：运行中的 exe 只能改名不能覆盖，所以先把旧 exe 改名为 MaxDesktop.old.exe；失败回滚。</summary>
    internal static string CopyInto(string dir, string sourceExe)
    {
        Directory.CreateDirectory(dir);
        var dest = Path.Combine(dir, ExeName);
        var old = Path.Combine(dir, UpdateApplier.OldFileName);
        bool moved = false;
        if (File.Exists(dest))
        {
            if (File.Exists(old)) File.Delete(old);
            File.Move(dest, old);
            moved = true;
        }
        try
        {
            File.Copy(sourceExe, dest);
        }
        catch
        {
            if (moved && !File.Exists(dest)) File.Move(old, dest);
            throw;
        }
        return dest;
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

    /// <summary>记录安装目录（注册表 + 配置文件）、迁移旧配置、把开机自启指向新位置。</summary>
    private static void Register(string dir, string exePath)
    {
        MigrateConfig(dir, AppConfig.LegacyDir, AppConfig.Dir);
        using (var key = Registry.CurrentUser.CreateSubKey(AppKey)) key.SetValue("InstallDir", dir);
        var cfgPath = Path.Combine(dir, AppConfig.FileName);
        var recorded = AppConfig.ReadInstallDir(cfgPath);
        if (recorded == null || !SamePath(recorded, dir)) AppConfig.Modify(cfgPath, c => c.InstallDir = dir);
        AutoStart.Retarget(exePath);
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
        if (!File.Exists(oldExe)) return;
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
