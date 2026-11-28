using ClassIsland.Core.Abstractions.Services;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using RemoteSpeak.Models;

namespace RemoteSpeak.Services;

/// <summary>
/// 每天第一次上课时念一遍今天的请假名单。开关在请假页，默认关。
/// 只念一次：当天已经念过就不再念，第二节课、第三节课都跳过。
/// </summary>
public sealed class LeaveAnnouncer : IHostedService
{
    private readonly ILessonsService _lessons;
    private readonly LeaveStore _store;
    private readonly Settings _settings;
    private readonly SpeakState _state;
    private readonly IExactTimeService _exactTime;
    private readonly ILogger<LeaveAnnouncer> _logger;

    private DateOnly? _announcedDate;

    public LeaveAnnouncer(
        ILessonsService lessons,
        LeaveStore store,
        Settings settings,
        SpeakState state,
        IExactTimeService exactTime,
        ILogger<LeaveAnnouncer> logger)
    {
        _lessons = lessons;
        _store = store;
        _settings = settings;
        _state = state;
        _exactTime = exactTime;
        _logger = logger;
    }

    public Task StartAsync(CancellationToken cancellationToken)
    {
        _lessons.OnClass += OnClass;
        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken cancellationToken)
    {
        _lessons.OnClass -= OnClass;
        return Task.CompletedTask;
    }

    private void OnClass(object? sender, EventArgs e)
    {
        try
        {
            if (!_settings.Leave.AnnounceEnabled)
            {
                return;
            }

            var now = _exactTime.GetCurrentLocalDateTime();
            var today = DateOnly.FromDateTime(now);
            if (_announcedDate == today)
            {
                return;
            }

            var text = LeaveStore.BuildAnnounce(_store.Today(now, _settings.Leave.NoonBoundaryHour));
            if (text.Length == 0)
            {
                return;
            }

            var provider = _state.Provider;
            if (provider == null)
            {
                return;
            }

            // 先记再念：念失败也不该在同一天反复重试，否则每节课都来一次。
            _announcedDate = today;
            _ = provider.SpeakAsync(text, _settings.Leave.AnnounceTimes, SpeakOptions.Default);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "朗读请假名单失败");
        }
    }
}
