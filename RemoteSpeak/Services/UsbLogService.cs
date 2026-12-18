using System.Collections.ObjectModel;
using System.ComponentModel;
using Avalonia.Threading;
using RemoteSpeak.Models;
using Microsoft.Extensions.Logging;

namespace RemoteSpeak.Services;

/// <summary>
/// 界面日志：最多保留 50 条，最新的在最上面。
/// </summary>
/// <remarks>
/// 后台线程（WMI 回调、下课事件）也会写入，所以统一走 UI 线程调度。
/// </remarks>
public class UsbLogService : INotifyPropertyChanged
{
    public const int MaxEntries = 50;

    readonly ILogger<UsbLogService> _logger;
    readonly object _gate = new();

    public UsbLogService(ILogger<UsbLogService> logger) => _logger = logger;

    public ObservableCollection<UsbLogEntry> Entries { get; } = [];

    public bool HasEntries => Entries.Count > 0;

    public string HeaderText => Entries.Count == 0
        ? "运行日志"
        : $"运行日志（{Entries.Count} 条）";

    public void Info(string message) => Add(UsbLogKind.Info, message);
    public void Warn(string message) => Add(UsbLogKind.Warn, message);
    public void Error(string message) => Add(UsbLogKind.Error, message);

    public void Add(UsbLogKind kind, string message)
    {
        // 同时写进 ClassIsland 日志，方便事后排查。
        switch (kind)
        {
            case UsbLogKind.Warn: _logger.LogWarning("[班级管理·U盘] {Message}", message); break;
            case UsbLogKind.Error: _logger.LogError("[班级管理·U盘] {Message}", message); break;
            default: _logger.LogInformation("[班级管理·U盘] {Message}", message); break;
        }

        var entry = new UsbLogEntry(DateTime.Now, kind, message);

        if (Dispatcher.UIThread.CheckAccess())
            Insert(entry);
        else
            Dispatcher.UIThread.Post(() => Insert(entry));
    }

    void Insert(UsbLogEntry entry)
    {
        lock (_gate)
        {
            Entries.Insert(0, entry);

            while (Entries.Count > MaxEntries)
                Entries.RemoveAt(Entries.Count - 1);
        }

        RaiseCountChanged();
    }

    public void Clear()
    {
        if (!Dispatcher.UIThread.CheckAccess())
        {
            Dispatcher.UIThread.Post(Clear);
            return;
        }

        lock (_gate)
            Entries.Clear();

        RaiseCountChanged();
    }

    void RaiseCountChanged()
    {
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(HasEntries)));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(HeaderText)));
    }

    public event PropertyChangedEventHandler? PropertyChanged;
}
