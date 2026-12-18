using ClassIsland.Core.Abstractions.Services;
using RemoteSpeak.Core;
using RemoteSpeak.Models;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace RemoteSpeak.Services;

/// <summary>
/// 下课时自动弹出 U 盘：监听下课/放学事件，延迟后弹出可移动磁盘，广播信号并提示结果。
/// </summary>
/// <remarks>
/// 默认每节课下课都弹，不区分连堂；设置里打开「连堂中间不弹出」才会跳过连堂的课间。
/// </remarks>
public class UsbEjectService(
    ILessonsService lessonsService,
    IProfileService profileService,
    Settings settings,
    UsbLogService log,
    UsbWatcher watcher,
    UsbNotifyService notificationService,
    ILogger<UsbEjectService> logger) : IHostedService, IDisposable
{
    volatile bool _usbPresent;

    private UsbEjectSettings Usb => settings.Usb;

    public Task StartAsync(CancellationToken cancellationToken)
    {
        lessonsService.OnBreakingTime += OnBreakingTime;
        lessonsService.OnAfterSchool += OnAfterSchool;
        watcher.Changed += OnDeviceChanged;
        try
        {
            watcher.Start();
        }
        catch (Exception ex)
        {
            // 没有 WMI 之类的问题不能把课堂服务拖崩，只是没有插拔日志。
            logger.LogWarning(ex, "[班级管理·U盘] 插拔监听没启动起来");
        }

        log.Info("插件已启动：启用=" + Usb.Enabled
                 + "，连堂跳过=" + Usb.SkipConsecutiveClass
                 + "，提示方式=" + NotificationModeName(Usb.NotificationMode)
                 + "，广播信号=" + Usb.BroadcastSignalName);

        log.Info("磁盘探测：" + RemovableDriveEjector.Describe());

        RefreshPresence("启动时");

        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken cancellationToken)
    {
        lessonsService.OnBreakingTime -= OnBreakingTime;
        lessonsService.OnAfterSchool -= OnAfterSchool;
        watcher.Changed -= OnDeviceChanged;
        watcher.Stop();
        return Task.CompletedTask;
    }

    private void OnBreakingTime(object? sender, EventArgs e) => _ = HandleAsync("下课");
    private void OnAfterSchool(object? sender, EventArgs e) => _ = HandleAsync("放学");

    private void OnDeviceChanged(object? sender, EventArgs e) => _ = Task.Run(async () =>
    {
        await Task.Delay(700);
        RefreshPresence("设备变化");
    });

    private void RefreshPresence(string reason)
    {
        var drives = RemovableDriveEjector.FindTargets(true, 'F');
        var present = drives.Count > 0;
        if (present == _usbPresent) return;

        _usbPresent = present;

        if (present)
            log.Info(reason + "：检测到 U 盘 " + string.Join("、", drives));
        else
            log.Info(reason + "：U 盘已拔出");
    }

    private async Task HandleAsync(string reason)
    {
        try
        {
            var usb = settings.Usb;

            if (!usb.Enabled)
            {
                log.Info(reason + "：总开关已关闭，跳过");
                return;
            }

            if (usb.SkipConsecutiveClass && IsMidConsecutiveClass(usb, out var note))
            {
                log.Info(reason + "：连堂中间，不弹出（" + note + "）");
                return;
            }

            var allRemovable = usb.DriveMode == DriveSelectionMode.AllRemovable;
            var targets = RemovableDriveEjector.FindTargets(allRemovable, usb.DriveLetter);

            if (targets.Count == 0)
            {
                log.Info(reason + "：没有可弹出的盘。磁盘探测：" + RemovableDriveEjector.Describe());
                return;
            }

            log.Info(reason + "：准备弹出 " + string.Join("、", targets)
                     + (usb.DelaySeconds > 0 ? "，延迟 " + usb.DelaySeconds + " 秒" : ""));

            if (usb.DelaySeconds > 0)
                await Task.Delay(TimeSpan.FromSeconds(usb.DelaySeconds));

            var ejected = new List<string>();
            var failed = new List<EjectResult>();
            foreach (var drive in targets)
            {
                var result = RemovableDriveEjector.Eject(drive);
                if (result.Success)
                {
                    ejected.Add(drive);
                    log.Info(drive + " 已弹出");
                }
                else
                {
                    failed.Add(result);
                    log.Warn(drive + " 弹出失败：" + result.Message);
                }
            }

            _usbPresent = RemovableDriveEjector.FindTargets(true, 'F').Count > 0;

            log.Info(reason + "完成：成功 " + ejected.Count + " 个，失败 " + failed.Count + " 个");

            // 先广播（给自动化用），再弹提示（给人看）。
            if (ejected.Count > 0)
                UsbBroadcastService.Emit(usb.BroadcastSignalName, log);
            else
                log.Warn("弹出全部失败，未广播信号");

            notificationService.NotifyResult(ejected, failed);
        }
        catch (Exception ex)
        {
            log.Error("处理" + reason + "时出错：" + ex.Message);
        }
    }

    private bool IsMidConsecutiveClass(UsbEjectSettings usb, out string note)
    {
        note = "";

        var plan = lessonsService.CurrentClassPlan;
        if (plan?.TimeLayout is null)
        {
            note = "课表未加载";
            return false;
        }

        var layouts = plan.TimeLayout.Layouts
            .Select(x => new LayoutSlot(x.TimeType, x.StartTime, x.EndTime))
            .ToList();

        var subjects = profileService.Profile.Subjects;
        var names = plan.Classes
            .Select(c => subjects.TryGetValue(c.SubjectId, out var s) ? s.Name : null)
            .ToList();

        var result = ConsecutiveClassLogic.IsMidConsecutiveClass(
            layouts, names, DateTime.Now.TimeOfDay,
            TimeSpan.FromMinutes(usb.BreakGapThresholdMinutes));

        if (result) note = "前后同科目，课间未超过 " + usb.BreakGapThresholdMinutes + " 分钟";

        return result;
    }

    private static string NotificationModeName(NotificationMode mode) => mode switch
    {
        NotificationMode.None => "不提示",
        NotificationMode.ClassIsland => "ClassIsland 提醒",
        NotificationMode.Toast => "右下角提示窗",
        _ => "Windows 通知",
    };

    public void Dispose() => watcher.Dispose();
}
