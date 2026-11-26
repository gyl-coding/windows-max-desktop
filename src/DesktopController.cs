using System.Diagnostics;
using MaxDesktop.Interop;

namespace MaxDesktop;

/// <summary>
/// 核心逻辑：监听窗口最大化/还原，创建、切换、删除虚拟桌面。
/// WinEvent 回调只记录待处理窗口，真正的 COM 操作在定时器中执行（避免在回调里重入）。
/// </summary>
internal sealed class DesktopController : IDisposable
{
    private sealed record Managed(IntPtr Hwnd, Guid DesktopId, Guid OriginId, string Name);

    private enum PendingKind { Check, Closed }

    private static readonly Stopwatch Clock = Stopwatch.StartNew();
    private static long Now => Clock.ElapsedMilliseconds;

    private readonly VirtualDesktopService _vd;
    private AppConfig _config;

    private readonly Dictionary<IntPtr, Managed> _managed = new();
    /// <summary>已经是最大化、但不需要处理的窗口（启动前就最大化、被过滤等），直到它被还原。</summary>
    private readonly HashSet<IntPtr> _ignoredMaximized = new();
    private readonly Dictionary<IntPtr, (PendingKind Kind, long Tick)> _pending = new();
    private readonly List<(IntPtr Hwnd, PendingKind Kind)> _ready = new();

    private readonly Native.WinEventDelegate _callback; // 保持引用，防止被 GC
    private readonly List<IntPtr> _hooks = new();
    private readonly System.Windows.Forms.Timer _timer;
    private bool _busy;

    public DesktopController(VirtualDesktopService vd, AppConfig config)
    {
        _vd = vd;
        _config = config;
        _callback = OnWinEvent;
        _timer = new System.Windows.Forms.Timer { Interval = 40 };
        _timer.Tick += (_, _) => ProcessPending();
    }

    public int ManagedCount => _managed.Count;

    public void UpdateConfig(AppConfig config) => _config = config;

    public void Start()
    {
        // 记录启动时已最大化的窗口，避免一启动就全部被移走
        Native.EnumWindows((h, _) =>
        {
            if (Native.IsZoomed(h)) _ignoredMaximized.Add(h);
            return true;
        }, IntPtr.Zero);

        const uint flags = Native.WINEVENT_OUTOFCONTEXT | Native.WINEVENT_SKIPOWNPROCESS;
        _hooks.Add(Native.SetWinEventHook(Native.EVENT_OBJECT_LOCATIONCHANGE, Native.EVENT_OBJECT_LOCATIONCHANGE,
            IntPtr.Zero, _callback, 0, 0, flags));
        _hooks.Add(Native.SetWinEventHook(Native.EVENT_OBJECT_DESTROY, Native.EVENT_OBJECT_HIDE,
            IntPtr.Zero, _callback, 0, 0, flags));
        // 定时器默认关闭，仅在有待处理窗口时按需启动，空闲时零唤醒
        Log.Info($"开始监听，已忽略 {_ignoredMaximized.Count} 个启动前已最大化的窗口");
    }

    private void OnWinEvent(IntPtr hook, uint eventType, IntPtr hwnd, int idObject, int idChild, uint thread, uint time)
    {
        if (hwnd == IntPtr.Zero || idObject != Native.OBJID_WINDOW || idChild != Native.CHILDID_SELF) return;

        switch (eventType)
        {
            case Native.EVENT_OBJECT_DESTROY:
            case Native.EVENT_OBJECT_HIDE:
                _ignoredMaximized.Remove(hwnd);
                if (_managed.ContainsKey(hwnd)) Enqueue(hwnd, PendingKind.Closed);
                break;

            case Native.EVENT_OBJECT_SHOW:
                if (!Native.IsZoomed(hwnd)) break;
                if (!_config.HandleWindowsOpenedMaximized && !_managed.ContainsKey(hwnd))
                    _ignoredMaximized.Add(hwnd);
                else if (_config.Enabled)
                    Enqueue(hwnd, PendingKind.Check);
                break;

            case Native.EVENT_OBJECT_LOCATIONCHANGE:
                if (!_config.Enabled && _managed.Count == 0) break;
                // 快速预筛：只关心"已托管/已忽略窗口状态变化"或"新变成最大化"
                if (_managed.ContainsKey(hwnd) || _ignoredMaximized.Contains(hwnd) || Native.IsZoomed(hwnd))
                    Enqueue(hwnd, PendingKind.Check);
                break;
        }
    }

    private void Enqueue(IntPtr hwnd, PendingKind kind)
    {
        // Closed 优先级高于 Check，不被覆盖
        if (_pending.TryGetValue(hwnd, out var existing) && existing.Kind == PendingKind.Closed) kind = PendingKind.Closed;
        _pending[hwnd] = (kind, Now);
        if (!_timer.Enabled) _timer.Start();
    }

