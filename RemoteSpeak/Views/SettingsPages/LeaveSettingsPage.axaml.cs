using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Styling;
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
/// 配色和控件状态全部交给 FluentAvalonia 的主题资源，深浅色与主题色自动跟随。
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

    private int _formWeekOffset;

    /// <summary>选中了哪几天：0 = 周一 …… 6 = 周日。</summary>
    private readonly HashSet<int> _selectedDays = [];

    private LeavePeriod _selectedPeriod = LeavePeriod.Full;

    private string _selectedReason = LeaveReasons.Sick;

    private int _tableWeekOffset;

    private LeaveRecord? _lastDeleted;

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

        // 步骤徽章用实心强调色底：浅底 + AccentTextFillColorPrimaryBrush（那是「强调色底上的字」）
        // 在浅色主题下等于白字贴白底，等于没画。
        var tint = AccentBrush(0.12);
        Step1Badge.Background = tint;
        Step2Badge.Background = tint;
        Step3Badge.Background = tint;
        Step4Badge.Background = tint;
        if (this.TryFindResource("AccentButtonStyle", out var theme) && theme is ControlTheme accentTheme)
        {
            SubmitButton.Theme = accentTheme;
        }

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
        // 按「点的是哪一个」判断。之前读 NextWeekToggle.IsChecked，点「本周」时
        // 下一周那个还没被取消勾选，于是又被算回 1，切不回本周。
        _formWeekOffset = ReferenceEquals(sender, NextWeekToggle) ? 1 : 0;
        RefreshWeekSegment();
        BuildWeekdayCards();
    }

    private void RefreshWeekSegment()
    {
        ThisWeekToggle.IsChecked = _formWeekOffset == 0;
        NextWeekToggle.IsChecked = _formWeekOffset == 1;
    }

    private void BuildWeekdayCards()
    {
        var monday = FormMonday();
        var today = Today();

        WeekdayGrid.Children.Clear();
        WeekdayGrid.ColumnDefinitions.Clear();
        WeekdayGrid.ColumnSpacing = 8;
        for (var i = 0; i < 7; i++)
        {
            WeekdayGrid.ColumnDefinitions.Add(new ColumnDefinition(1, GridUnitType.Star));
        }

        for (var i = 0; i < 7; i++)
        {
            var date = monday.AddDays(i);
            var content = new StackPanel
            {
                Spacing = 2,
                HorizontalAlignment = HorizontalAlignment.Center,
                Children =
                {
                    new TextBlock
                    {
                        Text = $"礼拜{WeekdayChar(i)}",
                        FontSize = 13,
                        FontWeight = FontWeight.SemiBold,
                        HorizontalAlignment = HorizontalAlignment.Center,
                    },
                    new TextBlock
                    {
                        Text = $"{date.Month}/{date.Day}",
                        FontSize = 12,
                        HorizontalAlignment = HorizontalAlignment.Center,
                        Opacity = 0.7,
                    },
                },
            };

            if (date == today)
            {
                content.Children.Add(new TextBlock
                {
                    Text = "今天",
                    FontSize = 11,
                    FontWeight = FontWeight.Bold,
                    HorizontalAlignment = HorizontalAlignment.Center,
                });
            }

            var card = new Button
            {
                Content = content,
                HorizontalAlignment = HorizontalAlignment.Stretch,
                HorizontalContentAlignment = HorizontalAlignment.Center,
                Padding = new Thickness(4, 8),
                Tag = i,
            };
            StyleCard(card, _selectedDays.Contains(i));
            card.Click += OnWeekdayClick;

            Grid.SetColumn(card, i);
            WeekdayGrid.Children.Add(card);
        }

        UpdateDatePreview();
    }

    /// <summary>一次点满工作日，省得一周点五次。</summary>
    private void ButtonSelectWorkdays_OnClick(object? sender, RoutedEventArgs e)
    {
        _selectedDays.Clear();
        for (var i = 0; i < 5; i++)
        {
            _selectedDays.Add(i);
        }

        BuildWeekdayCards();
    }

    private void ButtonSelectAllDays_OnClick(object? sender, RoutedEventArgs e)
    {
        _selectedDays.Clear();
        for (var i = 0; i < 7; i++)
        {
            _selectedDays.Add(i);
        }

        BuildWeekdayCards();
    }

    private void ButtonClearDays_OnClick(object? sender, RoutedEventArgs e)
    {
        _selectedDays.Clear();
        BuildWeekdayCards();
    }

    private void OnWeekdayClick(object? sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: int index } button)
        {
            return;
        }

        if (!_selectedDays.Remove(index))
        {
            _selectedDays.Add(index);
        }

        StyleCard(button, _selectedDays.Contains(index));
        UpdateDatePreview();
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
            var card = BuildChoiceToggle(option.Title, option.Description, _selectedPeriod == option.Period);
            StyleCard(card, _selectedPeriod == option.Period);
            card.Tag = option.Period;
            card.Click += OnPeriodClick;

            Grid.SetColumn(card, i);
            PeriodGrid.Children.Add(card);
        }
    }

    private void OnPeriodClick(object? sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: LeavePeriod period } clicked)
        {
            return;
        }

        _selectedPeriod = period;
        foreach (var child in PeriodGrid.Children.OfType<Button>())
        {
            StyleCard(child, ReferenceEquals(child, clicked));
        }
    }

    private void BuildReasonCards()
    {
        ReasonGrid.Children.Clear();
        for (var i = 0; i < ReasonOptions.Length; i++)
        {
            var option = ReasonOptions[i];
            var card = BuildChoiceToggle(option.Title, option.Description, _selectedReason == option.Reason);
            StyleCard(card, _selectedReason == option.Reason);
            card.Tag = option.Reason;
            card.Click += OnReasonClick;

            Grid.SetColumn(card, i);
            ReasonGrid.Children.Add(card);
        }
    }

    private void OnReasonClick(object? sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string reason } clicked)
        {
            return;
        }

        _selectedReason = reason;
        foreach (var child in ReasonGrid.Children.OfType<Button>())
        {
            StyleCard(child, ReferenceEquals(child, clicked));
        }
    }

    /// <summary>
    /// 可选卡片：选中态由代码画——底色是 10% 强调色、描边 45%，比原生 ToggleButton
    /// 那种实心强调色淡得多，深色主题下也不会突然亮一块。
    /// </summary>
    private void StyleCard(Button card, bool selected)
    {
        card.BorderThickness = new Thickness(1);
        card.CornerRadius = new CornerRadius(6);
        card.Background = selected ? AccentBrush(0.10) : ThemeBrush("CardBackgroundFillColorDefaultBrush");
        card.BorderBrush = selected ? AccentBrush(0.45) : ThemeBrush("ControlStrokeColorDefaultBrush");
    }

    /// <summary>时段和原因共用的一种可选卡片。</summary>
    private Button BuildChoiceToggle(string title, string description, bool selected) => new()
    {
        Content = new StackPanel
        {
            Spacing = 2,
            HorizontalAlignment = HorizontalAlignment.Center,
            Children =
            {
                new TextBlock
                {
                    Text = title,
                    FontSize = 14,
                    FontWeight = FontWeight.SemiBold,
                    HorizontalAlignment = HorizontalAlignment.Center,
                },
                new TextBlock
                {
                    Text = description,
                    FontSize = 11.5,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    Opacity = 0.7,
                },
            },
        },
        HorizontalAlignment = HorizontalAlignment.Stretch,
        HorizontalContentAlignment = HorizontalAlignment.Center,
        Padding = new Thickness(8, 10),
    };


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
            ShowFormError("请先输入至少一位请假学生的姓名。");
            return;
        }

        if (_selectedDays.Count == 0)
        {
            ShowFormError("请至少选一天。");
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

        if (!Store.MergeDates(days, records))
        {
            ShowFormError(LeaveStore.ValidateBatch(days, records) ?? "写不进去：名字太长或一次条数超了。");
            return;
        }

        AddInfoBar.IsOpen = false;
        AddResultTextBlock.Text =
            $"已写入 {names.Count} 人 × {days.Count} 天 = {records.Count} 条（{PeriodName(_selectedPeriod)} · {LeaveReasons.ToLabel(_selectedReason)}）。";

        NameBox.Text = "";
        _tableWeekOffset = _formWeekOffset;
        RefreshTable();
    }

    /// <summary>表单校验失败：红色 InfoBar，比一行灰字显眼，也不再和说明文字混在一起。</summary>
    private void ShowFormError(string message)
    {
        AddResultTextBlock.Text = "";
        AddInfoBar.Severity = InfoBarSeverity.Error;
        AddInfoBar.Message = message;
        AddInfoBar.IsOpen = true;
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

    private void ButtonTestToast_OnClick(object? sender, RoutedEventArgs e)
    {
        var provider = IAppHost.TryGetService<LeaveAnnounceState>()?.Provider;
        if (provider == null)
        {
            ToastResultTextBlock.Text = "提醒提供方还没就绪，稍后再试。";
            return;
        }

        provider.ToastTest();
        ToastResultTextBlock.Text = "已弹出提示窗；今天没人请假就用张三、李四做样本。";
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
            DeleteWithUndo(record);
        }
    }

    /// <summary>删掉一条，并把「撤销」摆在表格上方，误点还有退路。</summary>
    private void DeleteWithUndo(LeaveRecord record)
    {
        if (!Store.RemoveRecord(record.Name, record.Date))
        {
            return;
        }

        _lastDeleted = record;
        TableInfoBar.Severity = InfoBarSeverity.Success;
        TableInfoBar.Message = $"已删除 {record.Name} {record.Date:M月d日} 的请假。";
        TableInfoBar.IsOpen = true;
    }

    private void ButtonUndoDelete_OnClick(object? sender, RoutedEventArgs e)
    {
        if (_lastDeleted is null)
        {
            return;
        }

        Store.MergeDates([_lastDeleted.Date], [_lastDeleted]);
        TableInfoBar.IsOpen = false;
        _lastDeleted = null;
    }

    private void RefreshTable()
    {
        var today = Today();
        var monday = MondayOf(today).AddDays(_tableWeekOffset * 7);

        // 今天以前的列不再显示：都已经过去了，留着只是噪音。下一周照常整周。
        var start = _tableWeekOffset == 0 ? DayIndex(today) : 0;
        var columns = 7 - start;

        PrevWeekButton.IsEnabled = _tableWeekOffset > 0;
        NextWeekButton.IsEnabled = _tableWeekOffset < 1;

        WeekTagTextBlock.Text = _tableWeekOffset == 0 ? "本周" : "下一周";
        WeekTagBorder.Background = AccentBrush(0.14);
        WeekTagTextBlock.Foreground = AccentBrush(1);
        WeekRangeTextBlock.Text = $"{monday.Month}月{monday.Day}日 – {monday.AddDays(6).Month}月{monday.AddDays(6).Day}日";

        LeaveGrid.Children.Clear();
        LeaveGrid.ColumnDefinitions.Clear();
        LeaveGrid.RowDefinitions.Clear();

        LeaveGrid.ColumnDefinitions.Add(new ColumnDefinition(new GridLength(160)));
        for (var i = 0; i < columns; i++)
        {
            LeaveGrid.ColumnDefinitions.Add(new ColumnDefinition(1, GridUnitType.Star));
        }

        var names = new SortedSet<string>(StringComparer.Ordinal);
        for (var i = start; i < 7; i++)
        {
            foreach (var record in Store.ForDate(monday.AddDays(i)))
            {
                names.Add(record.Name);
            }
        }

        LeaveGrid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
        LeaveGrid.Children.Add(Place(new Border
        {
            Background = ThemeBrush("LayerFillColorDefaultBrush"),
            Padding = new Thickness(0, 12, 0, 10),
            BorderBrush = ThemeBrush("ControlStrokeColorDefaultBrush"),
            BorderThickness = new Thickness(0, 0, 0, 1),
            Margin = new Thickness(0, 0, 3, 0),
            Child = new TextBlock
            {
                Text = "学生姓名",
                FontSize = 12.5,
                Foreground = ThemeBrush("TextFillColorSecondaryBrush"),
                VerticalAlignment = VerticalAlignment.Center,
            },
        }, 0, 0));

        for (var i = start; i < 7; i++)
        {
            var date = monday.AddDays(i);
            LeaveGrid.Children.Add(Place(BuildHeaderCell(date, date == today), 0, i - start + 1));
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
                Foreground = ThemeBrush("TextFillColorPrimaryBrush"),
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 8, 0),
                TextTrimming = TextTrimming.CharacterEllipsis,
            }, row, 0));

            for (var i = start; i < 7; i++)
            {
                var date = monday.AddDays(i);
                var record = Store.ForDate(date)
                    .FirstOrDefault(r => string.Equals(r.Name, name, StringComparison.Ordinal));
                LeaveGrid.Children.Add(Place(BuildCell(record, date == today), row, i - start + 1));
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
                    FontSize = 13,
                    FontWeight = isToday ? FontWeight.Bold : FontWeight.Normal,
                    Foreground = isToday ? AccentBrush(1) : ThemeBrush("TextFillColorPrimaryBrush"),
                },
            },
        };

        if (isToday)
        {
            weekdays.Children.Add(new Border
            {
                Background = AccentBrush(1),
                CornerRadius = new CornerRadius(4),
                Padding = new Thickness(5, 0, 5, 1),
                VerticalAlignment = VerticalAlignment.Center,
                Child = new TextBlock
                {
                    Text = "今天",
                    FontSize = 11.5,
                    FontWeight = FontWeight.Bold,
                    Foreground = ThemeBrush("TextOnAccentFillColorPrimaryBrush"),
                },
            });
        }

        return new Border
        {
            Background = isToday ? AccentBrush(0.08) : ThemeBrush("LayerFillColorDefaultBrush"),
            Padding = new Thickness(4, 12, 4, 10),
            Margin = new Thickness(3, 0, 3, 0),
            BorderBrush = ThemeBrush("ControlStrokeColorDefaultBrush"),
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
                        FontSize = 11.5,
                        HorizontalAlignment = HorizontalAlignment.Center,
                        Foreground = isToday ? AccentBrush(1) : ThemeBrush("TextFillColorTertiaryBrush"),
                        FontWeight = isToday ? FontWeight.Bold : FontWeight.Normal,
                    },
                },
            },
        };
    }

    private Control BuildCell(LeaveRecord? record, bool isToday)
    {
        var hasLeave = record != null;
        var normal = hasLeave ? AccentBrush(0.10) : isToday ? AccentBrush(0.03) : Brushes.Transparent;
        var cell = new Border
        {
            Height = 38,
            CornerRadius = new CornerRadius(6),
            Margin = new Thickness(3, 4, 3, 4),
            Background = normal,
            BorderBrush = hasLeave ? AccentBrush(1) : Brushes.Transparent,
            BorderThickness = new Thickness(hasLeave ? 1 : 0),
            Child = new TextBlock
            {
                // 上午 / 下午 / 全天写出来：请半天的人和请一整天的人不该长得一样。
                Text = hasLeave ? PeriodName(record!.Period) : "—",
                FontSize = 12.5,
                FontWeight = hasLeave ? FontWeight.SemiBold : FontWeight.Normal,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                Foreground = hasLeave ? AccentBrush(1) : ThemeBrush("TextFillColorTertiaryBrush"),
            },
            Tag = record,
        };

        if (hasLeave)
        {
            // 能 Tab 到、能回车触发，鼠标悬停给一点反馈。
            cell.Cursor = new Cursor(StandardCursorType.Hand);
            cell.Focusable = true;
            cell.PointerPressed += OnCellPressed;
            cell.KeyDown += OnCellKeyDown;
            cell.PointerEntered += (_, _) => cell.Background = AccentBrush(0.22);
            cell.PointerExited += (_, _) => cell.Background = normal;
        }

        return cell;
    }

    private void OnCellKeyDown(object? sender, KeyEventArgs e)
    {
        if (sender is Border { Tag: LeaveRecord record } && e.Key is Key.Enter or Key.Space)
        {
            e.Handled = true;
            DeleteWithUndo(record);
        }
    }

    private static Control Place(Control child, int row, int column)
    {
        Grid.SetRow(child, row);
        Grid.SetColumn(child, column);
        return child;
    }

    /// <summary>宿主主题色；取不到才用兜底蓝。</summary>
    private Color AccentColor() =>
        this.TryFindResource("SystemAccentColor", out var value) && value is Color color
            ? color
            : Color.FromRgb(0x00, 0x67, 0xC0);

    private IBrush AccentBrush(double opacity) => new SolidColorBrush(AccentColor(), opacity);

    /// <summary>主题资源里的画刷；缺了就用兜底，不让界面崩。</summary>
    private IBrush ThemeBrush(string key) =>
        this.TryFindResource(key, out var value) && value is IBrush brush
            ? brush
            : Brushes.Gray;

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
