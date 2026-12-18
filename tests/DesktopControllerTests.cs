using System;
using System.Linq;
using MaxDesktop.Interop;
using Xunit;

namespace MaxDesktop.Tests;

/// <summary>驱动 DesktopController 的测试夹具：模拟用户操作 + 推进时间。</summary>
internal sealed class Harness
{
    public readonly FakeDesktops Vd = new();
    public readonly FakeWindows Win = new();
    public readonly AppConfig Config = new() { SettleDelayMs = 100 };
    public readonly DesktopController C;
    public long Now = 10_000;

    public Harness() => C = new DesktopController(Vd, Win, Config);

    public bool Event(uint type, IntPtr hwnd) => C.OnWinEvent(type, hwnd, Now);

    public void Settle()
    {
        Now += Config.SettleDelayMs;
        C.ProcessPending(Now);
    }

    /// <summary>在当前桌面打开一个窗口（不最大化）。</summary>
    public IntPtr Open(string name, string? process = null)
    {
        var h = Win.Create(name, process);
        Vd.WindowDesktop[h] = Vd.Current;
        return h;
    }

    public void Maximize(IntPtr h)
    {
        Win[h].Zoomed = true;
        Win[h].Iconic = false;
        Event(Native.EVENT_OBJECT_LOCATIONCHANGE, h);
        Settle();
    }

    public IntPtr OpenMaximized(string name, string? process = null)
    {
        var h = Open(name, process);
        Maximize(h);
        return h;
    }

    public void Unmaximize(IntPtr h)
    {
        Win[h].Zoomed = false;
        Event(Native.EVENT_OBJECT_LOCATIONCHANGE, h);
        Settle();
    }

    public void Minimize(IntPtr h)
    {
        // 真实系统中最小化后 IsZoomed 返回 false，恢复时才重新变为最大化
        Win[h].Iconic = true;
        Win[h].Zoomed = false;
        Event(Native.EVENT_OBJECT_LOCATIONCHANGE, h);
        Settle();
    }

    /// <summary>从任务栏恢复一个"最大化后最小化"的窗口。</summary>
    public void RestoreFromTaskbar(IntPtr h)
    {
        Vd.Current = Vd.DesktopOf(h);
        Win[h].Iconic = false;
        Win[h].Zoomed = true;
        Event(Native.EVENT_OBJECT_LOCATIONCHANGE, h);
        Settle();
    }

    public void Close(IntPtr h)
    {
        Win[h].Alive = false;
        Event(Native.EVENT_OBJECT_DESTROY, h);
        Settle();
    }

    /// <summary>用户手动切到某窗口所在桌面（任务栏 / Ctrl+Win+方向键），系统会激活该窗口。</summary>
    public void UserSwitchTo(IntPtr h)
    {
        Vd.Current = Vd.DesktopOf(h);
        Event(Native.EVENT_SYSTEM_FOREGROUND, h);
        Settle();
    }

    /// <summary>用户切到一个桌面，前台变成该桌面上的非托管窗口。</summary>
    public void UserSwitchToDesktop(Guid desktop, IntPtr foreground)
    {
        Vd.Current = desktop;
        Event(Native.EVENT_SYSTEM_FOREGROUND, foreground);
        Settle();
    }

    public string NameOf(Guid id) => Vd.Names[id];
    public string CurrentName => Vd.Names[Vd.Current];
}

public class DesktopControllerTests
{
    // ---------- 基础：最大化 ----------

    [Fact]
    public void Maximize_CreatesNamedDesktop_MovesWindow_AndSwitches()
    {
        var t = new Harness();
        var a = t.OpenMaximized("A");

        Assert.Equal(2, t.Vd.Desktops.Count);
        Assert.Equal("A", t.NameOf(t.Vd.DesktopOf(a)));
        Assert.Equal("A", t.CurrentName);
        Assert.Equal(a, t.Win.Foreground);
        Assert.Equal(1, t.C.ManagedCount);
    }

    [Fact]
    public void Maximize_ThreeApps_CreatesThreeDesktops()
    {
        var t = new Harness();
        t.OpenMaximized("A");
        t.OpenMaximized("B");
        t.OpenMaximized("C");

        Assert.Equal(new[] { "Default", "A", "B", "C" }, t.Vd.Desktops.Select(t.NameOf));
        Assert.Equal("C", t.CurrentName);
    }

    // ---------- 需求 1：关闭 → 回到上一个桌面 ----------