    private void ProcessPending()
    {
        if (_busy) return;
        if (_pending.Count == 0) { _timer.Stop(); return; }

        long now = Now;
        _ready.Clear();
        foreach (var kv in _pending)
        {
            if (now - kv.Value.Tick >= _config.SettleDelayMs)
                _ready.Add((kv.Key, kv.Value.Kind));
        }
        if (_ready.Count == 0) return;

        _busy = true;
        try
        {
            for (int i = 0; i < _ready.Count; i++)
            {
                var (hwnd, kind) = _ready[i];
                _pending.Remove(hwnd);
                try
                {
                    if (kind == PendingKind.Closed) HandleClosed(hwnd);
                    else HandleCheck(hwnd);
                }
                catch (Exception ex)
                {
                    Log.Error($"处理窗口 0x{hwnd.ToInt64():X} 失败", ex);
                }
            }
        }
        finally
        {
            _ready.Clear();
            _busy = false;
            if (_pending.Count == 0) _timer.Stop();
        }
    }

    private void HandleCheck(IntPtr hwnd)
    {
        if (!Native.IsWindow(hwnd))
        {
            _ignoredMaximized.Remove(hwnd);
            HandleClosed(hwnd);
            return;
        }

        bool zoomed = Native.IsZoomed(hwnd);
        bool iconic = Native.IsIconic(hwnd);

        if (_managed.TryGetValue(hwnd, out var m))
        {
            // 最小化不算取消最大化；还原为普通窗口才回到原桌面
            if (!zoomed && !iconic && Native.IsWindowVisible(hwnd)) Restore(m);
            return;
        }

        if (!zoomed)
        {
            if (!iconic) _ignoredMaximized.Remove(hwnd);
            return;
        }

        if (_ignoredMaximized.Contains(hwnd)) return;

        if (!_config.Enabled || !WindowInfo.IsAppWindow(hwnd)
            || !_config.IsProcessAllowed(WindowInfo.GetProcessName(WindowInfo.GetPid(hwnd))))
        {
            _ignoredMaximized.Add(hwnd);
            return;
        }

        MoveToNewDesktop(hwnd);
    }

    private void MoveToNewDesktop(IntPtr hwnd)
    {
        var origin = _vd.GetWindowDesktopId(hwnd) ?? _vd.GetCurrentDesktopId();
        var name = WindowInfo.BuildDesktopName(hwnd, _config.DesktopNameFormat);

        var desktop = _vd.CreateDesktop(name);
        try
        {
            _vd.MoveWindowToDesktop(hwnd, desktop);
        }
        catch (Exception ex)
        {
            Log.Error($"移动窗口「{name}」失败，撤销新建桌面", ex);
            _vd.RemoveDesktop(desktop, origin);
            _ignoredMaximized.Add(hwnd);
            return;
        }

        _managed[hwnd] = new Managed(hwnd, desktop, origin, name);
        _vd.SwitchTo(desktop);
        Native.ForceForeground(hwnd);
        Log.Info($"最大化：「{name}」→ 新桌面 {desktop}");
    }

    private void Restore(Managed m)
    {
        _managed.Remove(m.Hwnd);
        var origin = _vd.ResolveOrigin(m.OriginId, m.DesktopId);

        try
        {
            _vd.MoveWindowToDesktop(m.Hwnd, origin);
        }
        catch (Exception ex)
        {
            Log.Error($"移回窗口「{m.Name}」失败", ex);
        }

        _vd.SwitchTo(origin);
        _vd.RemoveDesktop(m.DesktopId, origin);
        Native.ForceForeground(m.Hwnd);
        Log.Info($"还原：「{m.Name}」→ 回到原桌面，已删除桌面 {m.DesktopId}");
    }

    private void HandleClosed(IntPtr hwnd)
    {
        if (!_managed.TryGetValue(hwnd, out var m)) return;
        _managed.Remove(hwnd);
        var origin = _vd.ResolveOrigin(m.OriginId, m.DesktopId);
        if (_vd.GetCurrentDesktopId() == m.DesktopId) _vd.SwitchTo(origin);
        _vd.RemoveDesktop(m.DesktopId, origin);
        Log.Info($"关闭/隐藏：「{m.Name}」，已删除桌面 {m.DesktopId}");
    }

    /// <summary>把所有托管窗口移回原桌面并删除自动创建的桌面。</summary>
    public void RestoreAll()
    {
        foreach (var m in _managed.Values.ToList())
        {
            try
            {
                var origin = _vd.ResolveOrigin(m.OriginId, m.DesktopId);
                if (Native.IsWindow(m.Hwnd)) _vd.MoveWindowToDesktop(m.Hwnd, origin);
                if (_vd.GetCurrentDesktopId() == m.DesktopId) _vd.SwitchTo(origin);
                _vd.RemoveDesktop(m.DesktopId, origin);
            }
            catch (Exception ex)
            {
                Log.Error($"恢复「{m.Name}」失败", ex);
            }
        }
        _managed.Clear();
    }

    public void Dispose()
    {
        _timer.Stop();
        _timer.Dispose();
        foreach (var h in _hooks) if (h != IntPtr.Zero) Native.UnhookWinEvent(h);
        _hooks.Clear();
    }
}
