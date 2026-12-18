using System.Management;
using System.Runtime.Versioning;
using Microsoft.Extensions.Logging;

namespace RemoteSpeak.Services;

/// <summary>
/// U 盘插拔监听：WMI Win32_VolumeChangeEvent，事件驱动。
/// </summary>
public sealed class UsbWatcher(ILogger<UsbWatcher> logger) : IDisposable
{
    ManagementEventWatcher? _watcher;

    public event EventHandler? Changed;

    public void Start()
    {
        if (!OperatingSystem.IsWindows()) return;

        var query = new WqlEventQuery(
            "SELECT * FROM Win32_VolumeChangeEvent WHERE EventType = 2 OR EventType = 3");

        _watcher = new ManagementEventWatcher(query);
        _watcher.EventArrived += OnEventArrived;
        _watcher.Start();

        logger.LogInformation("[班级管理·U盘] WMI 卷事件监听已启动");
    }

    void OnEventArrived(object sender, EventArrivedEventArgs e) => Changed?.Invoke(this, EventArgs.Empty);

    public void Stop()
    {
        if (!OperatingSystem.IsWindows() || _watcher is null) return;

        _watcher.EventArrived -= OnEventArrived;
        _watcher.Stop();
        _watcher.Dispose();
        _watcher = null;
    }

    public void Dispose() => Stop();
}
