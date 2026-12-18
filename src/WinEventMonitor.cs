using System.Diagnostics;
using MaxDesktop.Interop;

namespace MaxDesktop;

/// <summary>
/// 系统事件钩子 + 按需到点定时器：回调只入队，COM 操作放定时器里执行避免重入。
/// 只在下一个事件到期时触发一次；没有待处理事件时定时器停止，空闲零唤醒。
/// </summary>
internal sealed class WinEventMonitor : IDisposable
{
    private static readonly Stopwatch Clock = Stopwatch.StartNew();
    private static long Now => Clock.ElapsedMilliseconds;

    private readonly DesktopController _controller;
    private readonly Native.WinEventDelegate _callback; // 保持引用，防止被 GC
    private readonly List<IntPtr> _hooks = new(3);
    private readonly System.Windows.Forms.Timer _timer;

    public WinEventMonitor(DesktopController controller)
    {
        _controller = controller;
        _callback = OnWinEvent;
        _timer = new System.Windows.Forms.Timer();
        _timer.Tick += OnTick;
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
        if (_controller.OnWinEvent(eventType, hwnd, Now) && !_timer.Enabled) Schedule();
    }

    private void OnTick(object sender, EventArgs e)
    {
        _timer.Stop();
        if (_controller.IsProcessing) return; // COM 调用泵消息导致的重入，外层处理完会重新安排
        _controller.ProcessPending(Now);
        Schedule();
    }

    /// <summary>只在下一个事件到期时触发一次，不做固定间隔轮询；没有待处理事件时定时器保持停止。</summary>
    private void Schedule()
    {
        var due = _controller.NextDue;
        if (due == null) return;
        _timer.Interval = (int)Math.Max(1, Math.Min(int.MaxValue, due.Value - Now));
        _timer.Start();
    }

    public void Dispose()
    {
        _timer.Stop();
        _timer.Dispose();
        foreach (var h in _hooks) Native.UnhookWinEvent(h);
        _hooks.Clear();
    }
}
