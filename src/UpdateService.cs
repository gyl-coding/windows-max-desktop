using System.Globalization;
using System.Threading.Tasks;
using Microsoft.Win32;

namespace MaxDesktop;

/// <summary>
/// 自动更新调度：按设定周期后台检查，下载校验后在没有临时桌面时自动替换并重启。
/// 所有公开方法需在 UI 线程调用。
/// </summary>
internal sealed class UpdateService : IDisposable
{
    private const string LastCheckValue = "LastUpdateCheck";

    private readonly Func<int> _managedCount;
    private readonly Action<string, string, ToolTipIcon> _notify;
    private readonly Action<string, string> _restart;
    private readonly System.Windows.Forms.Timer _timer;

    private UpdateInterval _interval;
    private bool _checking;
    private string? _pendingFile;
    private Version? _pendingVersion;

    public UpdateService(Func<int> managedCount, Action<string, string, ToolTipIcon> notify, Action<string, string> restart)
    {
        _managedCount = managedCount;
        _notify = notify;
        _restart = restart;
        _timer = new System.Windows.Forms.Timer();
        _timer.Tick += OnTick;

        try
        {
            var stale = Path.Combine(AppConfig.Dir, UpdateApplier.NewFileName);
            if (File.Exists(stale)) File.Delete(stale);
        }
        catch { /* 忽略 */ }
    }

    public void Start(UpdateInterval interval)
    {
        _interval = interval;
        Schedule(startup: true);
    }

    public void Configure(UpdateInterval interval)
    {
        _interval = interval;
        Schedule(startup: false);
    }

    public void CheckNow() => RunCheck(manual: true);

    private void OnTick(object sender, EventArgs e)
    {
        _timer.Stop();
        if (_pendingFile != null) TryInstall(manual: false);
        else RunCheck(manual: false);
    }

    private void Schedule(bool startup, TimeSpan? overrideDelay = null)
    {
        _timer.Stop();
        if (_pendingFile != null)
        {
            _timer.Interval = 60000;
            _timer.Start();
            return;
        }
        var delay = overrideDelay ?? UpdateSchedule.NextDelay(_interval, ReadLastCheck(), DateTime.UtcNow, startup);
        if (delay == null) return;
        _timer.Interval = (int)Math.Min(int.MaxValue, Math.Max(1000, delay.Value.TotalMilliseconds));
        _timer.Start();
    }

    private async void RunCheck(bool manual)
    {
        if (_checking)
        {
            if (manual) _notify("MaxDesktop", "正在检查更新…", ToolTipIcon.Info);
            return;
        }

        _checking = true;
        UpdateResult r;
        try
        {
            r = await Task.Run(() =>
                new Updater(new WebUpdateHttp(), ReleaseSource.Default, Updater.CurrentVersion, AppConfig.Dir).CheckAndDownload());
        }
        catch (Exception ex)
        {
            r = new UpdateResult(UpdateStatus.Failed, error: ex.Message);
        }
        finally
        {
            _checking = false;
        }

        Interop.Native.TrimWorkingSet();

        switch (r.Status)
        {
            case UpdateStatus.UpToDate:
                WriteLastCheck(DateTime.UtcNow);
                Log.Info($"检查更新：已是最新版本 v{Updater.CurrentVersionText}（来源 {r.Source}）");
                if (manual) _notify("MaxDesktop", $"已是最新版本 v{Updater.CurrentVersionText}", ToolTipIcon.Info);
                Schedule(startup: false);
                break;

            case UpdateStatus.Failed:
                Log.Warn($"检查更新失败：{r.Error}");
                if (manual) _notify("检查更新失败", r.Error ?? "未知错误", ToolTipIcon.Warning);
                var period = UpdateSchedule.Period(_interval);
                if (period != null)
                {
                    var retry = period.Value < UpdateSchedule.RetryDelay ? period.Value : UpdateSchedule.RetryDelay;
                    Schedule(startup: false, overrideDelay: retry);
                }
                break;

            case UpdateStatus.Downloaded:
                WriteLastCheck(DateTime.UtcNow);
                _pendingFile = r.File;
                _pendingVersion = r.Version;
                Log.Info($"下载新版本 v{r.Version!.ToString(3)}（来源 {r.Source}）");
                TryInstall(manual);
                break;
        }
    }

    private void TryInstall(bool manual)
    {
        if (_pendingFile == null) return;
        if (!manual && _managedCount() > 0)
        {
            Log.Info("有临时桌面，关闭后再安装更新");
            Schedule(startup: false);
            return;
        }

        var exe = Path.GetFullPath(Application.ExecutablePath);
        try
        {
            var old = UpdateApplier.Swap(exe, _pendingFile);
            Log.Info($"安装更新 v{_pendingVersion?.ToString(3)}，重启");
            _pendingFile = null;
            _restart(exe, old);
        }
        catch (Exception ex)
        {
            Log.Error("更新安装失败", ex);
            _notify("更新安装失败", ex.Message, ToolTipIcon.Error);
            try { if (_pendingFile != null && File.Exists(_pendingFile)) File.Delete(_pendingFile); } catch { /* 忽略 */ }
            _pendingFile = null;
            _pendingVersion = null;
            Schedule(startup: false);
        }
    }

    private static DateTime? ReadLastCheck()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(Installer.AppKey);
            var s = key?.GetValue(LastCheckValue) as string;
            if (s != null && DateTime.TryParse(s, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var d))
                return d.ToUniversalTime();
        }
        catch { /* 忽略 */ }
        return null;
    }

    private static void WriteLastCheck(DateTime utc)
    {
        try
        {
            using var key = Registry.CurrentUser.CreateSubKey(Installer.AppKey);
            key.SetValue(LastCheckValue, utc.ToString("o", CultureInfo.InvariantCulture));
        }
        catch { /* 忽略 */ }
    }

    public void Dispose()
    {
        _timer.Stop();
        _timer.Dispose();
    }
}
