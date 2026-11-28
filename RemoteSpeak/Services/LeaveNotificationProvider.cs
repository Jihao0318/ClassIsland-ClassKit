using ClassIsland.Core.Abstractions.Services;
using ClassIsland.Core.Abstractions.Services.NotificationProviders;
using ClassIsland.Core.Attributes;
using ClassIsland.Core.Models.Notification;
using RemoteSpeak.Models;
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

    private DateOnly? _announcedDate;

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

    /// <summary>设置页的测试按钮直接调这个：绕过节流，立刻播一条。没人请假就念一句测试词。</summary>
    public void AnnounceTest()
    {
        var today = Today();
        if (today.Count == 0)
        {
            ShowText("请假播报测试。");
            return;
        }

        Show(today);
    }

    private void OnClass(object? sender, EventArgs e)
    {
        try
        {
            var now = _exactTime.GetCurrentLocalDateTime();
            var day = DateOnly.FromDateTime(now);
            var today = _store.Today(now, _settings.Leave.NoonBoundaryHour);

            var context = new LeaveAnnounceContext(
                _settings.Leave.AnnounceEnabled,
                _settings.Leave.AnnounceEveryClass,
                _announcedDate == day,
                IsSameSubjectAsPrevious(),
                today.Count);

            if (!LeaveAnnouncePolicy.ShouldAnnounce(context))
            {
                return;
            }

            // 先记再播：播失败也不该在同一节反复重试。
            _announcedDate = day;
            Show(today);
        }
        catch (Exception ex)
        {
            // 播不出请假不能把上课事件打断。
            _logger.LogError(ex, "播报请假名单失败");
        }
    }

    private IReadOnlyList<LeaveRecord> Today() =>
        _store.Today(_exactTime.GetCurrentLocalDateTime(), _settings.Leave.NoonBoundaryHour);

    private void Show(IReadOnlyList<LeaveRecord> today) => ShowText(LeaveAnnouncePolicy.BuildSpeech(today));

    private void ShowText(string speech)
    {
        var times = _settings.Leave.AnnounceTimes;

        ShowNotification(new NotificationRequest
        {
            MaskContent = NotificationContent.CreateTwoIconsMask(
                "请假",
                hasRightIcon: false,
                factory: content =>
                {
                    content.IsSpeechEnabled = true;
                    content.SpeechContent = SpeakScript.SpeechText(speech, times);
                    content.Duration = _settings.EstimateOverlayDuration(speech, times);
                }),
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

        var ordinal = 0;
        for (var i = 0; i < index; i++)
        {
            if (items[i].TimeType == 0)
            {
                ordinal++;
            }
        }

        var current = plan.Classes.FirstOrDefault(c => c.Index == ordinal);
        var previous = plan.Classes.FirstOrDefault(c => c.Index == ordinal - 1);
        if (current == null || previous == null)
        {
            return false;
        }

        return current.SubjectId != Guid.Empty && current.SubjectId == previous.SubjectId;
    }
}
