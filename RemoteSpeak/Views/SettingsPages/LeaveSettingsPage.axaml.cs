using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using FluentAvalonia.UI.Controls;
using ClassIsland.Core.Abstractions.Controls;
using ClassIsland.Core.Abstractions.Services;
using ClassIsland.Core.Attributes;
using ClassIsland.Core.Enums.SettingsWindow;
using ClassIsland.Shared;
using RemoteSpeak.Models;
using RemoteSpeak.Services;

namespace RemoteSpeak.Views.SettingsPages;

/// <summary>
/// 请假页：按日期段添加、用一张周表看全周、设朗读。
/// 表是横的（一行一个学生、一格一天），因为一周七天并排看比一列日期好认。
/// </summary>
[SettingsPageInfo(
    "seewo.remotespeak.leave",
    "请假名单",
    "\uE716",
    "\uE716",
    SettingsPageCategory.External)]
public partial class LeaveSettingsPage : SettingsPageBase
{
    private LeaveStore Store => IAppHost.GetService<LeaveStore>();

    private IExactTimeService ExactTime => IAppHost.GetService<IExactTimeService>();

    public Settings Settings => IAppHost.GetService<Plugin>().Settings;

    public LeaveSettingsPage()
    {
        InitializeComponent();
        DataContext = this;
    }

    protected override void OnAttachedToVisualTree(Avalonia.VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        PeriodCombo.ItemsSource = new[] { "全天", "上午", "下午" };
        PeriodCombo.SelectedIndex = 0;
        FromPicker.SelectedDate = DateTime.Today;
        ToPicker.SelectedDate = DateTime.Today;
        Store.Changed += OnStoreChanged;
        RefreshWeek();
    }

    protected override void OnDetachedFromVisualTree(Avalonia.VisualTreeAttachmentEventArgs e)
    {
        Store.Changed -= OnStoreChanged;
        base.OnDetachedFromVisualTree(e);
    }

    private void OnStoreChanged(object? sender, EventArgs e) => Dispatcher.UIThread.Post(RefreshWeek);

    private void ButtonAddLeave_OnClick(object? sender, RoutedEventArgs e)
    {
        var name = (NameBox.Text ?? "").Trim();
        if (name.Length == 0)
        {
            AddResultTextBlock.Text = "先填学生姓名。";
            return;
        }

        if (FromPicker.SelectedDate == null || ToPicker.SelectedDate == null)
        {
            AddResultTextBlock.Text = "起止日期都要选。";
            return;
        }

        var from = DateOnly.FromDateTime(FromPicker.SelectedDate.Value);
        var to = DateOnly.FromDateTime(ToPicker.SelectedDate.Value);
        if (from > to)
        {
            AddResultTextBlock.Text = "开始日期不能晚于结束日期。";
            return;
        }

        if (to.DayNumber - from.DayNumber > LeaveStore.MaxRangeDays)
        {
            AddResultTextBlock.Text = $"一次最多 {LeaveStore.MaxRangeDays} 天。";
            return;
        }

        var period = PeriodCombo.SelectedIndex switch
        {
            1 => LeavePeriod.Am,
            2 => LeavePeriod.Pm,
            _ => LeavePeriod.Full,
        };
        var reason = (ReasonBox.Text ?? "").Trim();

        var records = new List<LeaveRecord>();
        for (var day = from; day <= to; day = day.AddDays(1))
        {
            // 周末不排请假：现实里没人给周六周日请假，排进去只会让岛上多一行没用的字。
            if (day.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday)
            {
                continue;
            }

            records.Add(new LeaveRecord { Name = name, Date = day, Period = period, Reason = reason });
        }

        if (records.Count == 0)
        {
            AddResultTextBlock.Text = "选的这段里只有周末。";
            return;
        }

        // MergeRange 保留这段里其他人的记录，只覆盖同一个人的同一天。
        if (!Store.MergeRange(from, to, records))
        {
            AddResultTextBlock.Text = "写不进去：条数超了，或者名字/原因太长。";
            return;
        }

        AddResultTextBlock.Text = $"已添加 {records.Count} 天：{name}（{PeriodName(period)}）。";
    }

    private async void OnCellPressed(object? sender, PointerPressedEventArgs e)
    {
        if (sender is not Border { Tag: LeaveRecord record })
        {
            return;
        }

        e.Handled = true;
        var dialog = new ContentDialog
        {
            Title = "删除请假",
            Content = $"{record.Name} 在 {record.Date:MM-dd}（{WeekdayName(record.Date.DayOfWeek)}）的请假要删掉吗？",
            PrimaryButtonText = "删除",
            CloseButtonText = "取消",
            DefaultButton = ContentDialogButton.Close,
        };

        if (await dialog.ShowAsync() == ContentDialogResult.Primary)
        {
            Store.RemoveRecord(record.Name, record.Date);
        }
    }