    [Fact]
    public void Close_ReturnsToPreviouslyVisitedDesktop()
    {
        var t = new Harness();
        var a = t.OpenMaximized("A");
        var b = t.OpenMaximized("B");
        var c = t.OpenMaximized("C");

        t.UserSwitchTo(b);
        t.UserSwitchTo(c);
        t.Close(c);

        Assert.Equal("B", t.CurrentName);
        Assert.Null(t.Vd.Find("C"));
        Assert.Equal(new[] { "Default", "A", "B" }, t.Vd.Desktops.Select(t.NameOf));
        Assert.Equal(2, t.C.ManagedCount);
        _ = a;
    }

    [Fact]
    public void Close_FollowsActualVisitOrder_NotCreationOrder()
    {
        var t = new Harness();
        var a = t.OpenMaximized("A");
        t.OpenMaximized("B");
        var c = t.OpenMaximized("C");

        // C → A → C，关闭 C 应回到 A 而不是创建顺序上的 B
        t.UserSwitchTo(a);
        t.UserSwitchTo(c);
        t.Close(c);

        Assert.Equal("A", t.CurrentName);
    }

    [Fact]
    public void Close_ReturnsToUnmanagedDesktopIfThatWasPrevious()
    {
        var t = new Harness();
        var notepad = t.Open("Notepad");
        var c = t.OpenMaximized("C");

        t.UserSwitchToDesktop(t.Vd.Default, notepad);
        t.UserSwitchTo(c);
        t.Close(c);

        Assert.Equal("Default", t.CurrentName);
    }

    [Fact]
    public void Close_SkipsPreviousDesktopsThatNoLongerExist()
    {
        var t = new Harness();
        var a = t.OpenMaximized("A");
        var b = t.OpenMaximized("B");
        var c = t.OpenMaximized("C");
        t.UserSwitchTo(a);
        t.UserSwitchTo(b);
        t.UserSwitchTo(c);

        // B 的桌面被用户在任务视图中手动删除（B 窗口被系统挪走）
        t.Vd.RemoveDesktop(t.Vd.DesktopOf(b), t.Vd.Default);
        t.Close(c);

        Assert.Equal("A", t.CurrentName);
    }

    [Fact]
    public void Close_ChainOfCloses_WalksBackThroughHistory()
    {
        var t = new Harness();
        var a = t.OpenMaximized("A");
        var b = t.OpenMaximized("B");
        var c = t.OpenMaximized("C");

        t.Close(c);
        Assert.Equal("B", t.CurrentName);
        t.Close(b);
        Assert.Equal("A", t.CurrentName);
        t.Close(a);
        Assert.Equal("Default", t.CurrentName);
        Assert.Single(t.Vd.Desktops);
        Assert.Equal(0, t.C.ManagedCount);
    }

    [Fact]
    public void Close_WhenNotViewingThatDesktop_DoesNotSwitch()
    {
        var t = new Harness();
        var a = t.OpenMaximized("A");
        var b = t.OpenMaximized("B");

        t.Close(a); // 用户在 B 上，A 在后台退出
        Assert.Equal("B", t.CurrentName);
        Assert.Null(t.Vd.Find("A"));
        Assert.DoesNotContain(t.Vd.Calls, s => s.StartsWith("Switch:") && s != "Switch:A" && s != "Switch:B");
        _ = b;
    }

    [Fact]
    public void Hide_IsTreatedAsClose()
    {
        var t = new Harness();
        var b = t.OpenMaximized("B");
        var c = t.OpenMaximized("C");

        t.Win[c].Visible = false;
        t.Event(Native.EVENT_OBJECT_HIDE, c);
        t.Settle();

        Assert.Equal("B", t.CurrentName);
        Assert.Null(t.Vd.Find("C"));
        _ = b;
    }

    [Fact]
    public void Close_LeftoverWindowsGoToHomeDesktop()
    {
        var t = new Harness();
        var c = t.OpenMaximized("C");
        var helper = t.Open("Helper"); // 在 C 桌面上打开的普通窗口

        t.Close(c);

        Assert.Equal(t.Vd.Default, t.Vd.DesktopOf(helper));
    }

    // ---------- 需求 2：取消最大化 → 回到主（默认）桌面 ----------

