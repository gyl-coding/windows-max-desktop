using MaxDesktop.Interop;

namespace MaxDesktop;

/// <summary>让正在运行的实例优雅退出（手动运行新版本覆盖安装时用）：隐藏顶层窗口按标题查找，收到消息后在 UI 线程退出。不占线程。</summary>
internal sealed class ExitSignal : NativeWindow, IDisposable
{
    private const string Caption = "MaxDesktop.ExitSignal";
    private const int WmExit = 0x8000 + 1; // WM_APP + 1

    private readonly Action _onExit;

    public ExitSignal(Action onExit)
    {
        _onExit = onExit;
        CreateHandle(new CreateParams
        {
            Caption = Caption,
            Style = unchecked((int)0x80000000), // WS_POPUP
            ExStyle = 0x80,                     // WS_EX_TOOLWINDOW
        });
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == WmExit) { _onExit(); return; }
        base.WndProc(ref m);
    }

    public void Dispose() => DestroyHandle();

    /// <summary>通知正在运行的实例退出；找不到（旧版本或未运行）或发送失败返回 false。</summary>
    public static bool Send()
    {
        var h = Native.FindWindow(null, Caption);
        return h != IntPtr.Zero && Native.PostMessage(h, WmExit, IntPtr.Zero, IntPtr.Zero);
    }
}
