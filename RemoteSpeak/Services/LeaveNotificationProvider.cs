using Avalonia.Threading;
using ClassIsland.Core.Abstractions.Services;
using ClassIsland.Core.Abstractions.Services.NotificationProviders;
using ClassIsland.Core.Attributes;
using ClassIsland.Core.Models.Notification;
using RemoteSpeak.Models;
using RemoteSpeak.Views;
using Microsoft.Extensions.Logging;

namespace RemoteSpeak.Services;

/// <summary>
/// 「请假」提醒提供方：上课铃响时，把今天的请假名单播出去。
/// 排在宿主「上课提醒」后面播放，所以听起来就是「上课」念完接着念请假。
/// </summary>
[NotificationProviderInfo(
    "5D3E7A61-9C24-4B8F-8A1E-6C2B0F4D9E73",
    "请假",
    "\uE716",
    "每天上课时播报请假名单")]
public sealed class LeaveNotificationProvider : NotificationProviderBase
{
    private readonly ILessonsService _lessons;
    private readonly LeaveStore _store;
    private readonly Settings _settings;
    private readonly IExactTimeService _exactTime;
    private readonly ILogger<LeaveNotificationProvider> _logger;

    private ToastWindow? _toast;
    private DateOnly? _lastAnnouncedDate;
    private int _lastAnnouncedIndex = -1;

    public LeaveNotificationProvider(
        ILessonsService lessons,
        LeaveStore store,
        Settings settings,
        IExactTimeService exactTime,
        LeaveAnnounceState state,
        ILogger<LeaveNotificationProvider> logger)
    {
        _lessons = lessons;
        _store = store;
        _settings = settings;
        _exactTime = exactTime;
        _logger = logger;
        state.Provider = this;

        _lessons.OnClass += OnClass;
    }

    /// <summary>只弹右下角那个窗口，用来单独调它的样式和按钮延迟；没人请假就用两个假名字。</summary>
    public void ToastTest()
    {
        var today = Today();
        if (today.Count == 0)
        {
            var date = DateOnly.FromDateTime(_exactTime.GetCurrentLocalDateTime());
            today =
            [
                new LeaveRecord { Name = "张三", Date = date, Reason = LeaveReasons.Sick },
                new LeaveRecord { Name = "李四", Date = date, Reason = LeaveReasons.Personal }
            ];
        }

        ShowToast(today);
    }

    /// <summary>设置页的测试按钮直接调这个：绕过节流，立刻播一条。没人请假就念一句测试词。</summary>
    public void AnnounceTest()
    {
        var today = Today();
        if (today.Count == 0)
        {
            ShowText("请假播报测试。");
            return;
        }

        // 测试按钮两个都展示一遍，方便看清长什么样，不受开关限制。
        ShowNotification(today);
        ShowToast(today);
    }

    private void OnClass(object? sender, EventArgs e)
    {
        try
        {
            var today = _store.Today(_exactTime.GetCurrentLocalDateTime(), _settings.Leave.NoonBoundaryHour);

            var context = new LeaveAnnounceContext(IsSameSubjectAsPrevious(), today.Count);
            if (!LeaveAnnouncePolicy.ShouldReact(context))
            {
                return;
            }

            // 宿主可能重放 OnClass（改课表、休眠唤醒、重进课程状态），同一节课只反应一次。
            var date = DateOnly.FromDateTime(_exactTime.GetCurrentLocalDateTime());
            var index = _lessons.CurrentSelectedIndex;
            if (_lastAnnouncedDate == date && _lastAnnouncedIndex == index)
            {
                return;
            }

            _lastAnnouncedDate = date;
            _lastAnnouncedIndex = index;

            // 提醒和窗口是两个独立开关：可以只弹窗口不出声，也可以只发提醒。
            if (_settings.Leave.AnnounceEnabled)
            {
                ShowNotification(today);
            }

            if (_settings.Leave.ToastEnabled)
            {
                ShowToast(today);
            }
        }
        catch (Exception ex)
        {
            // 播不出请假不能把上课事件打断。
            _logger.LogError(ex, "播报请假名单失败");
        }
    }

