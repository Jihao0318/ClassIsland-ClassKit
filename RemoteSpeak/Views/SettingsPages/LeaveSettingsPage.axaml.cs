using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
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
/// 请假页：上面是「发送请假请求」四步表单，下面是按周翻的一览表。
/// 配色照设计稿写死（#0067C0 + 白卡片），不跟随宿主主题。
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
    private static readonly Color AccentColorValue = Color.Parse("#0067C0");
    private static readonly IBrush AccentBrushValue = new SolidColorBrush(AccentColorValue);
    private static readonly IBrush AccentTintBrush = new SolidColorBrush(AccentColorValue, 0.07);
    private static readonly IBrush WhiteBrush = new SolidColorBrush(Colors.White);
    private static readonly IBrush TextPrimaryBrush = new SolidColorBrush(Color.Parse("#1A1A1A"));
    private static readonly IBrush TextSecondaryBrush = new SolidColorBrush(Color.Parse("#5D5D5D"));
    private static readonly IBrush TextMutedBrush = new SolidColorBrush(Color.Parse("#9CA3AF"));
    private static readonly IBrush BorderHairlineBrush = new SolidColorBrush(Colors.Black, 0.065);
    private static readonly IBrush BorderStrongBrush = new SolidColorBrush(Colors.Black, 0.12);

    private LeaveStore Store => IAppHost.GetService<LeaveStore>();

    private IExactTimeService ExactTime => IAppHost.GetService<IExactTimeService>();

    public Settings Settings => IAppHost.GetService<Plugin>().Settings;

    private int _formWeekOffset;

    /// <summary>选中了哪几天：0 = 周一 …… 6 = 周日。</summary>
    private readonly HashSet<int> _selectedDays = [];

    private LeavePeriod _selectedPeriod = LeavePeriod.Full;

    private string _selectedReason = LeaveReasons.Sick;

    private int _tableWeekOffset;

    private readonly record struct PeriodOption(LeavePeriod Period, string Title, string Description);

    private readonly record struct ReasonOption(string Reason, string Title, string Description);

    private static readonly PeriodOption[] PeriodOptions =
    [
        new(LeavePeriod.Full, "全天", "全天课程缺勤"),
        new(LeavePeriod.Am, "上午", "仅上午时段请假"),
        new(LeavePeriod.Pm, "下午", "仅下午时段请假"),
    ];

    private static readonly ReasonOption[] ReasonOptions =
    [
        new(LeaveReasons.Sick, "病假", "朗读时念「因病请假」"),
        new(LeaveReasons.Personal, "事假", "朗读时念「因事请假」"),
    ];

    public LeaveSettingsPage()
    {
        InitializeComponent();
        DataContext = this;
    }

    protected override void OnAttachedToVisualTree(Avalonia.VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        _selectedDays.Add(DayIndex(Today()));
        Store.Changed += OnStoreChanged;
        RefreshWeekSegment();
        BuildWeekdayCards();
        BuildPeriodCards();
        BuildReasonCards();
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

    private static int DayIndex(DateOnly day) => ((int)day.DayOfWeek + 6) % 7;

    private DateOnly FormMonday() => MondayOf(Today()).AddDays(_formWeekOffset * 7);

    // ---------- 表单 ----------

    private void WeekToggle_OnClick(object? sender, RoutedEventArgs e)
    {
        // 两个按钮始终有一个被选中：点已选中的那个不会变成「都不选」。
        _formWeekOffset = NextWeekToggle.IsChecked == true ? 1 : 0;
        RefreshWeekSegment();
        BuildWeekdayCards();
    }

    private void RefreshWeekSegment()
    {
        ThisWeekToggle.IsChecked = _formWeekOffset == 0;
        NextWeekToggle.IsChecked = _formWeekOffset == 1;
        StyleSegmentButton(ThisWeekToggle, _formWeekOffset == 0);
        StyleSegmentButton(NextWeekToggle, _formWeekOffset == 1);
    }

    private static void StyleSegmentButton(ToggleButton button, bool active)
    {
        button.Background = active ? WhiteBrush : Brushes.Transparent;
        button.Foreground = active ? AccentBrushValue : TextSecondaryBrush;
        button.FontWeight = active ? FontWeight.SemiBold : FontWeight.Medium;
        button.FontSize = 13.5;
    }

    private void BuildWeekdayCards()
    {
        var monday = FormMonday();
        var today = Today();

        WeekdayGrid.Children.Clear();
        WeekdayGrid.ColumnDefinitions.Clear();
        for (var i = 0; i < 7; i++)
        {
            WeekdayGrid.ColumnDefinitions.Add(new ColumnDefinition(1, GridUnitType.Star));
        }

        for (var i = 0; i < 7; i++)
        {
            var date = monday.AddDays(i);
            var selected = _selectedDays.Contains(i);

            var stack = new StackPanel
            {
                Spacing = 4,
                HorizontalAlignment = HorizontalAlignment.Center,
                Children =
                {
                    new TextBlock
                    {
                        Text = $"礼拜{WeekdayChar(i)}",
                        FontSize = 13.5,
                        FontWeight = FontWeight.SemiBold,
                        HorizontalAlignment = HorizontalAlignment.Center,
                        Foreground = selected ? AccentBrushValue : TextPrimaryBrush,
                    },
                    new TextBlock
                    {
                        Text = $"{date.Month}/{date.Day}",
                        FontSize = 12,
                        HorizontalAlignment = HorizontalAlignment.Center,
                        Foreground = selected ? AccentBrushValue : TextMutedBrush,
                    },
                },
            };

            if (date == today)
            {
                stack.Children.Add(new Border
                {
                    Background = AccentBrushValue,
                    CornerRadius = new CornerRadius(4),
                    Padding = new Thickness(5, 0, 5, 1),
                    HorizontalAlignment = HorizontalAlignment.Center,
                    Child = new TextBlock
                    {
                        Text = "今天",
                        FontSize = 10,
                        FontWeight = FontWeight.Bold,
                        Foreground = WhiteBrush,
                    },
                });
            }

            var card = new Border
            {
                Child = stack,
                Background = selected ? AccentTintBrush : WhiteBrush,
                BorderBrush = selected ? AccentBrushValue : BorderHairlineBrush,
                BorderThickness = new Thickness(1.5),
                CornerRadius = new CornerRadius(9),
                Padding = new Thickness(6, 11),
                Cursor = new Cursor(StandardCursorType.Hand),
                Tag = i,
            };
            card.PointerPressed += OnWeekdayPressed;

            Grid.SetColumn(card, i);
            WeekdayGrid.Children.Add(card);
        }

        // 卡片之间留 8px 的缝，跟设计稿的 grid gap 一致。
        WeekdayGrid.ColumnSpacing = 8;
        UpdateDatePreview();
    }

    private void OnWeekdayPressed(object? sender, PointerPressedEventArgs e)
    {
        if (sender is not Border { Tag: int index })
        {
            return;
        }

        e.Handled = true;
        if (!_selectedDays.Add(index))
        {
            _selectedDays.Remove(index);
        }

        BuildWeekdayCards();
    }

    private void UpdateDatePreview()
    {
        if (_selectedDays.Count == 0)
        {
            DatePreviewTextBlock.Text = "点下面的卡片选日期，可以一次选好几天";
            return;
        }

        var monday = FormMonday();
        var days = _selectedDays.OrderBy(i => i).Select(i => monday.AddDays(i)).ToList();
        DatePreviewTextBlock.Text = days.Count == 1
            ? $"已选 {days[0].Month}月{days[0].Day}日"
            : $"已选 {days.Count} 天：{string.Join("、", days.Select(d => $"{d.Month}/{d.Day}"))}";
    }

    private void BuildPeriodCards()
    {
        PeriodGrid.Children.Clear();
        for (var i = 0; i < PeriodOptions.Length; i++)
        {
            var option = PeriodOptions[i];
            var card = BuildChoiceCard(option.Title, option.Description, _selectedPeriod == option.Period);
            card.Tag = option.Period;
            card.PointerPressed += OnPeriodPressed;

            Grid.SetColumn(card, i);
            PeriodGrid.Children.Add(card);
        }
    }

    private void OnPeriodPressed(object? sender, PointerPressedEventArgs e)
    {
        if (sender is not Border { Tag: LeavePeriod period })
        {
            return;
        }

        e.Handled = true;
        _selectedPeriod = period;
        BuildPeriodCards();
    }

    private void BuildReasonCards()
    {
        ReasonGrid.Children.Clear();
        for (var i = 0; i < ReasonOptions.Length; i++)
        {
            var option = ReasonOptions[i];
            var card = BuildChoiceCard(option.Title, option.Description, _selectedReason == option.Reason);
            card.Tag = option.Reason;
            card.PointerPressed += OnReasonPressed;

            Grid.SetColumn(card, i);
            ReasonGrid.Children.Add(card);
        }
    }

    private void OnReasonPressed(object? sender, PointerPressedEventArgs e)
    {
        if (sender is not Border { Tag: string reason })
        {
            return;
        }

        e.Handled = true;
        _selectedReason = reason;
        BuildReasonCards();
    }

    /// <summary>时段和原因共用的一种「卡片按钮」：标题 + 说明，选中时主题色描边。</summary>
    private static Border BuildChoiceCard(string title, string description, bool selected)
    {
        var stack = new StackPanel
        {
            Spacing = 4,
            HorizontalAlignment = HorizontalAlignment.Center,
            Children =
            {
                new TextBlock
                {
                    Text = title,
                    FontSize = 14.5,
                    FontWeight = FontWeight.SemiBold,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    Foreground = selected ? AccentBrushValue : TextPrimaryBrush,
                },
                new TextBlock
                {
                    Text = description,
                    FontSize = 11.5,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    Foreground = TextMutedBrush,
                },
            },
        };

        return new Border
        {
            Child = stack,
            Background = selected ? AccentTintBrush : WhiteBrush,
            BorderBrush = selected ? AccentBrushValue : BorderHairlineBrush,
            BorderThickness = new Thickness(1.5),
            CornerRadius = new CornerRadius(9),
            Padding = new Thickness(12, 13),
            Cursor = new Cursor(StandardCursorType.Hand),
        };
    }

    private void ButtonAddLeave_OnClick(object? sender, RoutedEventArgs e)
    {
        var names = (NameBox.Text ?? "")
            .Split([',', '，', '、', ' ', '\t', ';', '；'], StringSplitOptions.RemoveEmptyEntries)
            .Select(n => n.Trim())
            .Where(n => n.Length > 0)
            .Distinct(StringComparer.Ordinal)
            .ToList();

        if (names.Count == 0)
        {
            AddResultTextBlock.Text = "请先输入至少一位请假学生的姓名。";
            return;
        }

        if (_selectedDays.Count == 0)
        {
            AddResultTextBlock.Text = "请至少选一天。";
            return;
        }

        var monday = FormMonday();
        var days = _selectedDays.OrderBy(i => i).Select(i => monday.AddDays(i)).ToList();
        var records = days
            .SelectMany(day => names.Select(name => new LeaveRecord
            {
                Name = name,
                Date = day,
                Period = _selectedPeriod,
                Reason = _selectedReason,
            }))
            .ToList();

        if (!Store.MergeRange(days[0], days[^1], records))
        {
            AddResultTextBlock.Text = "写不进去：名字太长或一次条数超了。";
            return;
        }

        AddResultTextBlock.Text =
            $"已写入 {names.Count} 人 × {days.Count} 天 = {records.Count} 条（{PeriodName(_selectedPeriod)} · {LeaveReasons.ToLabel(_selectedReason)}）。";

        NameBox.Text = "";
        _tableWeekOffset = _formWeekOffset;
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

    // ---------- 一览表 ----------

    private void ButtonPrevWeek_OnClick(object? sender, RoutedEventArgs e)
    {
        if (_tableWeekOffset > 0)
        {
            _tableWeekOffset--;
            RefreshTable();
        }
    }

    private void ButtonNextWeek_OnClick(object? sender, RoutedEventArgs e)
    {
        if (_tableWeekOffset < 1)
        {
            _tableWeekOffset++;
            RefreshTable();
        }
    }

    private async void OnCellPressed(object? sender, PointerPressedEventArgs e)
    {
        if (sender is not Border { Tag: LeaveRecord record })
        {
            return;
        }

        e.Handled = true;
        var reason = LeaveReasons.ToLabel(record.Reason);
        var detail = reason.Length > 0 ? $"（{PeriodName(record.Period)} · {reason}）" : $"（{PeriodName(record.Period)}）";
        var dialog = new ContentDialog
        {
            Title = "删除请假",
            Content = $"{record.Name} 在 {record.Date:MM-dd}（{WeekdayName(record.Date.DayOfWeek)}）{detail}的请假要删掉吗？",
            PrimaryButtonText = "删除",
            CloseButtonText = "取消",
            DefaultButton = ContentDialogButton.Close,
        };

        if (await dialog.ShowAsync() == ContentDialogResult.Primary)
        {
            Store.RemoveRecord(record.Name, record.Date);
        }
    }

    private void RefreshTable()
    {
        var today = Today();
        var monday = MondayOf(today).AddDays(_tableWeekOffset * 7);

        PrevWeekButton.IsEnabled = _tableWeekOffset > 0;
        NextWeekButton.IsEnabled = _tableWeekOffset < 1;

        WeekTagTextBlock.Text = _tableWeekOffset == 0 ? "本周" : "下一周";
        WeekRangeTextBlock.Text = $"{monday.Month}月{monday.Day}日 – {monday.AddDays(6).Month}月{monday.AddDays(6).Day}日";

        LeaveGrid.Children.Clear();
        LeaveGrid.ColumnDefinitions.Clear();
        LeaveGrid.RowDefinitions.Clear();

        LeaveGrid.ColumnDefinitions.Add(new ColumnDefinition(new GridLength(164)));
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

        LeaveGrid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
        LeaveGrid.Children.Add(Place(new TextBlock
        {
            Text = "学生姓名",
            FontSize = 13.5,
            Foreground = TextSecondaryBrush,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 8, 0),
        }, 0, 0));

        for (var i = 0; i < 7; i++)
        {
            var date = monday.AddDays(i);
            LeaveGrid.Children.Add(Place(BuildHeaderCell(date, date == today), 0, i + 1));
        }

        var row = 1;
        foreach (var name in names)
        {
            LeaveGrid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            LeaveGrid.Children.Add(Place(new TextBlock
            {
                Text = name,
                FontSize = 14,
                FontWeight = FontWeight.Medium,
                Foreground = TextPrimaryBrush,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 8, 0),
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
        var weekdays = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 5,
            HorizontalAlignment = HorizontalAlignment.Center,
            Children =
            {
                new TextBlock
                {
                    Text = WeekdayName(date.DayOfWeek),
                    FontSize = 13.5,
                    FontWeight = isToday ? FontWeight.Bold : FontWeight.Normal,
                    Foreground = isToday ? AccentBrushValue : TextPrimaryBrush,
                },
            },
        };

        if (isToday)
        {
            weekdays.Children.Add(new Border
            {
                Background = AccentBrushValue,
                CornerRadius = new CornerRadius(4),
                Padding = new Thickness(5, 0, 5, 1),
                VerticalAlignment = VerticalAlignment.Center,
                Child = new TextBlock
                {
                    Text = "今天",
                    FontSize = 10,
                    FontWeight = FontWeight.Bold,
                    Foreground = WhiteBrush,
                },
            });
        }

        return new Border
        {
            Background = isToday ? AccentTintBrush : new SolidColorBrush(Color.Parse("#FAFAFA")),
            Padding = new Thickness(4, 14, 4, 12),
            BorderBrush = BorderHairlineBrush,
            BorderThickness = new Thickness(0, 0, 0, 1),
            Child = new StackPanel
            {
                Spacing = 3,
                Children =
                {
                    weekdays,
                    new TextBlock
                    {
                        Text = $"{date.Month}/{date.Day}",
                        FontSize = 12,
                        HorizontalAlignment = HorizontalAlignment.Center,
                        Foreground = isToday ? AccentBrushValue : TextMutedBrush,
                        FontWeight = isToday ? FontWeight.Bold : FontWeight.Normal,
                    },
                },
            },
        };
    }

    private Control BuildCell(LeaveRecord? record, bool isToday)
    {
        var hasLeave = record != null;
        var cell = new Border
        {
            Height = 40,
            CornerRadius = new CornerRadius(7),
            Margin = new Thickness(4, 5, 4, 5),
            Background = hasLeave ? AccentTintBrush : isToday ? new SolidColorBrush(AccentColorValue, 0.018) : Brushes.Transparent,
            BorderBrush = hasLeave ? AccentBrushValue : Brushes.Transparent,
            BorderThickness = new Thickness(hasLeave ? 1.5 : 0),
            Child = new TextBlock
            {
                Text = hasLeave ? "请假" : "—",
                FontSize = 13,
                FontWeight = hasLeave ? FontWeight.SemiBold : FontWeight.Normal,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                Foreground = hasLeave ? AccentBrushValue : TextMutedBrush,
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

    private static string WeekdayChar(int index) => index switch
    {
        0 => "一",
        1 => "二",
        2 => "三",
        3 => "四",
        4 => "五",
        5 => "六",
        _ => "日",
    };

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
