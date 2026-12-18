namespace RemoteSpeak.Models;

public enum UsbLogKind
{
    Info,
    Warn,
    Error,
}

/// <summary>一条界面日志。</summary>
public class UsbLogEntry(DateTime time, UsbLogKind kind, string message)
{
    public DateTime Time { get; } = time;
    public UsbLogKind Kind { get; } = kind;
    public string Message { get; } = message;

    public string TimeText => Time.ToString("HH:mm:ss");

    public bool IsWarn => Kind == UsbLogKind.Warn;
    public bool IsError => Kind == UsbLogKind.Error;
}
