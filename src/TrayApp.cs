using System.Diagnostics;
using Microsoft.Win32;

namespace MaxDesktop;

internal sealed class TrayApp : ApplicationContext
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string AppName = "MaxDesktop";

    private readonly NotifyIcon _icon;
    private readonly ToolStripMenuItem _enabledItem;
    private readonly ToolStripMenuItem _autoStartItem;
    private readonly VirtualDesktopService _vd = new();
    private readonly DesktopController? _controller;
    private readonly WinEventMonitor? _monitor;
    private AppConfig _config;

    public TrayApp()
    {
        _config = AppConfig.Load();

        _enabledItem = new ToolStripMenuItem("启用", null, (_, _) => ToggleEnabled()) { Checked = _config.Enabled };
        _autoStartItem = new ToolStripMenuItem("开机自启", null, (_, _) => ToggleAutoStart()) { Checked = IsAutoStart() };

        var menu = new ContextMenuStrip();
        menu.Items.Add(_enabledItem);
        menu.Items.Add(_autoStartItem);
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
            Text = "MaxDesktop - 最大化独立桌面",
            ContextMenuStrip = menu,
            Visible = true,
        };
        _icon.DoubleClick += (_, _) => ToggleEnabled();

        try
        {
            _vd.Initialize();
            _controller = new DesktopController(_vd, Win32WindowSystem.Instance, _config);
            _monitor = new WinEventMonitor(_controller);
            _monitor.Start();
            UpdateTooltip();
            Interop.Native.TrimWorkingSet();
        }
        catch (Exception ex)
        {
            Log.Error("初始化失败", ex);
            _icon.ShowBalloonTip(5000, "MaxDesktop 初始化失败", ex.Message, ToolTipIcon.Error);
            _enabledItem.Enabled = false;
        }
    }

    private void ToggleEnabled()
    {
        if (_controller == null) return;
        _config.Enabled = !_config.Enabled;
        _config.Save();
        _enabledItem.Checked = _config.Enabled;
        UpdateTooltip();
    }

    private void ReloadConfig()
    {
        _config = AppConfig.Load();
        _controller?.UpdateConfig(_config);
        _enabledItem.Checked = _config.Enabled;
        UpdateTooltip();
        _icon.ShowBalloonTip(2000, "MaxDesktop", "配置已重新加载", ToolTipIcon.Info);
    }

    private void UpdateTooltip() =>
        _icon.Text = $"MaxDesktop - {(_config.Enabled ? "已启用" : "已暂停")} ({_vd.Variant})";

    private static bool IsAutoStart()
    {
        using var key = Registry.CurrentUser.OpenSubKey(RunKey);
        return key?.GetValue(AppName) != null;
    }

    private void ToggleAutoStart()
    {
        using var key = Registry.CurrentUser.CreateSubKey(RunKey);
        if (IsAutoStart()) key.DeleteValue(AppName, false);
        else key.SetValue(AppName, $"\"{Application.ExecutablePath}\"");
        _autoStartItem.Checked = IsAutoStart();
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