    private IReadOnlyList<LeaveRecord> Today() =>
        _store.Today(_exactTime.GetCurrentLocalDateTime(), _settings.Leave.NoonBoundaryHour);

    private void ShowNotification(IReadOnlyList<LeaveRecord> today) =>
        ShowText(LeaveAnnouncePolicy.BuildSpeech(today), FormatNames(today));

    /// <summary>
    /// 右下角提示窗：和中间的提醒并存，互不影响。关了开关就只发提醒。
    /// 窗口要在 UI 线程上建，从课表事件里过来时不一定在 UI 线程。
    /// </summary>
    private void ShowToast(IReadOnlyList<LeaveRecord> today)
    {
        Dispatcher.UIThread.Post(() =>
        {
            try
            {
                _toast?.Close();
                _toast = new ToastWindow(today, _settings.Leave, _settings.Leave.ToastSeconds);
                _toast.Show();
            }
            catch (Exception ex)
            {
                // 弹不出窗口不能影响播报。
                _logger.LogError(ex, "显示请假提示窗失败");
            }
        });
    }

    /// <summary>正文里滚动的就是这份名单：名字，有原因就带括号。</summary>
    private static string FormatNames(IReadOnlyList<LeaveRecord> today) =>
        string.Join(" ", today.Select(record =>
        {
            var reason = LeaveReasons.ToLabel(record.Reason);
            return reason.Length > 0 ? $"{record.Name}（{reason}）" : record.Name;
        }));

    private void ShowText(string speech, string? displayText = null)
    {
        var times = _settings.Leave.AnnounceTimes;
        var duration = _settings.Leave.EstimateOverlayDuration(speech, times);
        var speak = _settings.Leave.AnnounceSpeechEnabled;

        // 遮罩只露一下「请假」，名单交给正文；遮罩段不出声，免得「请假」被当成一句话念。
        var mask = NotificationContent.CreateTwoIconsMask(
            "请假",
            hasRightIcon: false,
            factory: content =>
            {
                content.Duration = TimeSpan.FromSeconds(2);
                content.IsSpeechEnabled = false;
                content.SpeechContent = string.Empty;
            });

        // 正文就是一行静态文本：跟远程喊话一样定在那儿，下面的进度条自己走。
        var text = displayText ?? speech;
        var overlay = NotificationContent.CreateSimpleTextContent(text, content =>
        {
            content.IsSpeechEnabled = speak;
            content.SpeechContent = speak ? SpeakScript.SpeechText(speech, times) : string.Empty;
            content.Duration = duration;
        });

        ShowNotification(new NotificationRequest
        {
            MaskContent = mask,
            OverlayContent = overlay,
        });
    }

    /// <summary>
    /// 这一节和上一节是不是同一科。取不到课表、索引不对时一律当作「不是」，
    /// 宁可多播一次，也不要因为算不出来就吞掉。
    /// </summary>
    private bool IsSameSubjectAsPrevious()
    {
        var plan = _lessons.CurrentClassPlan;
        if (plan == null)
        {
            return false;
        }

        var items = plan.ValidTimeLayoutItems;
        var index = _lessons.CurrentSelectedIndex;
        if (items == null || index <= 0 || index >= items.Count)
        {
            return false;
        }

        // 本节之前有几个上课项 = 本节是第几节（0 基）。
        var workIndex = 0;
        for (var i = 0; i < index; i++)
        {
            if (items[i].TimeType == 0)
            {
                workIndex++;
            }
        }

        var workTotal = items.Count(item => item.TimeType == 0);
        var positions = LeaveAnnouncePolicy.ResolveClassPositions(
            plan.Classes.Count, items.Count, workTotal, index, workIndex);

        if (positions is not var (currentPos, previousPos))
        {
            return false;
        }

        var current = plan.Classes[currentPos];
        var previous = plan.Classes[previousPos];
        if (current == null || previous == null)
        {
            return false;
        }

        return current.SubjectId != Guid.Empty && current.SubjectId == previous.SubjectId;
    }
}