    [Fact]
    public void Unmaximize_ReturnsToDefaultDesktop_NotPreviousDesktop()
    {
        var t = new Harness();
        var a = t.OpenMaximized("A");
        var b = t.OpenMaximized("B");
        var c = t.OpenMaximized("C");
        t.UserSwitchTo(b);
        t.UserSwitchTo(c);

        t.Unmaximize(c);

        Assert.Equal("Default", t.CurrentName);
        Assert.Equal(t.Vd.Default, t.Vd.DesktopOf(c));
        Assert.Null(t.Vd.Find("C"));
        Assert.NotNull(t.Vd.Find("A"));
        Assert.NotNull(t.Vd.Find("B"));
        Assert.Equal(c, t.Win.Foreground);
        _ = a;
    }

    [Fact]
    public void Unmaximize_WindowOpenedFromManagedDesktop_StillReturnsToDefault()
    {
        var t = new Harness();
        t.OpenMaximized("A");
        // 在 A 的桌面上启动 B 并最大化，B 的来源是 A 的临时桌面
        var b = t.OpenMaximized("B");

        t.Unmaximize(b);

        Assert.Equal("Default", t.CurrentName);
        Assert.Equal(t.Vd.Default, t.Vd.DesktopOf(b));
    }

    [Fact]
    public void Unmaximize_SurvivesParentManagedDesktopBeingRemoved()
    {
        var t = new Harness();
        var a = t.OpenMaximized("A");
        var b = t.OpenMaximized("B"); // 来源 = A 桌面
        t.Close(a);                    // A 桌面已删除

        t.UserSwitchTo(b);
        t.Unmaximize(b);

        Assert.Equal("Default", t.CurrentName);
        Assert.Equal(t.Vd.Default, t.Vd.DesktopOf(b));
    }

    [Fact]
    public void Unmaximize_ReturnsToUserDesktopTheWindowCameFrom()
    {
        var t = new Harness();
        var work = t.Vd.Add("Work");
        var anchor = t.Open("Anchor");
        t.UserSwitchToDesktop(work, anchor);

        var c = t.OpenMaximized("C");
        t.Unmaximize(c);

        Assert.Equal("Work", t.CurrentName);
        Assert.Equal(work, t.Vd.DesktopOf(c));
    }

    [Fact]
    public void Unmaximize_HomeDeleted_FallsBackToFirstUnmanagedDesktop()
    {
        var t = new Harness();
        var work = t.Vd.Add("Work");
        t.Vd.Current = work;
        var c = t.OpenMaximized("C");
        t.Vd.RemoveDesktop(work, t.Vd.Default);

        t.Unmaximize(c);

        Assert.Equal("Default", t.CurrentName);
        Assert.Equal(t.Vd.Default, t.Vd.DesktopOf(c));
    }

    [Fact]
    public void Unmaximize_InBackground_MovesWindowButDoesNotSwitch()
    {
        var t = new Harness();
        var a = t.OpenMaximized("A");
        t.OpenMaximized("B");

        t.Unmaximize(a); // 用户在 B 上，A 自己还原

        Assert.Equal("B", t.CurrentName);
        Assert.Equal(t.Vd.Default, t.Vd.DesktopOf(a));
        Assert.Null(t.Vd.Find("A"));
    }

    // ---------- 最小化 → 回到主桌面 ----------

    [Fact]
    public void Minimize_ReturnsToDefaultDesktop_AndRemovesTempDesktop()
    {
        var t = new Harness();
        t.OpenMaximized("A");
        var b = t.OpenMaximized("B");
        var c = t.OpenMaximized("C");
        t.UserSwitchTo(b);
        t.UserSwitchTo(c);
        t.Win.Foreground = IntPtr.Zero;

        t.Minimize(c);

        Assert.Equal("Default", t.CurrentName);
        Assert.Equal(t.Vd.Default, t.Vd.DesktopOf(c)); // 在默认桌面的任务栏上能看到它
        Assert.Null(t.Vd.Find("C"));
        Assert.NotNull(t.Vd.Find("A"));
        Assert.NotNull(t.Vd.Find("B"));
        Assert.NotEqual(c, t.Win.Foreground);          // 最小化的窗口不抢前台
        Assert.Equal(2, t.C.ManagedCount);
    }

    [Fact]
    public void Minimize_ThenRestoreFromTaskbar_RecreatesDesktop()
    {
        var t = new Harness();
        var c = t.OpenMaximized("C");
        t.Minimize(c);
        Assert.Single(t.Vd.Desktops);

        t.RestoreFromTaskbar(c);

        Assert.Equal("C", t.CurrentName);
        Assert.Equal(2, t.Vd.Desktops.Count);
        Assert.Equal(c, t.Win.Foreground);
    }

