using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace MaxDesktop.Tests;

/// <summary>内存中的虚拟桌面模拟：窗口归属、当前桌面、删除时剩余窗口移到 fallback。</summary>
internal sealed class FakeDesktops : IVirtualDesktops
{
    public readonly List<Guid> Desktops = new();
    public readonly Dictionary<IntPtr, Guid> WindowDesktop = new();
    public readonly Dictionary<Guid, string> Names = new();
    public readonly List<string> Calls = new();
    public Guid Current;
    public bool FailMove;
    public Action? OnCreate;

    public FakeDesktops()
    {
        Current = Add("Default");
    }

    public Guid Default => Desktops[0];

    public Guid Add(string name)
    {
        var id = Guid.NewGuid();
        Desktops.Add(id);
        Names[id] = name;
        return id;
    }

    public Guid DesktopOf(IntPtr hwnd) => WindowDesktop.TryGetValue(hwnd, out var d) ? d : Default;

    public Guid? Find(string name) => Desktops.Where(d => Names[d] == name).Select(d => (Guid?)d).FirstOrDefault();

    public Guid GetCurrentDesktopId() { Calls.Add("GetCurrent"); return Current; }

    public Guid? GetWindowDesktopId(IntPtr hwnd) => DesktopOf(hwnd);

    public IReadOnlyList<Guid> GetDesktopIds() => Desktops.ToList();

    public Guid CreateDesktop(string name)
    {
        OnCreate?.Invoke();
        Calls.Add("Create:" + name);
        return Add(name);
    }

    public bool DesktopExists(Guid id) => Desktops.Contains(id);

    public void MoveWindowToDesktop(IntPtr hwnd, Guid desktopId)
    {
        if (FailMove) throw new InvalidOperationException("move failed");
        if (!Desktops.Contains(desktopId)) throw new ArgumentException("no desktop");
        Calls.Add("Move");
        WindowDesktop[hwnd] = desktopId;
    }

    public void SwitchTo(Guid desktopId)
    {
        if (!Desktops.Contains(desktopId)) throw new ArgumentException("no desktop");
        Calls.Add("Switch:" + Names[desktopId]);
        Current = desktopId;
    }

    public void RemoveDesktop(Guid desktopId, Guid fallbackId)
    {
        if (!Desktops.Contains(desktopId)) return;
        Calls.Add("Remove:" + Names[desktopId]);
        foreach (var w in WindowDesktop.Where(kv => kv.Value == desktopId).Select(kv => kv.Key).ToList())
            WindowDesktop[w] = fallbackId;
        if (Current == desktopId) Current = fallbackId;
        Desktops.Remove(desktopId);
    }
}

internal sealed class FakeWindow
{
    public bool Alive = true, Zoomed, Iconic, Visible = true, AppWindow = true;
    public string Process = "app";
    public string Name = "App";
}

internal sealed class FakeWindows : IWindowSystem
{
    public readonly Dictionary<IntPtr, FakeWindow> Windows = new();
    public IntPtr Foreground;
    public int ZoomQueries;
    private long _next = 0x1000;

    public IntPtr Create(string name, string? process = null)
    {
        var h = new IntPtr(_next += 0x10);
        Windows[h] = new FakeWindow { Name = name, Process = process ?? name.ToLowerInvariant() };
        return h;
    }

    public FakeWindow this[IntPtr h] => Windows[h];

    private FakeWindow? Get(IntPtr h) => Windows.TryGetValue(h, out var w) && w.Alive ? w : null;

    public bool IsWindow(IntPtr hwnd) => Get(hwnd) != null;
    public bool IsZoomed(IntPtr hwnd) { ZoomQueries++; return Get(hwnd)?.Zoomed ?? false; }
    public bool IsIconic(IntPtr hwnd) => Get(hwnd)?.Iconic ?? false;
    public bool IsVisible(IntPtr hwnd) => Get(hwnd)?.Visible ?? false;
    public bool IsAppWindow(IntPtr hwnd) => Get(hwnd)?.AppWindow ?? false;
    public string GetProcessName(IntPtr hwnd) => Get(hwnd)?.Process ?? "unknown";
    public string BuildDesktopName(IntPtr hwnd, string format) =>
        WindowInfo.FormatName(format, Windows[hwnd].Name, Windows[hwnd].Name, Windows[hwnd].Process);
    public void ForceForeground(IntPtr hwnd) => Foreground = hwnd;
}

internal static class TestLog
{
    /// <summary>测试期间日志写到临时目录，不污染用户的 %APPDATA%。</summary>
    [System.Runtime.CompilerServices.ModuleInitializer]
    internal static void Init() =>
        Log.FilePath = Path.Combine(Path.GetTempPath(), "MaxDesktop.Tests", "log.txt");
}
