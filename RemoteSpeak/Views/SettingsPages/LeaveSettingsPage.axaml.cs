using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using ClassIsland.Core.Abstractions.Controls;
using ClassIsland.Core.Abstractions.Services;
using ClassIsland.Core.Attributes;
using ClassIsland.Core.Enums.SettingsWindow;
using ClassIsland.Shared;
using RemoteSpeak.Models;
using RemoteSpeak.Services;

namespace RemoteSpeak.Views.SettingsPages;

/// <summary>
/// 请假页：一张按周翻的课程表，点格子改请假；下面还有岛上文案和上课朗读的设置。
/// 表是横的（一行一个学生、一列一天），点格子循环 无 → 全天 → 上午 → 下午 → 无。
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

    /// <summary>当前显示的那一周的周一。</summary>
    private DateOnly _weekStart;

    /// <summary>刚在输入框里填的、还没写进数据的名字，先让他有一行可以点。</summary>
    private string _pendingName = "";

    private sealed record LeaveCellRef(string Name, DateOnly Date);

    public LeaveSettingsPage()
    {
        InitializeComponent();
        DataContext = this;
    }

    protected override void OnAttachedToVisualTree(Avalonia.VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        _weekStart = MondayOf(Today());
        Store.Changed += OnStoreChanged;
        RefreshGrid();
    }

    protected override void OnDetachedFromVisualTree(Avalonia.VisualTreeAttachmentEventArgs e)
    {
        Store.Changed -= OnStoreChanged;
        base.OnDetachedFromVisualTree(e);
    }

    private void OnStoreChanged(object? sender, EventArgs e) => Dispatcher.UIThread.Post(RefreshGrid);

    private DateOnly Today() => DateOnly.FromDateTime(ExactTime.GetCurrentLocalDateTime());

    private static DateOnly MondayOf(DateOnly day) => day.AddDays(-(((int)day.DayOfWeek + 6) % 7));

    private void ButtonPrevWeek_OnClick(object? sender, RoutedEventArgs e)
    {
        if (_weekStart > MondayOf(Today()))
        {
            _weekStart = _weekStart.AddDays(-7);
            RefreshGrid();
        }
    }

    private void ButtonNextWeek_OnClick(object? sender, RoutedEventArgs e)
    {
        // 最远看到下一周：再往后也没人会提前那么久请假。
        if (_weekStart < MondayOf(Today()).AddDays(7))
        {
            _weekStart = _weekStart.AddDays(7);
            RefreshGrid();
        }
    }

    private void ButtonAddName_OnClick(object? sender, RoutedEventArgs e)
    {
        var name = (NameBox.Text ?? "").Trim();
        if (name.Length == 0)
        {
            return;
        }

        _pendingName = name;
        NameBox.Text = "";
        RefreshGrid();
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

    /// <summary>点格子：没人 → 全天 → 上午 → 下午 → 清掉。</summary>
    private void OnCellPressed(object? sender, PointerPressedEventArgs e)
    {
        if (sender is not Border { Tag: LeaveCellRef cell })
        {
            return;
        }

        e.Handled = true;
        var record = Store.ForDate(cell.Date).FirstOrDefault(r => string.Equals(r.Name, cell.Name, StringComparison.Ordinal));

        LeavePeriod? next = record == null
            ? LeavePeriod.Full
            : record.Period switch
            {
                LeavePeriod.Full => LeavePeriod.Am,
                LeavePeriod.Am => LeavePeriod.Pm,
                _ => null,
            };

        if (next == null)
        {
            Store.RemoveRecord(cell.Name, cell.Date);
            return;
        }

        Store.MergeRange(cell.Date, cell.Date,
            [new LeaveRecord { Name = cell.Name, Date = cell.Date, Period = next.Value }]);
    }

    /// <summary>把这一周画成表：列是周一到周日，行是有请假的每个学生。</summary>
    private void RefreshGrid()
    {
        var today = Today();
        var thisMonday = MondayOf(today);
        WeekRangeTextBlock.Text = _weekStart == thisMonday
            ? $"{_weekStart:MM-dd} ~ {_weekStart.AddDays(6):MM-dd}（本周）"
            : $"{_weekStart:MM-dd} ~ {_weekStart.AddDays(6):MM-dd}（下周）";

        LeaveGrid.Children.Clear();
        LeaveGrid.ColumnDefinitions.Clear();
        LeaveGrid.RowDefinitions.Clear();

        LeaveGrid.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Auto));
        for (var i = 0; i < 7; i++)
        {
            LeaveGrid.ColumnDefinitions.Add(new ColumnDefinition(1, GridUnitType.Star));
        }

        var names = new SortedSet<string>(StringComparer.Ordinal);
        for (var i = 0; i < 7; i++)
        {
            foreach (var record in Store.ForDate(_weekStart.AddDays(i)))
            {
                names.Add(record.Name);
            }
        }

        if (_pendingName.Length > 0)
        {
            names.Add(_pendingName);
        }

        LeaveGrid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
        for (var i = 0; i < 7; i++)
        {
            var date = _weekStart.AddDays(i);
            LeaveGrid.Children.Add(Place(new TextBlock
            {
                Text = $"{WeekdayName(date.DayOfWeek)} {date:MM-dd}",
                FontSize = 11,
                HorizontalAlignment = HorizontalAlignment.Center,
                FontWeight = date == today ? FontWeight.SemiBold : FontWeight.Normal,
                Opacity = date == today ? 1 : 0.65,
                Margin = new Thickness(0, 0, 0, 6),
            }, 0, i + 1));
        }

        if (names.Count == 0)
        {
            LeaveGrid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            var empty = Place(new TextBlock
            {
                Text = "这一周还没有请假记录。在上面填个名字，再点格子。",
                FontSize = 12,
                Opacity = 0.55,
                HorizontalAlignment = HorizontalAlignment.Center,
                Margin = new Thickness(0, 10, 0, 4),
            }, 1, 0);
            Grid.SetColumnSpan(empty, 8);
            LeaveGrid.Children.Add(empty);
            return;
        }

        var row = 1;
        foreach (var name in names)
        {
            LeaveGrid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            LeaveGrid.Children.Add(Place(new TextBlock
            {
                Text = name,
                FontSize = 12,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 10, 4),
            }, row, 0));

            for (var i = 0; i < 7; i++)
            {
                LeaveGrid.Children.Add(Place(BuildCell(name, _weekStart.AddDays(i)), row, i + 1));
            }

            row++;
        }
    }

    private static Control Place(Control child, int row, int column)
    {
        Grid.SetRow(child, row);
        Grid.SetColumn(child, column);
        return child;
    }

    private Control BuildCell(string name, DateOnly date)
    {
        var record = Store.ForDate(date).FirstOrDefault(r => string.Equals(r.Name, name, StringComparison.Ordinal));
        var hasLeave = record != null;

        var cell = new Border
        {
            Child = new TextBlock
            {
                Text = hasLeave ? PeriodName(record!.Period) : "—",
                FontSize = 11,
                Opacity = hasLeave ? 1 : 0.25,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
            },
            Background = hasLeave
                ? FindBrush("CardBackgroundFillColorDefaultBrush", Colors.Transparent)
                : FindBrush("ControlFillColorTransparentBrush", Colors.Transparent),
            BorderBrush = hasLeave
                ? FindBrush("AccentFillColorDefaultBrush", Color.FromRgb(0x5B, 0x8D, 0xEF))
                : FindBrush("ControlStrokeColorDefaultBrush", Color.FromRgb(0x33, 0x33, 0x33)),
            BorderThickness = new Thickness(hasLeave ? 1 : 0.5),
            CornerRadius = new CornerRadius(4),
            Margin = new Thickness(2, 0, 2, 4),
            Padding = new Thickness(4, 3),
            Cursor = new Cursor(StandardCursorType.Hand),
            Tag = new LeaveCellRef(name, date),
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
