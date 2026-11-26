using System.Runtime.InteropServices;

// Windows 虚拟桌面的内部 COM 接口（未公开）。
// 接口 GUID 与方法顺序（vtable）会随系统大版本变化，参考：
//   https://github.com/MScholtes/VirtualDesktop
//   https://github.com/Ciantic/VirtualDesktopAccessor
// 视图(IApplicationView)只做透传，统一用 IntPtr 表示，避免定义其庞大的接口。
// HSTRING 参数也用 IntPtr（.NET 5+ 不再内置 WinRT 字符串封送）。

namespace MaxDesktop.Interop;

internal static class Clsid
{
    public static readonly Guid ImmersiveShell = new("C2F03A33-21F5-47FA-B4BB-156362A2F239");
    public static readonly Guid VirtualDesktopManagerInternal = new("C5E0CDCA-7B6E-41B2-9FC4-D93975CC467B");
    public static readonly Guid VirtualDesktopManager = new("AA509086-5CA9-4C25-8F95-589D3C07B48A");
}

[ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("6D5140C1-7436-11CE-8034-00AA006009FA")]
internal interface IServiceProvider10
{
    [return: MarshalAs(UnmanagedType.IUnknown)]
    object QueryService(ref Guid service, ref Guid riid);
}

[ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("92CA9DCD-5622-4BBA-A805-5E9F541BD8C9")]
internal interface IObjectArray
{
    void GetCount(out int count);
    void GetAt(int index, ref Guid iid, [MarshalAs(UnmanagedType.Interface)] out object obj);
}

/// <summary>公开接口：查询任意窗口所在桌面。</summary>
[ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("A5CD92FF-29BE-454C-8D04-D82879FB3F1B")]
internal interface IVirtualDesktopManager
{
    [PreserveSig] int IsWindowOnCurrentVirtualDesktop(IntPtr topLevelWindow, out int onCurrentDesktop);
    [PreserveSig] int GetWindowDesktopId(IntPtr topLevelWindow, out Guid desktopId);
    [PreserveSig] int MoveWindowToDesktop(IntPtr topLevelWindow, ref Guid desktopId);
}

/// <summary>Win11 23H2 / 24H2 及之后通用。</summary>
[ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("1841C6D7-4F9D-42C0-AF41-8747538F10E5")]
internal interface IApplicationViewCollection
{
    [PreserveSig] int GetViews(out IntPtr array);
    [PreserveSig] int GetViewsByZOrder(out IntPtr array);
    [PreserveSig] int GetViewsByAppUserModelId([MarshalAs(UnmanagedType.LPWStr)] string id, out IntPtr array);
    [PreserveSig] int GetViewForHwnd(IntPtr hwnd, out IntPtr view);
}

/// <summary>Win11 23H2 / 24H2 及之后通用。</summary>
[ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("3F07F4BE-B107-441A-AF0F-39D82529072C")]
internal interface IVirtualDesktop
{
    bool IsViewVisible(IntPtr view);
    Guid GetId();
    IntPtr GetName();
    IntPtr GetWallpaperPath();
    bool IsRemote();
}

/// <summary>Win11 24H2 (26100) 及之后。</summary>
[ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("53F5CA0B-158F-4124-900C-057158060B27")]
internal interface IVirtualDesktopManagerInternal24H2
{
    int GetCount();
    void MoveViewToDesktop(IntPtr view, IVirtualDesktop desktop);
    bool CanViewMoveDesktops(IntPtr view);
    IVirtualDesktop GetCurrentDesktop();
    void GetDesktops(out IObjectArray desktops);
    [PreserveSig] int GetAdjacentDesktop(IVirtualDesktop from, int direction, out IVirtualDesktop desktop);
    void SwitchDesktop(IVirtualDesktop desktop);
    void SwitchDesktopAndMoveForegroundView(IVirtualDesktop desktop);
    IVirtualDesktop CreateDesktop();
    void MoveDesktop(IVirtualDesktop desktop, int nIndex);
    void RemoveDesktop(IVirtualDesktop desktop, IVirtualDesktop fallback);
    IVirtualDesktop FindDesktop(ref Guid desktopId);
    void GetDesktopSwitchIncludeExcludeViews(IVirtualDesktop desktop, out IObjectArray u1, out IObjectArray u2);
    void SetDesktopName(IVirtualDesktop desktop, IntPtr name);
}

