using System.Globalization;
using System.Text;

namespace MaxDesktop;

internal enum FilterMode
{
    Blacklist,
    Whitelist,
}

internal sealed class AppConfig
{
    /// <summary>配置与日志放在 exe 所在目录（安装目录）。</summary>
    public static string Dir { get; } = AppDomain.CurrentDomain.BaseDirectory.TrimEnd('\\', '/');

    /// <summary>旧版本的配置目录，安装时迁移用。</summary>
    public static string LegacyDir { get; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "MaxDesktop");

    public const string FileName = "config.ini";
    public static string FilePath { get; } = Path.Combine(Dir, FileName);

    public bool Enabled { get; set; } = true;
    public FilterMode Mode { get; set; } = FilterMode.Blacklist;

    public List<string> ExcludedProcesses
    {
        get => _excluded;
        set { _excluded = value; _excludedSet = null; }
    }

    public List<string> IncludedProcesses
    {
        get => _included;
        set { _included = value; _includedSet = null; }
    }

    private List<string> _excluded =
    [
        "ShellExperienceHost", "StartMenuExperienceHost", "SearchHost", "SearchApp",
        "TextInputHost", "LockApp", "Taskmgr",
    ];

    private List<string> _included = [];
    private HashSet<string>? _excludedSet, _includedSet;

    public bool HandleWindowsOpenedMaximized { get; set; } = true;
    public bool ReturnHomeOnMinimize { get; set; } = true;
    public int SettleDelayMs { get; set; } = 150;
    public bool RestoreOnExit { get; set; } = true;
    public UpdateInterval UpdateInterval { get; set; } = UpdateInterval.Day;
    public bool VerboseLog { get; set; }
    public string InstallDir { get; set; } = "";
    public string DesktopNameFormat { get; set; } = "{name}";

    public static AppConfig Load() => Load(FilePath);

    /// <summary>以磁盘上的配置为准修改部分字段并保存，避免覆盖用户手动改过但还没重新加载的内容。</summary>
    public static AppConfig Modify(Action<AppConfig> change) => Modify(FilePath, change);

    internal static AppConfig Modify(string path, Action<AppConfig> change)
    {
        var c = Load(path);
        change(c);
        c.Save(path);
        return c;
    }

    public static AppConfig SaveEnabled(bool enabled) => SaveEnabled(FilePath, enabled);

    internal static AppConfig SaveEnabled(string path, bool enabled) => Modify(path, c => c.Enabled = enabled);

    /// <summary>读取配置文件里的 InstallDir；文件不存在或未记录返回 null，不会创建文件。</summary>
    internal static string? ReadInstallDir(string path)
    {
        if (!File.Exists(path)) return null;
        try
        {
            var d = Parse(File.ReadAllLines(path, Encoding.UTF8)).InstallDir;
            return string.IsNullOrWhiteSpace(d) ? null : d;
        }
        catch { return null; }
    }

    internal static AppConfig Load(string path)
    {
        if (!File.Exists(path))
        {
            var cfg = new AppConfig();
            cfg.Save(path);
            return cfg;
        }

        try
        {
            return Parse(File.ReadAllLines(path, Encoding.UTF8));
        }
        catch (Exception ex)
        {
            Log.Error("读取配置失败，使用默认配置", ex);
            return new AppConfig();
        }
    }

    internal static AppConfig Parse(IEnumerable<string> lines)
    {
        var cfg = new AppConfig();
        foreach (var raw in lines)
        {
            var line = raw.Trim();
            if (line.Length == 0 || line[0] is ';' or '#' or '[') continue;
            int eq = line.IndexOf('=');
            if (eq <= 0) continue;
            cfg.Apply(line.Substring(0, eq).Trim(), line.Substring(eq + 1).Trim());
        }
        return cfg;
    }

