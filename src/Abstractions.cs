namespace MaxDesktop;

/// <summary>虚拟桌面操作抽象，便于单元测试替换。</summary>
internal interface IVirtualDesktops
{
    Guid GetCurrentDesktopId();
    /// <summary>窗口所在桌面 Id；固定到所有桌面等情况返回 null。</summary>
    Guid? GetWindowDesktopId(IntPtr hwnd);
    IReadOnlyList<Guid> GetDesktopIds();
    Guid CreateDesktop(string name);
    bool DesktopExists(Guid id);
    void MoveWindowToDesktop(IntPtr hwnd, Guid desktopId);
    void SwitchTo(Guid desktopId);
    /// <summary>删除桌面，桌面上剩余窗口由系统移到 fallback。</summary>
    void RemoveDesktop(Guid desktopId, Guid fallbackId);
}

/// <summary>窗口查询/操作抽象，便于单元测试替换。</summary>
internal interface IWindowSystem
{
    bool IsWindow(IntPtr hwnd);
    bool IsZoomed(IntPtr hwnd);
    bool IsIconic(IntPtr hwnd);
    bool IsVisible(IntPtr hwnd);
    bool IsAppWindow(IntPtr hwnd);
    string GetProcessName(IntPtr hwnd);
    string BuildDesktopName(IntPtr hwnd, string format);
    void ForceForeground(IntPtr hwnd);
}