    [Fact]
    public void Minimize_InBackground_DoesNotSwitch()
    {
        var t = new Harness();
        var a = t.OpenMaximized("A");
        t.OpenMaximized("B");

        t.Minimize(a);

        Assert.Equal("B", t.CurrentName);
        Assert.Null(t.Vd.Find("A"));
    }

    [Fact]
    public void Minimize_WhenDisabledInConfig_StaysOnDesktop()
    {
        var t = new Harness();
        t.Config.ReturnHomeOnMinimize = false;
        var c = t.OpenMaximized("C");

        t.Minimize(c);

        Assert.NotNull(t.Vd.Find("C"));
        Assert.Equal("C", t.CurrentName);
        Assert.Equal(1, t.C.ManagedCount);
    }

    [Fact]
    public void Remaximize_AfterUnmaximize_CreatesNewDesktopAgain()
    {
        var t = new Harness();
        var c = t.OpenMaximized("C");
        t.Unmaximize(c);
        t.Maximize(c);

        Assert.Equal("C", t.CurrentName);
        Assert.Equal(2, t.Vd.Desktops.Count);
    }

    // ---------- 过滤与配置 ----------

    [Fact]
    public void PreexistingMaximizedWindows_AreIgnoredUntilRestored()
    {
        var t = new Harness();
        var old = t.Open("Old");
        t.Win[old].Zoomed = true;
        t.C.IgnoreExisting(old);

        t.Event(Native.EVENT_OBJECT_LOCATIONCHANGE, old);
        t.Settle();
        Assert.Single(t.Vd.Desktops);

        t.Unmaximize(old);
        t.Maximize(old);
        Assert.Equal(2, t.Vd.Desktops.Count);
    }

    [Fact]
    public void ExcludedProcess_IsIgnored()
    {
        var t = new Harness();
        t.OpenMaximized("Task Manager", "Taskmgr");
        Assert.Single(t.Vd.Desktops);
    }

    [Fact]
    public void Whitelist_OnlyIncludedProcessesHandled()
    {
        var t = new Harness();
        t.Config.Mode = FilterMode.Whitelist;
        t.Config.IncludedProcesses = ["chrome.exe"];

        t.OpenMaximized("Notepad", "notepad");
        Assert.Single(t.Vd.Desktops);
        t.OpenMaximized("Chrome", "chrome");
        Assert.Equal(2, t.Vd.Desktops.Count);
    }

    [Fact]
    public void NonAppWindow_IsIgnored()
    {
        var t = new Harness();
        var h = t.Open("Tool");
        t.Win[h].AppWindow = false;
        t.Maximize(h);
        Assert.Single(t.Vd.Desktops);
    }

    [Fact]
    public void Disabled_NewMaximizeIgnored_ButManagedWindowsStillRestore()
    {
        var t = new Harness();
        var a = t.OpenMaximized("A");
        t.Config.Enabled = false;

        t.OpenMaximized("B");
        Assert.Null(t.Vd.Find("B"));

        t.Unmaximize(a);
        Assert.Single(t.Vd.Desktops);
    }

    [Fact]
    public void ShowEvent_OpenedMaximized_HandledByDefault()
    {
        var t = new Harness();
        var h = t.Open("A");
        t.Win[h].Zoomed = true;
        Assert.True(t.Event(Native.EVENT_OBJECT_SHOW, h));
        t.Settle();
        Assert.Equal(2, t.Vd.Desktops.Count);
    }

    [Fact]
    public void ShowEvent_OpenedMaximized_IgnoredWhenConfigured()
    {
        var t = new Harness();
        t.Config.HandleWindowsOpenedMaximized = false;
        var h = t.Open("A");
        t.Win[h].Zoomed = true;
        Assert.False(t.Event(Native.EVENT_OBJECT_SHOW, h));
        t.Event(Native.EVENT_OBJECT_LOCATIONCHANGE, h);
        t.Settle();
        Assert.Single(t.Vd.Desktops);
    }

    [Fact]
    public void MoveFailure_RollsBackCreatedDesktop()
    {
        var t = new Harness();
        t.Vd.FailMove = true;
        t.OpenMaximized("A");

        Assert.Single(t.Vd.Desktops);
        Assert.Equal("Default", t.CurrentName);
        Assert.Equal(0, t.C.ManagedCount);
    }

