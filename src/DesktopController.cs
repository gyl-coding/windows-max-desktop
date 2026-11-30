using MaxDesktop.Interop;

namespace MaxDesktop;

/// <summary>
/// 核心逻辑：窗口最大化 → 新建桌面；取消最大化 → 回到「主桌面」；关闭/隐藏 → 回到上一个访问的桌面。
/// 不直接依赖钩子与定时器（由 <see cref="WinEventMonitor"/> 驱动），所有方法需在 UI 线程调用。
/// </summary>
internal sealed class DesktopController
{
    /// <param name="HomeId">「主桌面」：最近的非托管祖先桌面，取消最大化时回到这里。</param>
    private sealed class Managed(IntPtr hwnd, Guid desktopId, Guid homeId, string name)
    {
        public readonly IntPtr Hwnd = hwnd;
        public readonly Guid DesktopId = desktopId;
        public readonly Guid HomeId = homeId;
        public readonly string Name = name;
    }

    private enum PendingKind : byte { Check, Closed }

    private const int MaxHistory = 32;

    private readonly IVirtualDesktops _vd;
    private readonly IWindowSystem _win;
    private AppConfig _config;

    private readonly Dictionary<IntPtr, Managed> _managed = new();
    private readonly Dictionary<Guid, Managed> _byDesktop = new();
    /// <summary>已经是最大化、但不需要处理的窗口（启动前就最大化、被过滤等），直到它被还原。</summary>
    private readonly HashSet<IntPtr> _ignoredMaximized = new();
    private readonly Dictionary<IntPtr, (PendingKind Kind, long Tick)> _pending = new();
    private readonly List<(IntPtr Hwnd, PendingKind Kind)> _ready = new();

    /// <summary>桌面访问记录，末尾为最近访问。仅在存在托管桌面时跟踪。</summary>
    private readonly List<Guid> _history = new();
    private bool _syncPending;
    private long _syncTick;
    private IntPtr _syncHwnd;

    private bool _busy;

    public DesktopController(IVirtualDesktops vd, IWindowSystem win, AppConfig config)
    {
        _vd = vd;
        _win = win;
        _config = config;
    }

    public int ManagedCount => _managed.Count;
    public bool HasPending => _pending.Count > 0 || _syncPending;
    internal IReadOnlyList<Guid> History => _history;

    public void UpdateConfig(AppConfig config) => _config = config;

    /// <summary>记录启动时已最大化的窗口，避免一启动就全部被移走。</summary>
    public void IgnoreExisting(IntPtr hwnd) => _ignoredMaximized.Add(hwnd);

    /// <summary>处理钩子事件（只入队，不做 COM 调用）。返回 true 表示有待处理任务。</summary>
    public bool OnWinEvent(uint eventType, IntPtr hwnd, long now)
    {
        switch (eventType)
        {
            case Native.EVENT_SYSTEM_FOREGROUND:
                // 没有托管桌面时无需跟踪访问记录，零开销
                if (_managed.Count == 0) return false;
                _syncPending = true;
                _syncTick = now;
                _syncHwnd = hwnd;
                return true;

            case Native.EVENT_OBJECT_DESTROY:
            case Native.EVENT_OBJECT_HIDE:
                _ignoredMaximized.Remove(hwnd);
                if (!_managed.ContainsKey(hwnd)) return false;
                Enqueue(hwnd, PendingKind.Closed, now);
                return true;

            case Native.EVENT_OBJECT_SHOW:
                if (!_win.IsZoomed(hwnd)) return false;
                if (!_config.HandleWindowsOpenedMaximized && !_managed.ContainsKey(hwnd))
                {
                    _ignoredMaximized.Add(hwnd);
                    return false;
                }
                if (!_config.Enabled) return false;
                Enqueue(hwnd, PendingKind.Check, now);
                return true;

            case Native.EVENT_OBJECT_LOCATIONCHANGE:
                // 热路径：先查字典，最后才做一次 IsZoomed 系统调用
                if (_managed.ContainsKey(hwnd) || _ignoredMaximized.Contains(hwnd)
                    || (_config.Enabled && _win.IsZoomed(hwnd)))
                {
                    Enqueue(hwnd, PendingKind.Check, now);
                    return true;
                }
                return false;
        }
        return false;
    }

