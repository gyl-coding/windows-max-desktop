using Microsoft.Win32;

namespace MaxDesktop;

/// <summary>开机自启（HKCU\...\Run）读写，托盘菜单与安装器共用。</summary>
internal static class AutoStart
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ValueName = "MaxDesktop";

    public static string? Read()
    {
        using var k = Registry.CurrentUser.OpenSubKey(RunKey);
        return k?.GetValue(ValueName) as string;
    }

    public static bool IsEnabled => Read() != null;

    public static void Enable(string exePath)
    {
        using var k = Registry.CurrentUser.CreateSubKey(RunKey);
        k.SetValue(ValueName, $"\"{exePath}\"");
    }

    public static void Disable()
    {
        using var k = Registry.CurrentUser.OpenSubKey(RunKey, true);
        k?.DeleteValue(ValueName, false);
    }

    /// <summary>已开启时把路径改到新位置（安装/移动后调用）。</summary>
    public static void Retarget(string exePath)
    {
        if (IsEnabled) Enable(exePath);
    }
}