    // ---------- 时序 / 性能 ----------

    [Fact]
    public void Events_AreNotProcessedBeforeSettleDelay()
    {
        var t = new Harness();
        var h = t.Open("A");
        t.Win[h].Zoomed = true;
        t.Event(Native.EVENT_OBJECT_LOCATIONCHANGE, h);

        t.C.ProcessPending(t.Now + t.Config.SettleDelayMs - 1);
        Assert.Single(t.Vd.Desktops);
        Assert.True(t.C.HasPending);

        t.C.ProcessPending(t.Now + t.Config.SettleDelayMs);
        Assert.Equal(2, t.Vd.Desktops.Count);
        Assert.False(t.C.HasPending);
    }

    [Fact]
    public void BurstOfEvents_IsCoalescedIntoOneAction()
    {
        var t = new Harness();
        var h = t.Open("A");
        t.Win[h].Zoomed = true;
        for (int i = 0; i < 50; i++) { t.Event(Native.EVENT_OBJECT_LOCATIONCHANGE, h); t.Now += 5; }
        t.Settle();

        Assert.Single(t.Vd.Calls, s => s.StartsWith("Create:"));
    }

    [Fact]
    public void CloseWinsOverPendingCheck()
    {
        var t = new Harness();
        var c = t.OpenMaximized("C");
        t.Win[c].Zoomed = false;
        t.Event(Native.EVENT_OBJECT_LOCATIONCHANGE, c);
        t.Win[c].Alive = false;
        t.Event(Native.EVENT_OBJECT_DESTROY, c);
        t.Event(Native.EVENT_OBJECT_LOCATIONCHANGE, c);
        t.Settle();

        Assert.Single(t.Vd.Desktops);
        Assert.Single(t.Vd.Calls, s => s == "Remove:C");
    }

    [Fact]
    public void Foreground_WithNoManagedDesktops_IsFree()
    {
        var t = new Harness();
        var h = t.Open("A");
        Assert.False(t.Event(Native.EVENT_SYSTEM_FOREGROUND, h));
        Assert.False(t.C.HasPending);
        Assert.Empty(t.Vd.Calls);
    }

    [Fact]
    public void Foreground_OnManagedWindow_TracksWithoutComCall()
    {
        var t = new Harness();
        var a = t.OpenMaximized("A");
        var b = t.OpenMaximized("B");
        t.Vd.Calls.Clear();

        t.UserSwitchTo(a);

        Assert.DoesNotContain("GetCurrent", t.Vd.Calls);
        Assert.Equal(t.Vd.DesktopOf(a), t.C.History.Last());
        _ = b;
    }

    [Fact]
    public void LocationChange_ForUntrackedNormalWindow_IsCheapAndIgnored()
    {
        var t = new Harness();
        var h = t.Open("A");
        int before = t.Win.ZoomQueries;
        Assert.False(t.Event(Native.EVENT_OBJECT_LOCATIONCHANGE, h));
        Assert.Equal(before + 1, t.Win.ZoomQueries);
        Assert.False(t.C.HasPending);
    }

    [Fact]
    public void LocationChange_WhenDisabled_SkipsZoomQuery()
    {
        var t = new Harness();
        t.Config.Enabled = false;
        var h = t.Open("A");
        Assert.False(t.Event(Native.EVENT_OBJECT_LOCATIONCHANGE, h));
        Assert.Equal(0, t.Win.ZoomQueries);
    }

    [Fact]
    public void History_IsBounded()
    {
        var t = new Harness();
        var anchor = t.Open("Anchor");
        t.OpenMaximized("A");
        for (int i = 0; i < 100; i++) t.UserSwitchToDesktop(t.Vd.Add("D" + i), anchor);
        Assert.True(t.C.History.Count <= 32);
    }

    [Fact]
    public void RestoreAll_MovesEverythingBackAndRemovesDesktops()
    {
        var t = new Harness();
        var a = t.OpenMaximized("A");
        var b = t.OpenMaximized("B");
        var c = t.OpenMaximized("C");

        t.C.RestoreAll();

        Assert.Single(t.Vd.Desktops);
        Assert.Equal("Default", t.CurrentName);
        Assert.All(new[] { a, b, c }, h => Assert.Equal(t.Vd.Default, t.Vd.DesktopOf(h)));
        Assert.Equal(0, t.C.ManagedCount);
        Assert.False(t.C.HasPending);
    }

