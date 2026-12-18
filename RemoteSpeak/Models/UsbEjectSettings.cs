using System.ComponentModel;
using System.Runtime.CompilerServices;

namespace RemoteSpeak.Models;

public enum DriveSelectionMode
{
    AllRemovable = 0,
    FixedLetter = 1,
}

/// <summary>
/// 弹出成功后的提示方式。
/// </summary>
public enum NotificationMode
{
    /// <summary>不提示。</summary>
    None = 0,

    /// <summary>用 ClassIsland 自带的提醒（屏幕遮罩 + 正文，可在【提醒】设置里统一配置）。</summary>
    ClassIsland = 1,

    /// <summary>用 Windows 系统通知（右下角 Toast），由 ClassIsland 的平台层发送。</summary>
    Windows = 2,

    /// <summary>用插件自己的右下角提示窗（白色亚克力）。</summary>
    Toast = 3,
}

/// <summary>
/// 插件设置。由设置页读写，保存在插件配置目录的 settings.json。
/// </summary>
public class UsbEjectSettings : INotifyPropertyChanged
{
    bool _enabled = true;
    bool _skipConsecutiveClass;
    int _breakGapThresholdMinutes = 15;
    int _delaySeconds = 3;
    DriveSelectionMode _driveMode = DriveSelectionMode.AllRemovable;
    char _driveLetter = 'F';
    NotificationMode _notificationMode = NotificationMode.Windows;
    string _notificationText = "";
    string _broadcastSignalName = "U盘已弹出";

    /// <summary>总开关。</summary>
    public bool Enabled
    {
        get => _enabled;
        set => Set(ref _enabled, value);
    }

    /// <summary>
    /// 连堂中间不弹出，只在连堂结束时弹。
    /// </summary>
    /// <remarks>
    /// 默认关闭：每节课下课都弹，不管连不连堂。
    /// </remarks>
    public bool SkipConsecutiveClass
    {
        get => _skipConsecutiveClass;
        set => Set(ref _skipConsecutiveClass, value);
    }

    /// <summary>课间超过这么多分钟就不算连堂。</summary>
    public int BreakGapThresholdMinutes
    {
        get => _breakGapThresholdMinutes;
        set => Set(ref _breakGapThresholdMinutes, value);
    }

    /// <summary>下课后延迟多少秒再弹。</summary>
    public int DelaySeconds
    {
        get => _delaySeconds;
        set => Set(ref _delaySeconds, value);
    }

    /// <summary>弹出范围。</summary>
    public DriveSelectionMode DriveMode
    {
        get => _driveMode;
        set => Set(ref _driveMode, value);
    }

    /// <summary>指定盘符，仅 <see cref="DriveSelectionMode.FixedLetter"/> 时生效。</summary>
    public char DriveLetter
    {
        get => _driveLetter;
        set => Set(ref _driveLetter, value);
    }

    /// <summary>弹出成功后的提示方式。</summary>
    public NotificationMode NotificationMode
    {
        get => _notificationMode;
        set => Set(ref _notificationMode, value);
    }

    /// <summary>
    /// 自定义提示文字。支持 <c>{盘符}</c> 和 <c>{数量}</c> 两个占位符，留空用默认文案。
    /// </summary>
    public string NotificationText
    {
        get => _notificationText;
        set => Set(ref _notificationText, value);
    }

    /// <summary>弹出后广播的信号名。留空则不广播。</summary>
    public string BroadcastSignalName
    {
        get => _broadcastSignalName;
        set => Set(ref _broadcastSignalName, value);
    }

    // ---- 仅供界面绑定 ----

    public int DriveModeIndex
    {
        get => (int)DriveMode;
        set
        {
            DriveMode = (DriveSelectionMode)value;
            Raise(nameof(DriveModeIndex));
            Raise(nameof(IsFixedLetterMode));
        }
    }

    public bool IsFixedLetterMode => DriveMode == DriveSelectionMode.FixedLetter;

    public string DriveLetterText
    {
        get => DriveLetter.ToString();
        set => DriveLetter = string.IsNullOrWhiteSpace(value)
            ? 'F'
            : char.ToUpperInvariant(value.Trim()[0]);
    }

    public int NotificationModeIndex
    {
        get => (int)NotificationMode;
        set
        {
            NotificationMode = (NotificationMode)value;
            Raise(nameof(NotificationModeIndex));
            Raise(nameof(IsNotificationEnabled));
            Raise(nameof(IsWindowsNotification));
        }
    }

    /// <summary>是否要提示（选了「不提示」时为 false）。</summary>
    public bool IsNotificationEnabled => NotificationMode != NotificationMode.None;

    /// <summary>是否选了 Windows 通知。用于在非 Windows 上显示提示条。</summary>
    public bool IsWindowsNotification => NotificationMode == NotificationMode.Windows;

    public event PropertyChangedEventHandler? PropertyChanged;

    void Set<T>(ref T field, T value, [CallerMemberName] string? name = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value)) return;
        field = value;
        Raise(name);

        if (name == nameof(DriveMode))
        {
            Raise(nameof(DriveModeIndex));
            Raise(nameof(IsFixedLetterMode));
        }
        else if (name == nameof(DriveLetter))
        {
            Raise(nameof(DriveLetterText));
        }
        else if (name == nameof(NotificationMode))
        {
            Raise(nameof(NotificationModeIndex));
            Raise(nameof(IsNotificationEnabled));
            Raise(nameof(IsWindowsNotification));
        }
    }

    void Raise(string? name) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}
