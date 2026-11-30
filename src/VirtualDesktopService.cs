using System.Runtime.InteropServices;
using MaxDesktop.Interop;

namespace MaxDesktop;

/// <summary>
/// 虚拟桌面操作封装。所有调用需在 STA(UI) 线程执行。
/// explorer 重启后 COM 对象失效，会自动重新初始化并重试一次。
/// </summary>
internal sealed class VirtualDesktopService : IVirtualDesktops
{
    private IDesktopInternal? _internal;
    private IApplicationViewCollection? _views;
    private IVirtualDesktopManager? _manager;

    public string Variant => _internal?.Variant ?? "未初始化";

    public void Initialize()
    {
        var shellType = Type.GetTypeFromCLSID(Clsid.ImmersiveShell, true)!;
        var shell = (IServiceProvider10)Activator.CreateInstance(shellType)!;

        _internal = CreateInternal(shell);

        var viewsGuid = typeof(IApplicationViewCollection).GUID;
        _views = (IApplicationViewCollection)shell.QueryService(ref viewsGuid, ref viewsGuid);

        var mgrType = Type.GetTypeFromCLSID(Clsid.VirtualDesktopManager, true)!;
        _manager = (IVirtualDesktopManager)Activator.CreateInstance(mgrType)!;

        Log.Info($"虚拟桌面接口初始化成功，接口版本：{_internal.Variant}，系统：{Environment.OSVersion.Version}");
    }

    private static IDesktopInternal CreateInternal(IServiceProvider10 shell)
    {
        var service = Clsid.VirtualDesktopManagerInternal;
        var errors = new List<string>();

        try
        {
            var iid = typeof(IVirtualDesktopManagerInternal24H2).GUID;
            var obj = shell.QueryService(ref service, ref iid);
            return new DesktopInternal24H2((IVirtualDesktopManagerInternal24H2)obj);
        }
        catch (Exception ex) { errors.Add("24H2: " + ex.Message); }

        try
        {
            var iid = typeof(IVirtualDesktopManagerInternal23H2).GUID;
            var obj = shell.QueryService(ref service, ref iid);
            return new DesktopInternal23H2((IVirtualDesktopManagerInternal23H2)obj);
        }
        catch (Exception ex) { errors.Add("23H2: " + ex.Message); }

        throw new NotSupportedException(
            $"当前系统 ({Environment.OSVersion.Version}) 的虚拟桌面内部接口不受支持：{string.Join("; ", errors)}");
    }

    private T Call<T>(Func<T> action)
    {
        if (_internal == null) Initialize();
        try
        {
            return action();
        }
        catch (COMException ex) when (IsDisconnected(ex))
        {
            Log.Warn("虚拟桌面 COM 连接已断开（explorer 可能重启），重新初始化");
            Initialize();
            return action();
        }
    }

    private void Call(Action action) => Call(() => { action(); return 0; });

    private static bool IsDisconnected(COMException ex) =>
        (uint)ex.HResult is 0x80010108 /*RPC_E_DISCONNECTED*/ or 0x800706BA /*RPC_S_SERVER_UNAVAILABLE*/
            or 0x800706BF /*RPC_S_CALL_FAILED_DNE*/;

    public Guid GetCurrentDesktopId() => Call(() => _internal!.GetCurrentDesktop().GetId());

    public Guid? GetWindowDesktopId(IntPtr hwnd)
    {
        return Call(() =>
        {
            if (_manager!.GetWindowDesktopId(hwnd, out var id) != 0 || id == Guid.Empty) return (Guid?)null;
            return id;
        });
    }

    public Guid CreateDesktop(string name)
    {
        return Call(() =>
        {
            var desktop = _internal!.CreateDesktop();
            if (!string.IsNullOrWhiteSpace(name))
            {
                try
                {
                    Native.WindowsCreateString(name, (uint)name.Length, out var h);
                    try { _internal.SetDesktopName(desktop, h); }
                    finally { Native.WindowsDeleteString(h); }
                }
                catch (Exception ex)
                {
                    Log.Warn($"桌面重命名失败：{ex.Message}");
                }
            }
            return desktop.GetId();
        });
    }

    public bool DesktopExists(Guid id) => Call(() => TryFind(id) != null);

    public IReadOnlyList<Guid> GetDesktopIds()
    {
        return Call(() =>
        {
            var array = _internal!.GetDesktops();
            array.GetCount(out int count);
            var ids = new List<Guid>(count);
            var iid = typeof(IVirtualDesktop).GUID;
            for (int i = 0; i < count; i++)
            {
                array.GetAt(i, ref iid, out var obj);
                ids.Add(((IVirtualDesktop)obj).GetId());
            }
            return (IReadOnlyList<Guid>)ids;
        });
    }

    public void MoveWindowToDesktop(IntPtr hwnd, Guid desktopId)
    {
        Call(() =>
        {
            var desktop = _internal!.FindDesktop(desktopId);
            int hr = _views!.GetViewForHwnd(hwnd, out var view);
            if (hr != 0 || view == IntPtr.Zero) Marshal.ThrowExceptionForHR(hr != 0 ? hr : unchecked((int)0x80004005));
            try { _internal.MoveViewToDesktop(view, desktop); }
            finally { Marshal.Release(view); }
        });
    }

    public void SwitchTo(Guid desktopId) => Call(() => _internal!.SwitchDesktop(_internal.FindDesktop(desktopId)));

    public void RemoveDesktop(Guid desktopId, Guid fallbackId)
    {
        Call(() =>
        {
            var desktop = TryFind(desktopId);
            if (desktop == null) return;
            var fallback = TryFind(fallbackId) ?? GetFirstDesktopExcept(desktopId);
            if (fallback == null) return;
            _internal!.RemoveDesktop(desktop, fallback);
        });
    }

    private IVirtualDesktop? TryFind(Guid id)
    {
        try { return _internal!.FindDesktop(id); }
        catch (COMException ex) when (!IsDisconnected(ex)) { return null; }
        catch (ArgumentException) { return null; }
    }

    private IVirtualDesktop? GetFirstDesktopExcept(Guid exclude)
    {
        var array = _internal!.GetDesktops();
        array.GetCount(out int count);
        var iid = typeof(IVirtualDesktop).GUID;
        for (int i = 0; i < count; i++)
        {
            array.GetAt(i, ref iid, out var obj);
            var d = (IVirtualDesktop)obj;
            if (d.GetId() != exclude) return d;
        }
        return null;
    }
}