    private void Enqueue(IntPtr hwnd, PendingKind kind, long now)
    {
        // Closed 优先级高于 Check，不被覆盖
        if (_pending.TryGetValue(hwnd, out var existing) && existing.Kind == PendingKind.Closed) kind = PendingKind.Closed;
        _pending[hwnd] = (kind, now);
    }

    /// <summary>处理已稳定（超过 SettleDelayMs）的事件。</summary>
    public void ProcessPending(long now)
    {
        if (_busy) return; // COM 调用期间可能泵消息导致重入
        _busy = true;
        try
        {
            int delay = _config.SettleDelayMs;
            if (_syncPending && now - _syncTick >= delay) SyncCurrentDesktop();
            if (_pending.Count == 0) return;

            foreach (var kv in _pending)
                if (now - kv.Value.Tick >= delay) _ready.Add((kv.Key, kv.Value.Kind));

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
        }
    }

    private void SyncCurrentDesktop()
    {
        _syncPending = false;
        try
        {
            // 前台是托管窗口时直接得知所在桌面，省一次跨进程 COM 调用
            Visit(_managed.TryGetValue(_syncHwnd, out var m) ? m.DesktopId : _vd.GetCurrentDesktopId());
        }
        catch (Exception ex)
        {
            Log.Error("同步当前桌面失败", ex);
        }
    }

    private void HandleCheck(IntPtr hwnd)
    {
        if (!_win.IsWindow(hwnd))
        {
            _ignoredMaximized.Remove(hwnd);
            HandleClosed(hwnd);
            return;
        }

        bool zoomed = _win.IsZoomed(hwnd);
        bool iconic = _win.IsIconic(hwnd);

        if (_managed.TryGetValue(hwnd, out var m))
        {
            if (iconic)
            {
                // 最小化：回主桌面并删临时桌面；窗口仍是"最大化"状态，从任务栏恢复时会重新建桌面
                if (_config.ReturnHomeOnMinimize) Restore(m, focus: false);
            }
            else if (!zoomed && _win.IsVisible(hwnd))
            {
                Restore(m, focus: true);
            }
            return;
        }

        if (!zoomed)
        {
            if (!iconic) _ignoredMaximized.Remove(hwnd);
            return;
        }

        if (_ignoredMaximized.Contains(hwnd)) return;

        if (!_config.Enabled || !_win.IsAppWindow(hwnd) || !_config.IsProcessAllowed(_win.GetProcessName(hwnd)))
        {
            _ignoredMaximized.Add(hwnd);
            return;
        }

        MoveToNewDesktop(hwnd);
    }

    private void MoveToNewDesktop(IntPtr hwnd)
    {
        var current = _vd.GetCurrentDesktopId();
        var origin = _vd.GetWindowDesktopId(hwnd) ?? current;
        // 在托管桌面上再最大化另一个窗口时，主桌面沿用该托管桌面的主桌面，而不是这个临时桌面
        var home = _byDesktop.TryGetValue(origin, out var parent) ? parent.HomeId : origin;
        var name = _win.BuildDesktopName(hwnd, _config.DesktopNameFormat);

        var desktop = _vd.CreateDesktop(name);
        try
        {
            _vd.MoveWindowToDesktop(hwnd, desktop);
        }
        catch (Exception ex)
        {
            Log.Error($"移动窗口「{name}」失败，撤销新建桌面", ex);
            _vd.RemoveDesktop(desktop, home);
            _ignoredMaximized.Add(hwnd);
            return;
        }

        var m = new Managed(hwnd, desktop, home, name);
        _managed[hwnd] = m;
        _byDesktop[desktop] = m;

        Visit(current);
        _vd.SwitchTo(desktop);
        Visit(desktop);
        _win.ForceForeground(hwnd);
        Log.Info($"最大化：「{name}」→ 新桌面 {desktop}");
    }

