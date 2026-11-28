using System.ComponentModel;
using Avalonia.Threading;
using ClassIsland.Core.Abstractions.Controls;
using ClassIsland.Core.Abstractions.Services;
using ClassIsland.Core.Attributes;
using ClassIsland.Shared;
using ClassIsland.Shared.Enums;
using RemoteSpeak.Models;
using RemoteSpeak.Services;

namespace RemoteSpeak.Views.Components;

/// <summary>
/// 岛上那一行「请假：张三、李四」。文案来自请假页的全局设置，
/// 数据来自 LeaveStore（HTTP 或设置页写的）。一分钟刷一次，跨过上午/下午分界时自动更新。
/// </summary>
[ComponentInfo(
    "7E0C1B52-0B7E-4A3C-9F1D-2A6D6C1E5B31",
    "请假名单",
    "\uE716",
    "显示今天谁请假，文案和名单在插件的请假名单页里设置")]
public partial class LeaveComponent : ComponentBase
{
    private LeaveStore? _store;
    private IExactTimeService? _exactTime;
    private ILessonsService? _lessons;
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
        _lessons = IAppHost.TryGetService<ILessonsService>();
        _leaveSettings = IAppHost.TryGetService<Settings>()?.Leave;

        if (_store != null)
        {
            _store.Changed += OnStoreChanged;
        }

        if (_leaveSettings != null)
        {
            _leaveSettings.PropertyChanged += OnSettingsChanged;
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
        if (_store == null || _leaveSettings == null)
        {
            Line.Text = "";
            return;
        }

        var now = _exactTime?.GetCurrentLocalDateTime() ?? DateTime.Now;
        var today = _store.Today(now, _leaveSettings.NoonBoundaryHour);
        var options = new LeaveLineOptions(
            _leaveSettings.Prefix,
            _leaveSettings.ShowReason,
            _leaveSettings.MaxNames,
            _leaveSettings.AllClearText);

        Line.Text = IsFullWindow()
            ? LeaveStore.FormatLine(today, options)
            : LeaveStore.FormatCompact(today, options);
    }

    /// <summary>
    /// 只在上课前那几分钟完整显示名单，上课之后（以及课间的其余时间）压成姓氏。
    /// 课表取不到就一律完整显示——宁可占地方，也别把信息藏起来。
    /// </summary>
    private bool IsFullWindow()
    {
        if (_lessons == null || _leaveSettings == null)
        {
            return true;
        }

        var inClass = _lessons.CurrentState == TimeState.OnClass;
        var now = _exactTime?.GetCurrentLocalDateTime() ?? DateTime.Now;
        // StartTime 是当天的时间点（TimeSpan），不是 DateTime。
        var sinceStart = inClass
            ? now.TimeOfDay - _lessons.CurrentTimeLayoutItem.StartTime
            : TimeSpan.Zero;

        return LeaveDisplayPolicy.IsFullWindow(
            inClass,
            _lessons.OnClassLeftTime,
            sinceStart,
            _leaveSettings.FullBeforeClassMinutes);
    }
}
