using System.Diagnostics;

namespace MaxDesktop;

internal sealed class TrayApp : ApplicationContext
{
    private readonly NotifyIcon _icon;
    private readonly ToolStripMenuItem _enabledItem;
    private readonly ToolStripMenuItem _autoStartItem;
    private readonly ToolStripMenuItem[] _intervalItems;
    private readonly VirtualDesktopService _vd = new();
    private readonly DesktopController? _controller;
    private readonly WinEventMonitor? _monitor;
    private readonly UpdateService _updates;
    private readonly ExitSignal _exitSignal;
    private AppConfig _config;

    public TrayApp(bool updated)
    {
        _config = AppConfig.Load();
        Log.Verbose = _config.VerboseLog;

        _enabledItem = new ToolStripMenuItem("启用", null, (_, _) => ToggleEnabled()) { Checked = _config.Enabled };
        _autoStartItem = new ToolStripMenuItem("开机自启", null, (_, _) => ToggleAutoStart()) { Checked = AutoStart.IsEnabled };

        _intervalItems =
        [
            MakeIntervalItem("每小时", UpdateInterval.Hour),
            MakeIntervalItem("每天", UpdateInterval.Day),
            MakeIntervalItem("每周", UpdateInterval.Week),
            MakeIntervalItem("关闭", UpdateInterval.Off),
        ];

        var updateMenu = new ToolStripMenuItem("自动更新");
        updateMenu.DropDownItems.Add(new ToolStripMenuItem($"当前版本 v{Updater.CurrentVersionText}") { Enabled = false });
        updateMenu.DropDownItems.Add(new ToolStripSeparator());
        foreach (var item in _intervalItems) updateMenu.DropDownItems.Add(item);
        updateMenu.DropDownItems.Add(new ToolStripSeparator());
        updateMenu.DropDownItems.Add("立即检查更新", null, (_, _) => _updates?.CheckNow());

        var menu = new ContextMenuStrip();
        menu.Items.Add(_enabledItem);
        menu.Items.Add(_autoStartItem);
        menu.Items.Add(updateMenu);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("编辑配置", null, (_, _) => OpenFile(AppConfig.FilePath));
        menu.Items.Add("重新加载配置", null, (_, _) => ReloadConfig());
        menu.Items.Add("查看日志", null, (_, _) => OpenFile(Log.FilePath));
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("退出", null, (_, _) => ExitThread());

        _icon = new NotifyIcon
        {
            Icon = Interop.Native.LoadAppIcon(SystemInformation.SmallIconSize.Width)
                   ?? Icon.ExtractAssociatedIcon(Application.ExecutablePath) ?? SystemIcons.Application,
            Text = $"MaxDesktop v{Updater.CurrentVersionText}",
            ContextMenuStrip = menu,
            Visible = true,
        };
        _icon.DoubleClick += (_, _) => ToggleEnabled();

        RefreshUpdateMenu();

        _exitSignal = new ExitSignal(() => { Log.Info("收到新版本覆盖安装请求，退出"); ExitThread(); });

        _updates = new UpdateService(
            () => _controller?.ManagedCount ?? 0,
            (title, msg, icon) => _icon.ShowBalloonTip(3000, title, msg, icon),
            (exe, old) => { Program.RequestRestart(exe, old); ExitThread(); });
        _updates.Start(_config.UpdateInterval);

        try
        {
            _vd.Initialize();
            _controller = new DesktopController(_vd, Win32WindowSystem.Instance, _config);
            _monitor = new WinEventMonitor(_controller);
            _monitor.Start();
            UpdateTooltip();
            if (updated) _icon.ShowBalloonTip(3000, "MaxDesktop", $"已更新到 v{Updater.CurrentVersionText}", ToolTipIcon.Info);
            Interop.Native.TrimWorkingSet();
        }
        catch (Exception ex)
        {
            Log.Error("初始化失败", ex);
            _icon.ShowBalloonTip(5000, "MaxDesktop 初始化失败", ex.Message, ToolTipIcon.Error);
            _enabledItem.Enabled = false;
        }
    }

    private ToolStripMenuItem MakeIntervalItem(string text, UpdateInterval interval) =>
        new(text, null, (_, _) => SetUpdateInterval(interval)) { Tag = interval };

    private void RefreshUpdateMenu()
    {
        foreach (var item in _intervalItems)
            item.Checked = (UpdateInterval)item.Tag == _config.UpdateInterval;
    }

    private void ApplyConfig(AppConfig config)
    {
        _config = config;
        Log.Verbose = config.VerboseLog;
        _controller?.UpdateConfig(config);
        _enabledItem.Checked = config.Enabled;
    }

    private void SetUpdateInterval(UpdateInterval interval)
    {
        ApplyConfig(AppConfig.Modify(c => c.UpdateInterval = interval));
        RefreshUpdateMenu();
        _updates.Configure(interval);
        UpdateTooltip();
    }

    private void ToggleEnabled()
    {
        if (_controller == null) return;
        ApplyConfig(AppConfig.SaveEnabled(!_config.Enabled));
        UpdateTooltip();
    }

    private void ReloadConfig()
    {
        ApplyConfig(AppConfig.Load());
        RefreshUpdateMenu();
        _updates.Configure(_config.UpdateInterval);
        UpdateTooltip();
        _icon.ShowBalloonTip(2000, "MaxDesktop", "配置已重新加载", ToolTipIcon.Info);
    }

    private void UpdateTooltip() =>
        _icon.Text = $"MaxDesktop v{Updater.CurrentVersionText} - {(_config.Enabled ? "已启用" : "已暂停")} ({_vd.Variant})";

    private void ToggleAutoStart()
    {
        if (AutoStart.IsEnabled) AutoStart.Disable();
        else AutoStart.Enable(Application.ExecutablePath);
        _autoStartItem.Checked = AutoStart.IsEnabled;
    }

    private static void OpenFile(string path)
    {
        if (!File.Exists(path)) File.WriteAllText(path, "");
        Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
    }

    protected override void ExitThreadCore()
    {
        try
        {
            _exitSignal.Dispose();
            _updates.Dispose();
            _monitor?.Dispose();
            if (_config.RestoreOnExit) _controller?.RestoreAll();
        }
        catch (Exception ex)
        {
            Log.Error("退出清理失败", ex);
        }
        _icon.Visible = false;
        _icon.Dispose();
        Log.Info("程序退出");
        base.ExitThreadCore();
    }
}
