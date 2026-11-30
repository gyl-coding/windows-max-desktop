using System.Diagnostics;
using MaxDesktop.Interop;

namespace MaxDesktop;

/// <summary>
/// 系统事件钩子 + 按需定时器：回调只入队，COM 操作放定时器里执行避免重入。
/// 没有待处理事件时定时器停止，空闲零唤醒。
/// </summary>
internal sealed class WinEventMonitor : IDisposable
{
    private static readonly Stopwatch Clock = Stopwatch.StartNew();

    private readonly DesktopController _controller;
    private readonly Native.WinEventDelegate _callback; // 保持引用，防止被 GC
    private readonly List<IntPtr> _hooks = new(3);
    private readonly System.Windows.Forms.Timer _timer;

    public WinEventMonitor(DesktopController controller)
    {
        _controller = controller;
        _callback = OnWinEvent;
        _timer = new System.Windows.Forms.Timer { Interval = 40 };
        _timer.Tick += (_, _) =>
        {
            _controller.ProcessPending(Clock.ElapsedMilliseconds);
            if (!_controller.HasPending) _timer.Stop();
        };
    }

    public void Start()
    {
        int ignored = 0;
        Native.EnumWindows((h, _) =>
        {
            if (Native.IsZoomed(h)) { _controller.IgnoreExisting(h); ignored++; }
            return true;
        }, IntPtr.Zero);

        const uint flags = Native.WINEVENT_OUTOFCONTEXT | Native.WINEVENT_SKIPOWNPROCESS;
        Hook(Native.EVENT_SYSTEM_FOREGROUND, Native.EVENT_SYSTEM_FOREGROUND, flags);
        Hook(Native.EVENT_OBJECT_DESTROY, Native.EVENT_OBJECT_HIDE, flags);
        Hook(Native.EVENT_OBJECT_LOCATIONCHANGE, Native.EVENT_OBJECT_LOCATIONCHANGE, flags);
        Log.Info($"开始监听，已忽略 {ignored} 个启动前已最大化的窗口");
    }

    private void Hook(uint min, uint max, uint flags)
    {
        var h = Native.SetWinEventHook(min, max, IntPtr.Zero, _callback, 0, 0, flags);
        if (h == IntPtr.Zero) Log.Warn($"注册事件钩子 0x{min:X} 失败");
        else _hooks.Add(h);
    }

    private void OnWinEvent(IntPtr hook, uint eventType, IntPtr hwnd, int idObject, int idChild, uint thread, uint time)
    {
        if (hwnd == IntPtr.Zero || idObject != Native.OBJID_WINDOW || idChild != Native.CHILDID_SELF) return;
        if (_controller.OnWinEvent(eventType, hwnd, Clock.ElapsedMilliseconds) && !_timer.Enabled) _timer.Start();
    }

    public void Dispose()
    {
        _timer.Stop();
        _timer.Dispose();
        foreach (var h in _hooks) Native.UnhookWinEvent(h);
        _hooks.Clear();
    }
}
