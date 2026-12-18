using Avalonia.Threading;
using ClassIsland.Platforms.Abstraction;
using ClassIsland.Platforms.Abstraction.Stubs.Services;
using RemoteSpeak.Core;
using RemoteSpeak.Models;
using RemoteSpeak.Views;

namespace RemoteSpeak.Services;

/// <summary>
/// U 盘弹出后的提示：ClassIsland 提醒 / Windows 通知 / 右下角提示窗 / 不提示。
/// </summary>
/// <remarks>
/// 前两种沿用独立版的逻辑——都借宿主的能力，不直接调 Win32/WinRT；
/// 右下角提示窗用插件自己的 ToastWindow，和请假、喊话共用同一套外观。
/// Windows 通知发不出去（非 Windows、平台服务是空实现）时自动退回 ClassIsland 提醒。
/// </remarks>
public class UsbNotifyService(Settings settings, UsbLogService log)
{
    private ToastWindow? _toast;

    /// <summary>一次弹出结束后调用：有成功的报成功，全失败的报失败，部分成功的两条都说。</summary>
    public void NotifyResult(IReadOnlyList<string> ejected, IReadOnlyList<EjectResult> failed)
    {
        var usb = settings.Usb;
        if (usb.NotificationMode == NotificationMode.None) return;

        if (ejected.Count == 0)
        {
            Show(EjectNotice.FailureTitle, EjectNotice.Failure(failed));
            return;
        }

        var text = EjectNotice.Success(usb.NotificationText, ejected);
        if (failed.Count > 0)
            text += "；失败：" + EjectNotice.Failure(failed);

        Show(failed.Count == 0 ? EjectNotice.SuccessTitle : "U盘部分弹出", text);
    }

    /// <summary>设置页「发送测试提示」按钮用。</summary>
    public void ShowTest()
    {
        var usb = settings.Usb;
        if (usb.NotificationMode == NotificationMode.None)
        {
            log.Info("当前提示方式为「不提示」，没有发送测试提示");
            return;
        }

        Show(EjectNotice.SuccessTitle, EjectNotice.Success(usb.NotificationText, ["F:"]) + "（测试）");
    }

    private void Show(string title, string body)
    {
        var mode = settings.Usb.NotificationMode;

        if (mode == NotificationMode.Toast)
        {
            ShowToastWindow(title, body);
            return;
        }

        if (mode == NotificationMode.Windows && TryShowWindowsToast(title, body))
            return;

        ShowClassIsland(title, body);
    }

    private void ShowToastWindow(string title, string body)
    {
        Dispatcher.UIThread.Post(() =>
        {
            try
            {
                _toast?.Close();
                _toast = new ToastWindow(title, body, settings.Leave, seconds: 8);
                _toast.Show();
                log.Info("已发送右下角提示窗：" + body);
            }
            catch (Exception ex)
            {
                // 弹不出窗口不能影响课堂。
                log.Warn("右下角提示窗没弹出来：" + ex.Message);
            }
        });
    }

    private bool TryShowWindowsToast(string title, string body)
    {
        if (!OperatingSystem.IsWindows())
        {
            log.Warn("Windows 通知只在 Windows 上可用，本次改用 ClassIsland 提醒");
            return false;
        }

        var toast = PlatformServices.DesktopToastService;
        if (toast is DesktopToastServiceStub)
        {
            log.Warn("宿主的桌面通知服务是空实现，本次改用 ClassIsland 提醒");
            return false;
        }

        try
        {
            Dispatcher.UIThread.Post(() => _ = ShowToastAsync(toast, title, body));
            log.Info("已发送 Windows 通知：" + body);
            return true;
        }
        catch (Exception ex)
        {
            log.Warn("发送 Windows 通知失败，改用 ClassIsland 提醒：" + ex.Message);
            return false;
        }
    }

    private static async Task ShowToastAsync(ClassIsland.Platforms.Abstraction.Services.IDesktopToastService toast,
        string title, string body)
    {
        try
        {
            await toast.ShowToastAsync(title, body);
        }
        catch (Exception)
        {
            // Toast 失败不影响课堂。
        }
    }

    private void ShowClassIsland(string title, string body)
    {
        var provider = UsbEjectNotificationProvider.Instance;
        if (provider is null)
        {
            log.Warn("ClassIsland 提醒服务还没就绪，本次没有提示");
            return;
        }

        Dispatcher.UIThread.Post(() => provider.Show(title, body));
        log.Info("已发送 ClassIsland 提醒：" + body);
    }
}
