using System.ComponentModel;
using Avalonia.Threading;
using ClassIsland.Core.Abstractions.Controls;
using ClassIsland.Core.Abstractions.Services;
using ClassIsland.Core.Attributes;
using ClassIsland.Shared;
using RemoteSpeak.Models;
using RemoteSpeak.Services;

namespace RemoteSpeak.Views.Components;

/// <summary>
/// 岛上那一行「请假：张三、李四」。数据来自 LeaveStore（HTTP 或设置页写的），
/// 到点跨过上午/下午分界时也要自己换一次，所以除了数据变化还挂了个一分钟的定时器。
/// </summary>
[ComponentInfo(
    "7E0C1B52-0B7E-4A3C-9F1D-2A6D6C1E5B31",
    "请假名单",
    "\uE716",
    "显示今天谁请假，名单可以通过 HTTP 或插件设置页维护")]
public partial class LeaveComponent : ComponentBase<LeaveComponentSettings>
{
    private LeaveStore? _store;
    private IExactTimeService? _exactTime;
    private LeaveSettings? _leaveSettings;
    private DispatcherTimer? _timer;

    public LeaveComponent()
    {
        InitializeComponent();
    }

    protected override void OnAttachedToVisualTree(Avalonia.VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);

        _store = IAppHost.TryGetService<LeaveStore>();
        _exactTime = IAppHost.TryGetService<IExactTimeService>();
        _leaveSettings = IAppHost.TryGetService<Settings>()?.Leave;

        if (_store != null)
        {
            _store.Changed += OnStoreChanged;
        }

        if (_leaveSettings != null)
        {
            _leaveSettings.PropertyChanged += OnSettingsChanged;
        }

        if (Settings != null)
        {
            Settings.PropertyChanged += OnSettingsChanged;
        }

        // 数据不变、时间在走：12:00 一过，上午请假的人就该从岛上消失。
        _timer = new DispatcherTimer { Interval = TimeSpan.FromMinutes(1) };
        _timer.Tick += OnTimerTick;
        _timer.Start();

        Refresh();
    }

    protected override void OnDetachedFromVisualTree(Avalonia.VisualTreeAttachmentEventArgs e)
    {
        if (_store != null)
        {
            _store.Changed -= OnStoreChanged;
        }

        if (_leaveSettings != null)
        {
            _leaveSettings.PropertyChanged -= OnSettingsChanged;
        }

        if (Settings != null)
        {
            Settings.PropertyChanged -= OnSettingsChanged;
        }

        if (_timer != null)
        {
            _timer.Stop();
            _timer.Tick -= OnTimerTick;
            _timer = null;
        }

        base.OnDetachedFromVisualTree(e);
    }

    private void OnStoreChanged(object? sender, EventArgs e) => Dispatcher.UIThread.Post(Refresh);

    private void OnSettingsChanged(object? sender, PropertyChangedEventArgs e) => Refresh();

    private void OnTimerTick(object? sender, EventArgs e) => Refresh();

    private void Refresh()
    {
        if (_store == null)
        {
            Line.Text = "";
            return;
        }

        var now = _exactTime?.GetCurrentLocalDateTime() ?? DateTime.Now;
        var noon = _leaveSettings?.NoonBoundaryHour ?? 12;
        var today = _store.Today(now, noon);
        var options = Settings == null
            ? new LeaveLineOptions()
            : new LeaveLineOptions(Settings.Prefix, Settings.ShowReason, Settings.MaxNames, Settings.AllClearText ?? "");
        Line.Text = LeaveStore.FormatLine(today, options);
    }
}
