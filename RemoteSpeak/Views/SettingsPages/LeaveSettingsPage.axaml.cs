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
/// 请假页：上面是「发送请假请求」三步表单，下面是按周翻的一览表。
/// 表单的礼拜几可以多选——一次把整周发完，不用一天一天点。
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

    /// <summary>表单里选的周：0 = 本周，1 = 下一周。</summary>
    private int _formWeekOffset;

    /// <summary>表单里选中的礼拜几：0 = 周一 …… 6 = 周日。可以一次选好几天。</summary>
    private readonly HashSet<int> _selectedDays = [];

    private LeavePeriod _selectedPeriod = LeavePeriod.Full;

    /// <summary>一览表翻到的周：0 = 本周，1 = 下一周。</summary>
    private int _tableWeekOffset;

    private readonly record struct PeriodOption(LeavePeriod Period, string Title, string Description);

    private static readonly PeriodOption[] PeriodOptions =
    [
        new(LeavePeriod.Full, "全天", "全天课程缺勤"),
        new(LeavePeriod.Am, "上午", "仅上午时段请假"),
        new(LeavePeriod.Pm, "下午", "仅下午时段请假"),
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

        // 发送按钮做成主题色实心：不依赖 FluentAvalonia 的样式键，着色跟着宿主主题走。
        SubmitButton.Background = AccentBrush(1);
        SubmitButton.Foreground = ThemeBrush("TextOnAccentFillColorPrimaryBrush", Colors.White);

        Store.Changed += OnStoreChanged;
        BuildWeekdayCards();
        BuildPeriodCards();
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

    // ---------- 表单：周次 / 礼拜几 / 时段 ----------

    private void WeekToggle_OnClick(object? sender, RoutedEventArgs e)
    {
        // 两个按钮始终有一个被选中：点已选中的那个不会变成「都不选」。
        _formWeekOffset = NextWeekToggle.IsChecked == true ? 1 : 0;
        ThisWeekToggle.IsChecked = _formWeekOffset == 0;
        NextWeekToggle.IsChecked = _formWeekOffset == 1;
        BuildWeekdayCards();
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
                Spacing = 1,
                HorizontalAlignment = HorizontalAlignment.Center,
                Children =
                {
                    new TextBlock
                    {
                        Text = $"礼拜{WeekdayChar(i)}",
                        FontSize = 12.5,
                        FontWeight = FontWeight.SemiBold,
                        HorizontalAlignment = HorizontalAlignment.Center,
                        Foreground = selected ? AccentBrush(1) : ThemeBrush("TextFillColorPrimaryBrush", Colors.Black),
                    },
                    new TextBlock
                    {
                        Text = $"{date.Month}/{date.Day}",
                        FontSize = 11,
                        HorizontalAlignment = HorizontalAlignment.Center,
                        Foreground = selected ? AccentBrush(1) : ThemeBrush("TextFillColorTertiaryBrush", Colors.Gray),
                    },
                },
            };

            if (date == today)
            {
                stack.Children.Add(new Border
                {
                    Background = AccentBrush(1),
                    CornerRadius = new CornerRadius(3),
                    Padding = new Thickness(4, 0, 4, 1),
                    HorizontalAlignment = HorizontalAlignment.Center,
                    Child = new TextBlock
                    {
                        Text = "今天",
                        FontSize = 9.5,
                        FontWeight = FontWeight.Bold,
                        Foreground = ThemeBrush("TextOnAccentFillColorPrimaryBrush", Colors.White),
                    },
                });
            }

            var card = new Border
            {
                Child = stack,
                Background = selected ? AccentBrush(0.10) : Brushes.Transparent,
                BorderBrush = selected ? AccentBrush(1) : ThemeBrush("ControlStrokeColorDefaultBrush", Colors.Gray),
                BorderThickness = new Thickness(1.5),
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(4, 8),
                Margin = new Thickness(3),
                Cursor = new Cursor(StandardCursorType.Hand),
                Tag = i,
            };
            card.PointerPressed += OnWeekdayPressed;

            Grid.SetColumn(card, i);
            WeekdayGrid.Children.Add(card);
        }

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
            var selected = _selectedPeriod == option.Period;

            var stack = new StackPanel
            {
                Spacing = 2,
                HorizontalAlignment = HorizontalAlignment.Center,
                Children =
                {
                    new TextBlock
                    {
                        Text = option.Title,
                        FontSize = 14,
                        FontWeight = FontWeight.SemiBold,
                        HorizontalAlignment = HorizontalAlignment.Center,
                        Foreground = selected ? AccentBrush(1) : ThemeBrush("TextFillColorPrimaryBrush", Colors.Black),
                    },
                    new TextBlock
                    {
                        Text = option.Description,
                        FontSize = 11,
                        HorizontalAlignment = HorizontalAlignment.Center,
                        Foreground = ThemeBrush("TextFillColorTertiaryBrush", Colors.Gray),
                    },
                },
            };

            var card = new Border
            {
                Child = stack,
                Background = selected ? AccentBrush(0.10) : Brushes.Transparent,
                BorderBrush = selected ? AccentBrush(1) : ThemeBrush("ControlStrokeColorDefaultBrush", Colors.Gray),
                BorderThickness = new Thickness(1.5),
                CornerRadius = new CornerRadius(9),
                Padding = new Thickness(10, 12),
                Cursor = new Cursor(StandardCursorType.Hand),
                Tag = option.Period,
            };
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
            }))
            .ToList();

        if (!Store.MergeRange(days[0], days[^1], records))
        {
            AddResultTextBlock.Text = "写不进去：名字太长或一次条数超了。";
            return;
        }

        AddResultTextBlock.Text =
            $"已写入 {names.Count} 人 × {days.Count} 天 = {records.Count} 条（{PeriodName(_selectedPeriod)}）。";

        NameBox.Text = "";

        // 表跳到刚写入的那一周，让人当场看到结果。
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

    private void RefreshTable()
    {
        var today = Today();
        var monday = MondayOf(today).AddDays(_tableWeekOffset * 7);

        PrevWeekButton.IsEnabled = _tableWeekOffset > 0;
        NextWeekButton.IsEnabled = _tableWeekOffset < 1;

        WeekTagTextBlock.Text = _tableWeekOffset == 0 ? "本周" : "下一周";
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
        var weekdays = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 4,
            HorizontalAlignment = HorizontalAlignment.Center,
            Children =
            {
                new TextBlock
                {
                    Text = WeekdayName(date.DayOfWeek),
                    FontSize = 13,
                    FontWeight = isToday ? FontWeight.Bold : FontWeight.Normal,
                },
            },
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

        return new Border
        {
            Background = isToday ? AccentBrush(0.06) : Brushes.Transparent,
            Padding = new Thickness(4, 12, 4, 10),
            Child = new StackPanel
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
            },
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
