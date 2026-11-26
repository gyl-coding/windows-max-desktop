using System.Diagnostics;
using MaxDesktop.Interop;

namespace MaxDesktop;

internal static class WindowInfo
{
    private static readonly HashSet<string> ShellClasses = new(StringComparer.OrdinalIgnoreCase)
    {
        "Progman", "WorkerW", "Shell_TrayWnd", "Shell_SecondaryTrayWnd",
        "Windows.UI.Core.CoreWindow", "XamlExplorerHostIslandWindow",
    };

    private static readonly uint OwnPid = (uint)Process.GetCurrentProcess().Id;

    public static uint GetPid(IntPtr hwnd)
    {
        Native.GetWindowThreadProcessId(hwnd, out var pid);
        return pid;
    }

    public static string GetProcessName(uint pid)
    {
        var path = Native.GetProcessPath(pid);
        if (path != null) return Path.GetFileNameWithoutExtension(path);
        try { using var p = Process.GetProcessById((int)pid); return p.ProcessName; }
        catch { return "unknown"; }
    }

    /// <summary>是否为可处理的普通顶层应用窗口（不含进程过滤）。</summary>
    public static bool IsAppWindow(IntPtr hwnd)
    {
        if (!Native.IsWindow(hwnd) || !Native.IsWindowVisible(hwnd)) return false;
        if (Native.GetAncestor(hwnd, Native.GA_ROOT) != hwnd) return false;
        if (Native.GetWindow(hwnd, Native.GW_OWNER) != IntPtr.Zero) return false; // 对话框等附属窗口

        long style = Native.GetWindowLongPtr(hwnd, Native.GWL_STYLE).ToInt64();
        long exStyle = Native.GetWindowLongPtr(hwnd, Native.GWL_EXSTYLE).ToInt64();
        if ((style & Native.WS_CHILD) != 0) return false;
        if ((exStyle & (Native.WS_EX_TOOLWINDOW | Native.WS_EX_NOACTIVATE)) != 0) return false;

        if (ShellClasses.Contains(Native.GetClassName(hwnd))) return false;
        if (GetPid(hwnd) == OwnPid) return false;
        return true;
    }

    /// <summary>生成桌面名称。</summary>
    public static string BuildDesktopName(IntPtr hwnd, string format)
    {
        uint pid = GetPid(hwnd);
        var path = Native.GetProcessPath(pid);
        var process = path != null ? Path.GetFileNameWithoutExtension(path) : GetProcessName(pid);
        var title = Native.GetWindowTitle(hwnd);

        string name;
        if (string.Equals(process, "ApplicationFrameHost", StringComparison.OrdinalIgnoreCase))
        {
            // UWP 应用由 ApplicationFrameHost 托管，用窗口标题作为名称
            name = string.IsNullOrWhiteSpace(title) ? process : title;
        }
        else
        {
            name = process;
            if (path != null)
            {
                try
                {
                    var desc = FileVersionInfo.GetVersionInfo(path).FileDescription;
                    if (!string.IsNullOrWhiteSpace(desc)) name = desc.Trim();
                }
                catch { /* 忽略 */ }
            }
        }

        var result = format.Replace("{name}", name).Replace("{title}", title).Replace("{process}", process).Trim();
        if (string.IsNullOrEmpty(result)) result = process;
        return result.Length > 40 ? result.Substring(0, 40) : result;
    }
}
