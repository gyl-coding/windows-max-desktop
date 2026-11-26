using System.Globalization;
using System.Text;

namespace MaxDesktop;

internal enum FilterMode
{
    /// <summary>除排除列表外的所有软件都生效</summary>
    Blacklist,
    /// <summary>仅包含列表中的软件生效</summary>
    Whitelist,
}

/// <summary>
/// 配置，保存为 INI 格式（key=value，; 开头为注释），无需任何第三方库。
/// </summary>
internal sealed class AppConfig
{
    public static string Dir { get; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "MaxDesktop");

    public static string FilePath { get; } = Path.Combine(Dir, "config.ini");

    public bool Enabled { get; set; } = true;
    public FilterMode Mode { get; set; } = FilterMode.Blacklist;

    public List<string> ExcludedProcesses { get; set; } =
    [
        "ShellExperienceHost", "StartMenuExperienceHost", "SearchHost", "SearchApp",
        "TextInputHost", "LockApp", "Taskmgr",
    ];

    public List<string> IncludedProcesses { get; set; } = [];
    public bool HandleWindowsOpenedMaximized { get; set; } = false;
    public int SettleDelayMs { get; set; } = 150;
    public bool RestoreOnExit { get; set; } = true;
    public string DesktopNameFormat { get; set; } = "{name}";

    public static AppConfig Load()
    {
        var cfg = new AppConfig();
        if (!File.Exists(FilePath))
        {
            cfg.Save();
            return cfg;
        }

        try
        {
            foreach (var raw in File.ReadAllLines(FilePath, Encoding.UTF8))
            {
                var line = raw.Trim();
                if (line.Length == 0 || line.StartsWith(";") || line.StartsWith("#") || line.StartsWith("[")) continue;
                int eq = line.IndexOf('=');
                if (eq <= 0) continue;
                cfg.Apply(line.Substring(0, eq).Trim(), line.Substring(eq + 1).Trim());
            }
        }
        catch (Exception ex)
        {
            Log.Error("读取配置失败，使用默认配置", ex);
            return new AppConfig();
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
            case "settledelayms":
                if (int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var d)) SettleDelayMs = Math.Max(0, d);
                break;
            case "restoreonexit": RestoreOnExit = ParseBool(value, RestoreOnExit); break;
            case "desktopnameformat": if (value.Length > 0) DesktopNameFormat = value; break;
        }
    }

    private static bool ParseBool(string v, bool def) =>
        v.Equals("true", StringComparison.OrdinalIgnoreCase) || v == "1" ||
        (!v.Equals("false", StringComparison.OrdinalIgnoreCase) && v != "0" && def);

    private static List<string> ParseList(string v) =>
        v.Split(new[] { ',', '，', ';' }, StringSplitOptions.RemoveEmptyEntries)
            .Select(s => s.Trim()).Where(s => s.Length > 0).ToList();

    public void Save()
    {
        Directory.CreateDirectory(Dir);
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
            
            ; 窗口状态稳定多少毫秒后再处理（避开最大化动画）
            SettleDelayMs={SettleDelayMs}
            
            ; 退出程序时把窗口移回原桌面并删除自动创建的桌面
            RestoreOnExit={B(RestoreOnExit)}
            
            ; 桌面名称格式：{"{name}"}=软件名称 {"{title}"}=窗口标题 {"{process}"}=进程名
            DesktopNameFormat={DesktopNameFormat}
            
            """;
        File.WriteAllText(FilePath, text, new UTF8Encoding(true));
    }

    public bool IsProcessAllowed(string processName)
    {
        bool Contains(List<string> list) =>
            list.Any(p => string.Equals(Path.GetFileNameWithoutExtension(p), processName, StringComparison.OrdinalIgnoreCase));

        return Mode == FilterMode.Whitelist ? Contains(IncludedProcesses) : !Contains(ExcludedProcesses);
    }
}
