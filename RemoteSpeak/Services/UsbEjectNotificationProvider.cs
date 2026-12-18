using ClassIsland.Core.Abstractions.Services.NotificationProviders;
using ClassIsland.Core.Attributes;
using ClassIsland.Core.Models.Notification;
using NotificationRequest = ClassIsland.Core.Models.Notification.NotificationRequest;

namespace RemoteSpeak.Services;

/// <summary>
/// 挂在 ClassIsland 提醒体系里的提醒提供方。
/// </summary>
/// <remarks>
/// 插件把「弹出后提示」的 ClassIsland 方案接到这里：提醒的开关、音效、时长、优先级
/// 都走 ClassIsland 自己的【提醒】设置页，插件不重复造一套。
/// </remarks>
[NotificationProviderInfo("A2F4C9D1-7B3E-4E8A-9C6F-1D2B3A4C5E6F", "U盘弹出", "\uE957",
    "在下课后自动弹出 U 盘后发出提醒。")]
public class UsbEjectNotificationProvider : NotificationProviderBase
{
    /// <summary>
    /// 宿主启动后由 DI 创建的实例。提醒服务还没就绪时为 null。
    /// </summary>
    public static UsbEjectNotificationProvider? Instance { get; private set; }

    public UsbEjectNotificationProvider() => Instance = this;

    /// <summary>
    /// 发一条提醒：遮罩上写标题，正文写细节。
    /// </summary>
    public void Show(string title, string body)
    {
        ShowNotification(new NotificationRequest
        {
            MaskContent = NotificationContent.CreateTwoIconsMask(title,
                factory: x => x.Duration = TimeSpan.FromSeconds(3)),
            OverlayContent = NotificationContent.CreateSimpleTextContent(body,
                x => x.Duration = TimeSpan.FromSeconds(6)),
        });
    }
}