    private async void ButtonTestAnnounce_OnClick(object? sender, RoutedEventArgs e)
    {
        var now = ExactTime.GetCurrentLocalDateTime();
        var text = LeaveStore.BuildAnnounce(Store.Today(now, Settings.Leave.NoonBoundaryHour));
        if (text.Length == 0)
        {
            text = "今天没有人请假。";
        }

        var provider = IAppHost.TryGetService<SpeakState>()?.Provider;
        if (provider == null)
        {
            AnnounceResultTextBlock.Text = "提醒提供方还没就绪，稍后再试。";
            return;
        }

        AnnounceResultTextBlock.Text = "已发出，正在念…";
        try
        {
            await provider.SpeakAsync(text, Settings.Leave.AnnounceTimes, SpeakOptions.Default);
            AnnounceResultTextBlock.Text = "已发出测试播报。";
        }
        catch (Exception ex)
        {
            AnnounceResultTextBlock.Text = $"发不出去：{ex.Message}";
        }
    }

    /// <summary>把这一周画成表：列是周一到周日，行是有请假的每个学生。</summary>
    private void RefreshWeek()
    {
        var today = DateOnly.FromDateTime(ExactTime.GetCurrentLocalDateTime());
        var monday = today.AddDays(-(((int)today.DayOfWeek + 6) % 7));

        WeekGrid.Children.Clear();
        WeekGrid.ColumnDefinitions.Clear();
        WeekGrid.RowDefinitions.Clear();

        WeekGrid.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Auto));
        for (var i = 0; i < 7; i++)
        {
            WeekGrid.ColumnDefinitions.Add(new ColumnDefinition(1, GridUnitType.Star));
        }

        var names = new SortedSet<string>(StringComparer.Ordinal);
        for (var i = 0; i < 7; i++)
        {
            foreach (var record in Store.ForDate(monday.AddDays(i)))
            {
                names.Add(record.Name);
            }
        }

        WeekGrid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
        for (var i = 0; i < 7; i++)
        {
            var date = monday.AddDays(i);
            WeekGrid.Children.Add(Place(new TextBlock
            {
                Text = i == 0 ? $"周一 {date:MM-dd}" : $"{WeekdayName(date.DayOfWeek)} {date:MM-dd}",
                FontSize = 11,
                HorizontalAlignment = HorizontalAlignment.Center,
                FontWeight = date == today ? FontWeight.SemiBold : FontWeight.Normal,
                Opacity = date == today ? 1 : 0.65,
                Margin = new Thickness(0, 0, 0, 6),
            }, 0, i + 1));
        }

        var row = 1;
        foreach (var name in names)
        {
            WeekGrid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            WeekGrid.Children.Add(Place(new TextBlock
            {
                Text = name,
                FontSize = 12,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 10, 4),
            }, row, 0));

            for (var i = 0; i < 7; i++)
            {
                var date = monday.AddDays(i);
                var record = Store.ForDate(date).FirstOrDefault(r => string.Equals(r.Name, name, StringComparison.Ordinal));
                WeekGrid.Children.Add(Place(record == null ? EmptyCell() : LeaveCell(record), row, i + 1));
            }

            row++;
        }

        WeekEmptyText.IsVisible = names.Count == 0;
    }

    private static Control Place(Control child, int row, int column)
    {
        Grid.SetRow(child, row);
        Grid.SetColumn(child, column);
        return child;
    }

    private static Control EmptyCell() => new TextBlock
    {
        Text = "—",
        FontSize = 11,
        Opacity = 0.25,
        HorizontalAlignment = HorizontalAlignment.Center,
        VerticalAlignment = VerticalAlignment.Center,
        Margin = new Thickness(0, 0, 0, 4),
    };

    private Control LeaveCell(LeaveRecord record)
    {
        var cell = new Border
        {
            Child = new TextBlock
            {
                Text = PeriodName(record.Period),
                FontSize = 11,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
            },
            Background = FindBrush("CardBackgroundFillColorDefaultBrush", Colors.Transparent),
            BorderBrush = FindBrush("AccentFillColorDefaultBrush", Color.FromRgb(0x5B, 0x8D, 0xEF)),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(4),
            Margin = new Thickness(2, 0, 2, 4),
            Padding = new Thickness(4, 2),
            Tag = record,
            Cursor = new Cursor(StandardCursorType.Hand),
        };

        cell.PointerPressed += OnCellPressed;
        return cell;
    }

    private IBrush FindBrush(string key, Color fallback) =>
        this.TryFindResource(key, out var value) && value is IBrush brush
            ? brush
            : new SolidColorBrush(fallback);

    private static string PeriodName(LeavePeriod period) => period switch
    {
        LeavePeriod.Am => "上午",
        LeavePeriod.Pm => "下午",
        _ => "全天",
    };

    private static string WeekdayName(DayOfWeek day) => day switch
    {
        DayOfWeek.Monday => "周一",
        DayOfWeek.Tuesday => "周二",
        DayOfWeek.Wednesday => "周三",
        DayOfWeek.Thursday => "周四",
        DayOfWeek.Friday => "周五",
        DayOfWeek.Saturday => "周六",
        _ => "周日",
    };
}
