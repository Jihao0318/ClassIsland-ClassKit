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
/// 请假页：上面是录入表单，下面是按周翻的一览表（只显示有请假的人）。
/// 表里格子只写「请假」，上午/下午只在删除确认里出现。
/// </summary>
[Group(SettingsGroupIds.Group)]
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

    /// <summary>0 = 本周，1 = 下一周。再往前翻没意义，再往后也不给。</summary>
    private int _weekOffset;

    public LeaveSettingsPage()
    {
        InitializeComponent();
        DataContext = this;
    }

    protected override void OnAttachedToVisualTree(Avalonia.VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        FromPicker.SelectedDate = DateTime.Today;
        ToPicker.SelectedDate = DateTime.Today;
        Store.Changed += OnStoreChanged;
        RefreshTable();
    }

    protected override void OnDetachedFromVisualTree(Avalonia.VisualTreeAttachmentEventArgs e)
    {
        Store.Changed -= OnStoreChanged;
        base.OnDetachedFromVisualTree(e);
    }

    private void OnStoreChanged(object? sender, EventArgs e) => Dispatcher.UIThread.Post(RefreshTable);

    private DateOnly Today() => DateOnly.FromDateTime(ExactTime.GetCurrentLocalDateTime());

    private static DateOnly MondayOf(DateOnly day) => day.AddDays(-(((int)day.DayOfWeek + 6) % 7));

    private void ButtonPrevWeek_OnClick(object? sender, RoutedEventArgs e)
    {
        if (_weekOffset > 0)
        {
            _weekOffset--;
            RefreshTable();
        }
    }

    private void ButtonNextWeek_OnClick(object? sender, RoutedEventArgs e)
    {
        if (_weekOffset < 1)
        {
            _weekOffset++;
            RefreshTable();
        }
    }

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

        var period = AmRadio.IsChecked == true
            ? LeavePeriod.Am
            : PmRadio.IsChecked == true ? LeavePeriod.Pm : LeavePeriod.Full;
        var reason = (ReasonBox.Text ?? "").Trim();

        var records = new List<LeaveRecord>();
        for (var day = from; day <= to; day = day.AddDays(1))
        {
            // 周末照常能请：课表里周六周日有课的班按天算。
            records.Add(new LeaveRecord { Name = name, Date = day, Period = period, Reason = reason });
        }

        if (!Store.MergeRange(from, to, records))
        {
            AddResultTextBlock.Text = "写不进去：条数超了，或者名字/原因太长。";
            return;
        }

        AddResultTextBlock.Text = $"已添加 {records.Count} 天：{name}（{PeriodName(period)}）。";
        NameBox.Text = "";
        ReasonBox.Text = "";

        // 新加的那几天可能不在当前翻到的这一周，跳过去让人看见结果。
        var thisMonday = MondayOf(Today());
        var targetMonday = MondayOf(from);
        _weekOffset = targetMonday > thisMonday ? 1 : 0;
        RefreshTable();
    }

    private void ButtonTestAnnounce_OnClick(object? sender, RoutedEventArgs e)
    {
        var provider = IAppHost.TryGetService<LeaveAnnounceState>()?.Provider;
        if (provider == null)
        {
            AnnounceResultTextBlock.Text = "提醒提供方还没就绪，稍后再试。";
            return;
        }

        provider.AnnounceTest();
        AnnounceResultTextBlock.Text = "已发出测试播报。";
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
            Content = $"{record.Name} 在 {record.Date:MM-dd}（{WeekdayName(record.Date.DayOfWeek)}）{PeriodName(record.Period)}的请假要删掉吗？",
            PrimaryButtonText = "删除",
            CloseButtonText = "取消",
            DefaultButton = ContentDialogButton.Close,
        };

        if (await dialog.ShowAsync() == ContentDialogResult.Primary)
        {
            Store.RemoveRecord(record.Name, record.Date);
        }
    }

    /// <summary>把这一周画成表：列是周一到周日，行是有请假的每个学生。</summary>
    private void RefreshTable()
    {
        var today = Today();
        var monday = MondayOf(today).AddDays(_weekOffset * 7);

        PrevWeekButton.IsEnabled = _weekOffset > 0;
        NextWeekButton.IsEnabled = _weekOffset < 1;

        WeekTagTextBlock.Text = _weekOffset == 0 ? "本周" : "下一周";
        WeekTagBorder.Background = AccentBrush(0.14);
        WeekTagTextBlock.Foreground = AccentBrush(1);
        WeekRangeTextBlock.Text = $"{monday.Month}月{monday.Day}日 – {monday.AddDays(6).Month}月{monday.AddDays(6).Day}日";

        LeaveGrid.Children.Clear();
        LeaveGrid.ColumnDefinitions.Clear();
        LeaveGrid.RowDefinitions.Clear();

        LeaveGrid.ColumnDefinitions.Add(new ColumnDefinition(new GridLength(140)));
        for (var i = 0; i < 7; i++)
        {
            LeaveGrid.ColumnDefinitions.Add(new ColumnDefinition(1, GridUnitType.Star));
        }

        var names = new SortedSet<string>(StringComparer.Ordinal);
        for (var i = 0; i < 7; i++)
        {
            foreach (var record in Store.ForDate(monday.AddDays(i)))
            {
                names.Add(record.Name);
            }
        }

        // 表头
        LeaveGrid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
        LeaveGrid.Children.Add(Place(new TextBlock
        {
            Text = "学生姓名",
            FontSize = 12.5,
            Opacity = 0.6,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(20, 0, 8, 0),
        }, 0, 0));

        for (var i = 0; i < 7; i++)
        {
            var date = monday.AddDays(i);
            LeaveGrid.Children.Add(Place(BuildHeaderCell(date, date == today), 0, i + 1));
        }

        // 数据行
        var row = 1;
        foreach (var name in names)
        {
            LeaveGrid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            LeaveGrid.Children.Add(Place(new TextBlock
            {
                Text = name,
                FontSize = 13.5,
                FontWeight = FontWeight.Medium,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(20, 0, 8, 0),
                TextTrimming = TextTrimming.CharacterEllipsis,
            }, row, 0));

            for (var i = 0; i < 7; i++)
            {
                var date = monday.AddDays(i);
                var record = Store.ForDate(date)
                    .FirstOrDefault(r => string.Equals(r.Name, name, StringComparison.Ordinal));
                LeaveGrid.Children.Add(Place(BuildCell(record, date == today), row, i + 1));
            }

            row++;
        }

        EmptyHintTextBlock.IsVisible = names.Count == 0;
    }

    private Control BuildHeaderCell(DateOnly date, bool isToday)
    {
        var weekday = new TextBlock
        {
            Text = WeekdayName(date.DayOfWeek),
            FontSize = 13,
            FontWeight = isToday ? FontWeight.Bold : FontWeight.Normal,
            HorizontalAlignment = HorizontalAlignment.Center,
        };

        var weekdays = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 4,
            HorizontalAlignment = HorizontalAlignment.Center,
            Children = { weekday },
        };

        if (isToday)
        {
            weekdays.Children.Add(new Border
            {
                Background = AccentBrush(1),
                CornerRadius = new CornerRadius(3),
                Padding = new Thickness(5, 0, 5, 1),
                VerticalAlignment = VerticalAlignment.Center,
                Child = new TextBlock
                {
                    Text = "今天",
                    FontSize = 10,
                    FontWeight = FontWeight.Bold,
                    Foreground = ThemeBrush("TextOnAccentFillColorPrimaryBrush", Colors.White),
                },
            });
        }

        var content = new StackPanel
        {
            Spacing = 2,
            Children =
            {
                weekdays,
                new TextBlock
                {
                    Text = $"{date.Month}/{date.Day}",
                    FontSize = 11.5,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    Foreground = isToday ? AccentBrush(1) : ThemeBrush("TextFillColorTertiaryBrush", Colors.Gray),
                    FontWeight = isToday ? FontWeight.Bold : FontWeight.Normal,
                },
            },
        };

        return new Border
        {
            Background = isToday ? AccentBrush(0.06) : Brushes.Transparent,
            Padding = new Thickness(4, 12, 4, 10),
            Child = content,
        };
    }

    private Control BuildCell(LeaveRecord? record, bool isToday)
    {
        var hasLeave = record != null;
        var cell = new Border
        {
            Height = 38,
            CornerRadius = new CornerRadius(7),
            Margin = new Thickness(4, 5, 4, 5),
            Background = hasLeave ? AccentBrush(0.10) : isToday ? AccentBrush(0.03) : Brushes.Transparent,
            BorderBrush = hasLeave ? AccentBrush(1) : Brushes.Transparent,
            BorderThickness = new Thickness(hasLeave ? 1.5 : 0),
            Child = new TextBlock
            {
                Text = hasLeave ? "请假" : "—",
                FontSize = 12.5,
                FontWeight = hasLeave ? FontWeight.SemiBold : FontWeight.Normal,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                Foreground = hasLeave ? AccentBrush(1) : ThemeBrush("TextFillColorTertiaryBrush", Colors.Gray),
            },
            Tag = record,
        };

        if (hasLeave)
        {
            cell.Cursor = new Cursor(StandardCursorType.Hand);
            cell.PointerPressed += OnCellPressed;
        }

        return cell;
    }

    private static Control Place(Control child, int row, int column)
    {
        Grid.SetRow(child, row);
        Grid.SetColumn(child, column);
        return child;
    }

    /// <summary>主题色，取不到就退回一个蓝色。</summary>
    private Color AccentColor() =>
        this.TryFindResource("SystemAccentColor", out var value) && value is Color color
            ? color
            : Color.FromRgb(0x00, 0x67, 0xC0);

    private IBrush AccentBrush(double opacity) => new SolidColorBrush(AccentColor(), opacity);

    private IBrush ThemeBrush(string key, Color fallback) =>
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
