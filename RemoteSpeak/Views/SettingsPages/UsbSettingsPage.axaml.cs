using Avalonia.Interactivity;
using ClassIsland.Core.Abstractions.Controls;
using ClassIsland.Core.Attributes;
using ClassIsland.Core.Enums.SettingsWindow;
using ClassIsland.Shared;
using RemoteSpeak.Models;
using RemoteSpeak.Services;

namespace RemoteSpeak.Views.SettingsPages;

/// <summary>
/// 「班级管理」分组下的「U盘」页：下课自动弹出可移动磁盘的设置与运行日志。
/// 独立版 EjectUsb 的「设置」「运行日志」两页合并到这里。
/// </summary>
[Group(SettingsGroupIds.Group)]
[SettingsPageInfo(
    "seewo.remotespeak.usb",
    "U盘",
    "\uE957",
    "\uE957",
    SettingsPageCategory.External)]
public partial class UsbSettingsPage : SettingsPageBase
{
    public Settings Settings => IAppHost.GetService<Plugin>().Settings;

    public UsbLogService Log => IAppHost.GetService<UsbLogService>();

    private UsbNotifyService Notify => IAppHost.GetService<UsbNotifyService>();

    public UsbSettingsPage()
    {
        InitializeComponent();
        DataContext = this;
    }

    private void ButtonTestNotify_OnClick(object? sender, RoutedEventArgs e) => Notify.ShowTest();

    private void ButtonClearLog_OnClick(object? sender, RoutedEventArgs e) => Log.Clear();
}