    [Fact]
    public void Reentrancy_DuringProcessing_IsIgnored()
    {
        var t = new Harness();
        var h = t.Open("A");
        t.Win[h].Zoomed = true;
        t.Event(Native.EVENT_OBJECT_LOCATIONCHANGE, h);
        // 模拟 COM 调用期间泵消息导致的重入：Create 时再次调用 ProcessPending
        var reentrant = new ReentrantDesktops(t);
        var c = new DesktopController(reentrant, t.Win, t.Config);
        reentrant.Controller = c;
        c.OnWinEvent(Native.EVENT_OBJECT_LOCATIONCHANGE, h, t.Now);
        c.ProcessPending(t.Now + 1000);

        Assert.Equal(1, reentrant.Creates);
    }

    // ---------- 隐藏后立即显示 / 新窗口接管 / 精确到点 ----------

    [Fact]
    public void HideThenShowWithinSettle_KeepsDesktopAndManagement()
    {
        var t = new Harness();
        var c = t.OpenMaximized("C");

        t.Win[c].Visible = false;
        t.Event(Native.EVENT_OBJECT_HIDE, c);
        t.Win[c].Visible = true;
        t.Event(Native.EVENT_OBJECT_SHOW, c);
        t.Settle();

        Assert.NotNull(t.Vd.Find("C"));
        Assert.Equal(1, t.C.ManagedCount);
        Assert.Equal("C", t.CurrentName);
    }

    [Fact]
    public void AppReplacesWindow_NewWindowAdoptsDesktop_WithoutSwitch()
    {
        var t = new Harness();
        var w1 = t.OpenMaximized("Codex");
        var desk = t.Vd.DesktopOf(w1);
        int switches = t.Vd.Calls.Count(s => s.StartsWith("Switch:"));
        int creates = t.Vd.Calls.Count(s => s.StartsWith("Create:"));

        t.Win[w1].Visible = false;
        t.Event(Native.EVENT_OBJECT_HIDE, w1);
        var w2 = t.Open("Codex");
        t.Win[w2].Zoomed = true;
        t.Event(Native.EVENT_OBJECT_SHOW, w2);
        t.Settle();

        Assert.Equal(desk, t.Vd.DesktopOf(w2));
        Assert.True(t.Vd.DesktopExists(desk));
        Assert.Equal("Codex", t.CurrentName);
        Assert.Equal(2, t.Vd.Desktops.Count);
        Assert.Equal(switches, t.Vd.Calls.Count(s => s.StartsWith("Switch:")));
        Assert.Equal(creates, t.Vd.Calls.Count(s => s.StartsWith("Create:")));
        Assert.Equal(1, t.C.ManagedCount);

        t.Unmaximize(w2);
        Assert.Equal("Default", t.CurrentName);
        Assert.Null(t.Vd.Find("Codex"));
        Assert.Single(t.Vd.Desktops);
    }

    [Fact]
    public void AppReplacesWindow_ShowBeforeHide_AlsoAdopts()
    {
        var t = new Harness();
        var w1 = t.OpenMaximized("Codex");
        var desk = t.Vd.DesktopOf(w1);
        int switches = t.Vd.Calls.Count(s => s.StartsWith("Switch:"));
        int creates = t.Vd.Calls.Count(s => s.StartsWith("Create:"));

        var w2 = t.Open("Codex");
        t.Win[w2].Zoomed = true;
        t.Event(Native.EVENT_OBJECT_SHOW, w2);
        t.Win[w1].Visible = false;
        t.Event(Native.EVENT_OBJECT_HIDE, w1);
        t.Settle();

        Assert.Equal(desk, t.Vd.DesktopOf(w2));
        Assert.True(t.Vd.DesktopExists(desk));
        Assert.Equal("Codex", t.CurrentName);
        Assert.Equal(2, t.Vd.Desktops.Count);
        Assert.Equal(switches, t.Vd.Calls.Count(s => s.StartsWith("Switch:")));
        Assert.Equal(creates, t.Vd.Calls.Count(s => s.StartsWith("Create:")));
        Assert.Equal(1, t.C.ManagedCount);
    }