    private void Apply(string key, string value)
    {
        switch (key.ToLowerInvariant())
        {
            case "enabled": Enabled = ParseBool(value, Enabled); break;
            case "mode": if (Enum.TryParse<FilterMode>(value, true, out var m)) Mode = m; break;
            case "excludedprocesses": ExcludedProcesses = ParseList(value); break;
            case "includedprocesses": IncludedProcesses = ParseList(value); break;
            case "handlewindowsopenedmaximized": HandleWindowsOpenedMaximized = ParseBool(value, HandleWindowsOpenedMaximized); break;
            case "returnhomeonminimize": ReturnHomeOnMinimize = ParseBool(value, ReturnHomeOnMinimize); break;
            case "settledelayms":
                if (int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var d)) SettleDelayMs = Math.Max(0, d);
                break;
            case "restoreonexit": RestoreOnExit = ParseBool(value, RestoreOnExit); break;
            case "updateinterval":
                if (Enum.TryParse<UpdateInterval>(value, true, out var ui) && Enum.IsDefined(typeof(UpdateInterval), ui))
                    UpdateInterval = ui;
                break;
            case "verboselog": VerboseLog = ParseBool(value, VerboseLog); break;
            case "installdir": InstallDir = value; break;
            case "desktopnameformat": if (value.Length > 0) DesktopNameFormat = value; break;
        }
    }

    private static bool ParseBool(string v, bool def) =>
        v.Equals("true", StringComparison.OrdinalIgnoreCase) || v == "1" ||
        (!v.Equals("false", StringComparison.OrdinalIgnoreCase) && v != "0" && def);

    private static List<string> ParseList(string v) =>
        v.Split(new[] { ',', '，', ';' }, StringSplitOptions.RemoveEmptyEntries)
            .Select(s => s.Trim()).Where(s => s.Length > 0).ToList();

    public void Save() => Save(FilePath);

    internal void Save(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        string B(bool b) => b ? "true" : "false";
        var text = $"""
            ; MaxDesktop 配置文件，修改后在托盘菜单点"重新加载配置"
            
            ; 总开关
            Enabled={B(Enabled)}
            
            ; Blacklist = 除 ExcludedProcesses 外都生效；Whitelist = 仅 IncludedProcesses 生效
            Mode={Mode}
            
            ; 进程名（不含 .exe），逗号分隔，不区分大小写
            ExcludedProcesses={string.Join(", ", ExcludedProcesses)}
            IncludedProcesses={string.Join(", ", IncludedProcesses)}
            
            ; 软件启动时就是最大化状态，是否也移到新桌面
            HandleWindowsOpenedMaximized={B(HandleWindowsOpenedMaximized)}
            
            ; 最小化时回到主桌面并删除临时桌面（从任务栏恢复时会重新建桌面）
            ReturnHomeOnMinimize={B(ReturnHomeOnMinimize)}
            
            ; 窗口状态稳定多少毫秒后再处理（避开最大化动画）
            SettleDelayMs={SettleDelayMs}
            
            ; 退出程序时把窗口移回原桌面并删除自动创建的桌面
            RestoreOnExit={B(RestoreOnExit)}
            
            ; 自动检查更新频率：Hour=每小时 Day=每天 Week=每周 Off=关闭（优先从 Gitee 获取，失败再从 GitHub）
            UpdateInterval={UpdateInterval}
            
            ; 是否记录日常操作日志（最大化/还原/检查更新等），排查问题时再打开；警告和错误始终记录
            VerboseLog={B(VerboseLog)}
            
            ; 安装目录（安装或更新时自动记录，以后运行新版本会自动安装到这里）
            InstallDir={InstallDir}
            
            ; 桌面名称格式：{"{name}"}=软件名称 {"{title}"}=窗口标题 {"{process}"}=进程名
            DesktopNameFormat={DesktopNameFormat}
            
            """;
        File.WriteAllText(path, text, new UTF8Encoding(true));
    }

    /// <summary>进程名过滤，列表预先转成 HashSet，O(1) 查询。</summary>
    public bool IsProcessAllowed(string processName)
    {
        return Mode == FilterMode.Whitelist
            ? (_includedSet ??= ToSet(_included)).Contains(processName)
            : !(_excludedSet ??= ToSet(_excluded)).Contains(processName);
    }

    private static HashSet<string> ToSet(List<string> list)
    {
        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var p in list) set.Add(Path.GetFileNameWithoutExtension(p));
        return set;
    }
}