/// <summary>Win11 23H2 (22631.3085+)。</summary>
[ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("A3175F2D-239C-4BD2-8AA0-EEBA8B0B138E")]
internal interface IVirtualDesktopManagerInternal23H2
{
    int GetCount();
    void MoveViewToDesktop(IntPtr view, IVirtualDesktop desktop);
    bool CanViewMoveDesktops(IntPtr view);
    IVirtualDesktop GetCurrentDesktop();
    void GetDesktops(out IObjectArray desktops);
    [PreserveSig] int GetAdjacentDesktop(IVirtualDesktop from, int direction, out IVirtualDesktop desktop);
    void SwitchDesktop(IVirtualDesktop desktop);
    IVirtualDesktop CreateDesktop();
    void MoveDesktop(IVirtualDesktop desktop, int nIndex);
    void RemoveDesktop(IVirtualDesktop desktop, IVirtualDesktop fallback);
    IVirtualDesktop FindDesktop(ref Guid desktopId);
    void GetDesktopSwitchIncludeExcludeViews(IVirtualDesktop desktop, out IObjectArray u1, out IObjectArray u2);
    void SetDesktopName(IVirtualDesktop desktop, IntPtr name);
}

/// <summary>屏蔽不同系统版本 vtable 差异的统一入口。</summary>
internal interface IDesktopInternal
{
    string Variant { get; }
    IVirtualDesktop GetCurrentDesktop();
    IObjectArray GetDesktops();
    IVirtualDesktop CreateDesktop();
    void RemoveDesktop(IVirtualDesktop desktop, IVirtualDesktop fallback);
    void SwitchDesktop(IVirtualDesktop desktop);
    void MoveViewToDesktop(IntPtr view, IVirtualDesktop desktop);
    IVirtualDesktop FindDesktop(Guid id);
    void SetDesktopName(IVirtualDesktop desktop, IntPtr hstring);
}

internal sealed class DesktopInternal24H2(IVirtualDesktopManagerInternal24H2 m) : IDesktopInternal
{
    public string Variant => "24H2+";
    public IVirtualDesktop GetCurrentDesktop() => m.GetCurrentDesktop();
    public IObjectArray GetDesktops() { m.GetDesktops(out var a); return a; }
    public IVirtualDesktop CreateDesktop() => m.CreateDesktop();
    public void RemoveDesktop(IVirtualDesktop d, IVirtualDesktop f) => m.RemoveDesktop(d, f);
    public void SwitchDesktop(IVirtualDesktop d) => m.SwitchDesktop(d);
    public void MoveViewToDesktop(IntPtr v, IVirtualDesktop d) => m.MoveViewToDesktop(v, d);
    public IVirtualDesktop FindDesktop(Guid id) => m.FindDesktop(ref id);
    public void SetDesktopName(IVirtualDesktop d, IntPtr h) => m.SetDesktopName(d, h);
}

internal sealed class DesktopInternal23H2(IVirtualDesktopManagerInternal23H2 m) : IDesktopInternal
{
    public string Variant => "23H2";
    public IVirtualDesktop GetCurrentDesktop() => m.GetCurrentDesktop();
    public IObjectArray GetDesktops() { m.GetDesktops(out var a); return a; }
    public IVirtualDesktop CreateDesktop() => m.CreateDesktop();
    public void RemoveDesktop(IVirtualDesktop d, IVirtualDesktop f) => m.RemoveDesktop(d, f);
    public void SwitchDesktop(IVirtualDesktop d) => m.SwitchDesktop(d);
    public void MoveViewToDesktop(IntPtr v, IVirtualDesktop d) => m.MoveViewToDesktop(v, d);
    public IVirtualDesktop FindDesktop(Guid id) => m.FindDesktop(ref id);
    public void SetDesktopName(IVirtualDesktop d, IntPtr h) => m.SetDesktopName(d, h);
}
