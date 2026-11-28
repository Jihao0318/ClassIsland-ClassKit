namespace RemoteSpeak.Services;

/// <summary>
/// 提醒只能由提供方实例本身发出，而 AddNotificationProvider 只把它注册成 IHostedService，
/// 按具体类型取不到，所以用这个单例把实例递给设置页的测试按钮。
/// </summary>
public sealed class LeaveAnnounceState
{
    public LeaveNotificationProvider? Provider { get; set; }
}