    [Fact]
    public void DifferentAppOnOrphanedDesktop_GetsOwnDesktop()
    {
        var t = new Harness();
        var w1 = t.OpenMaximized("Codex");
        t.Win[w1].Visible = false;
        t.Event(Native.EVENT_OBJECT_HIDE, w1);

        var w2 = t.Open("Notepad");
        t.Win[w2].Zoomed = true;
        t.Event(Native.EVENT_OBJECT_SHOW, w2);
        t.Settle();

        Assert.NotNull(t.Vd.Find("Notepad"));
        Assert.Null(t.Vd.Find("Codex"));
        Assert.Equal("Notepad", t.CurrentName);
    }

    [Fact]
    public void SameAppSecondWindow_OwnerStillVisible_GetsOwnDesktop()
    {
        var t = new Harness();
        t.OpenMaximized("Codex");

        var w2 = t.Open("Codex");
        t.Win[w2].Zoomed = true;
        t.Event(Native.EVENT_OBJECT_LOCATIONCHANGE, w2);
        t.Settle();

        Assert.Equal(3, t.Vd.Desktops.Count);
        Assert.Equal(2, t.C.ManagedCount);
    }

    [Fact]
    public void HideArrivingWhileProcessingOtherWindow_IsNotLost()
    {
        var t = new Harness();
        var b = t.OpenMaximized("B");
        var a = t.Open("A");
        t.Win[a].Zoomed = true;
        t.Event(Native.EVENT_OBJECT_LOCATIONCHANGE, a);
        t.Event(Native.EVENT_OBJECT_LOCATIONCHANGE, b);

        t.Vd.OnCreate = () =>
        {
            t.Win[b].Visible = false;
            t.C.OnWinEvent(Native.EVENT_OBJECT_HIDE, b, t.Now);
        };

        t.Now += t.Config.SettleDelayMs;
        t.C.ProcessPending(t.Now);
        t.Vd.OnCreate = null;

        Assert.True(t.C.HasPending);
        t.Settle();
        Assert.Null(t.Vd.Find("B"));
    }

    [Fact]
    public void NextDue_TracksEarliestPendingEvent()
    {
        var t = new Harness();
        int delay = t.Config.SettleDelayMs;
        Assert.Null(t.C.NextDue);

        var x = t.Open("X");
        var y = t.Open("Y");
        t.Win[x].Zoomed = true;
        t.Win[y].Zoomed = true;

        long t0 = t.Now;
        t.C.OnWinEvent(Native.EVENT_OBJECT_LOCATIONCHANGE, x, t0);
        Assert.Equal(t0 + delay, t.C.NextDue);

        t.C.OnWinEvent(Native.EVENT_OBJECT_LOCATIONCHANGE, y, t0 + 30);
        Assert.Equal(t0 + delay, t.C.NextDue);

        t.C.OnWinEvent(Native.EVENT_OBJECT_LOCATIONCHANGE, x, t0 + 50);
        Assert.Equal(t0 + 30 + delay, t.C.NextDue);

        t.Now = t0 + 50 + delay;
        t.C.ProcessPending(t.Now);
        Assert.Null(t.C.NextDue);

        // 有托管窗口时，FOREGROUND 事件也纳入 NextDue
        t.C.OnWinEvent(Native.EVENT_SYSTEM_FOREGROUND, x, t.Now);
        Assert.Equal(t.Now + delay, t.C.NextDue);
    }

    private sealed class ReentrantDesktops(Harness t) : IVirtualDesktops
    {
        public DesktopController? Controller;
        public int Creates;
        public Guid GetCurrentDesktopId() => t.Vd.GetCurrentDesktopId();
        public Guid? GetWindowDesktopId(IntPtr hwnd) => t.Vd.GetWindowDesktopId(hwnd);
        public System.Collections.Generic.IReadOnlyList<Guid> GetDesktopIds() => t.Vd.GetDesktopIds();
        public Guid CreateDesktop(string name)
        {
            Creates++;
            Controller!.ProcessPending(long.MaxValue / 2);
            return t.Vd.CreateDesktop(name);
        }
        public bool DesktopExists(Guid id) => t.Vd.DesktopExists(id);
        public void MoveWindowToDesktop(IntPtr hwnd, Guid desktopId) => t.Vd.MoveWindowToDesktop(hwnd, desktopId);
        public void SwitchTo(Guid desktopId) => t.Vd.SwitchTo(desktopId);
        public void RemoveDesktop(Guid desktopId, Guid fallbackId) => t.Vd.RemoveDesktop(desktopId, fallbackId);
    }
}