    /// <summary>取消最大化 / 最小化：窗口回到主桌面，删除临时桌面。</summary>
    private void Restore(Managed m, bool focus)
    {
        Forget(m);
        var home = ResolveHome(m);

        try
        {
            _vd.MoveWindowToDesktop(m.Hwnd, home);
        }
        catch (Exception ex)
        {
            Log.Error($"移回窗口「{m.Name}」失败", ex);
        }

        // 只有正在看这个桌面时才跟着切换，后台还原不打断用户
        bool viewing = _vd.GetCurrentDesktopId() == m.DesktopId;
        if (viewing) _vd.SwitchTo(home);
        _vd.RemoveDesktop(m.DesktopId, home);
        if (viewing)
        {
            Visit(home);
            if (focus) _win.ForceForeground(m.Hwnd);
        }
        Log.Info($"{(focus ? "还原" : "最小化")}：「{m.Name}」→ 回到主桌面 {home}，已删除桌面 {m.DesktopId}");
    }

    /// <summary>关闭/隐藏：若正在看该桌面则回到上一个访问的桌面，然后删除临时桌面。</summary>
    private void HandleClosed(IntPtr hwnd)
    {
        if (!_managed.TryGetValue(hwnd, out var m)) return;
        Forget(m);
        var home = ResolveHome(m);

        if (_vd.GetCurrentDesktopId() == m.DesktopId)
        {
            var target = PreviousDesktop() ?? home;
            _vd.SwitchTo(target);
            Visit(target);
            Log.Info($"关闭/隐藏：「{m.Name}」→ 回到上一个桌面 {target}");
        }
        _vd.RemoveDesktop(m.DesktopId, home);
        Log.Info($"关闭/隐藏：「{m.Name}」，已删除桌面 {m.DesktopId}");
    }

    /// <summary>把所有托管窗口移回主桌面并删除自动创建的桌面。</summary>
    public void RestoreAll()
    {
        foreach (var m in _managed.Values.ToList())
        {
            try
            {
                Forget(m);
                var home = ResolveHome(m);
                if (_win.IsWindow(m.Hwnd)) _vd.MoveWindowToDesktop(m.Hwnd, home);
                if (_vd.GetCurrentDesktopId() == m.DesktopId) _vd.SwitchTo(home);
                _vd.RemoveDesktop(m.DesktopId, home);
            }
            catch (Exception ex)
            {
                Log.Error($"恢复「{m.Name}」失败", ex);
            }
        }
        _managed.Clear();
        _byDesktop.Clear();
        _history.Clear();
        _pending.Clear();
        _syncPending = false;
    }

    private void Forget(Managed m)
    {
        _managed.Remove(m.Hwnd);
        _byDesktop.Remove(m.DesktopId);
        _history.Remove(m.DesktopId);
        if (_managed.Count == 0) _syncPending = false;
    }

    private void Visit(Guid id)
    {
        if (id == Guid.Empty) return;
        int last = _history.Count - 1;
        if (last >= 0 && _history[last] == id) return;
        _history.Remove(id);
        if (_history.Count >= MaxHistory) _history.RemoveAt(0);
        _history.Add(id);
    }

    /// <summary>最近访问过且仍存在的桌面；被用户手动删除的会顺便清掉。</summary>
    private Guid? PreviousDesktop()
    {
        for (int i = _history.Count - 1; i >= 0; i--)
        {
            var id = _history[i];
            if (_vd.DesktopExists(id)) return id;
            _history.RemoveAt(i);
        }
        return null;
    }

    /// <summary>主桌面被用户删掉时，退而取第一个非托管桌面。</summary>
    private Guid ResolveHome(Managed m)
    {
        if (_vd.DesktopExists(m.HomeId)) return m.HomeId;
        Guid? fallback = null;
        foreach (var id in _vd.GetDesktopIds())
        {
            if (id == m.DesktopId) continue;
            if (!_byDesktop.ContainsKey(id)) return id;
            fallback ??= id;
        }
        return fallback ?? m.HomeId;
    }
}
