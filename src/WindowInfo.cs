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

    private static readonly uint OwnPid = Native.GetCurrentProcessId();
    private static readonly BoundedCache<string, string> Descriptions = new(64, StringComparer.OrdinalIgnoreCase);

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
                var desc = Descriptions.GetOrAdd(path, ReadDescription);
                if (desc.Length > 0) name = desc;
            }
        }

        return FormatName(format, name, title, process);
    }

    private static string ReadDescription(string path)
    {
        try { return FileVersionInfo.GetVersionInfo(path).FileDescription?.Trim() ?? ""; }
        catch { return ""; }
    }

    internal const int MaxNameLength = 40;

    internal static string FormatName(string format, string name, string title, string process)
    {
        var result = format.Replace("{name}", name).Replace("{title}", title).Replace("{process}", process).Trim();
        if (result.Length == 0) result = process;
        return result.Length > MaxNameLength ? result.Substring(0, MaxNameLength) : result;
    }
}

/// <summary>容量有限的简单缓存：满了直接清空，避免无限增长。仅 UI 线程使用。</summary>
internal sealed class BoundedCache<TKey, TValue>(int capacity, IEqualityComparer<TKey>? comparer = null)
{
    private readonly Dictionary<TKey, TValue> _map = new(comparer);
    public int Count => _map.Count;

    public TValue GetOrAdd(TKey key, Func<TKey, TValue> factory)
    {
        if (_map.TryGetValue(key, out var v)) return v;
        v = factory(key);
        if (_map.Count >= capacity) _map.Clear();
        _map[key] = v;
        return v;
    }
}

internal sealed class Win32WindowSystem : IWindowSystem
{
    public static readonly Win32WindowSystem Instance = new();

    private Win32WindowSystem() { }

    public bool IsWindow(IntPtr hwnd) => Native.IsWindow(hwnd);
    public bool IsZoomed(IntPtr hwnd) => Native.IsZoomed(hwnd);
    public bool IsIconic(IntPtr hwnd) => Native.IsIconic(hwnd);
    public bool IsVisible(IntPtr hwnd) => Native.IsWindowVisible(hwnd);
    public bool IsAppWindow(IntPtr hwnd) => WindowInfo.IsAppWindow(hwnd);
    public string GetProcessName(IntPtr hwnd) => WindowInfo.GetProcessName(WindowInfo.GetPid(hwnd));
    public string BuildDesktopName(IntPtr hwnd, string format) => WindowInfo.BuildDesktopName(hwnd, format);
    public void ForceForeground(IntPtr hwnd) => Native.ForceForeground(hwnd);
}
