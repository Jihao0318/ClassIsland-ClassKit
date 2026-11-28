using Avalonia.Controls;
using Avalonia.Interactivity;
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
/// 请假功能的设置页：维护名单、按日期段添加请假、看本周、设朗读。
/// 手机端走 HTTP 改的是同一份数据，两边看到的东西一致。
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
        RosterBox.Text = string.Join(Environment.NewLine, Store.Students);
        Store.Changed += OnStoreChanged;
        RefreshStudents();
        RefreshWeek();
    }

    protected override void OnDetachedFromVisualTree(Avalonia.VisualTreeAttachmentEventArgs e)
    {
        Store.Changed -= OnStoreChanged;
        base.OnDetachedFromVisualTree(e);
    }

    private void OnStoreChanged(object? sender, EventArgs e) => Dispatcher.UIThread.Post(() =>
    {
        RefreshStudents();
        RefreshWeek();
    });

    private void RefreshStudents()
    {
        var names = Store.Students.ToList();
        var picked = StudentCombo.SelectedItem as string;
        StudentCombo.ItemsSource = names;
        StudentCombo.SelectedItem = picked != null && names.Contains(picked) ? picked : names.FirstOrDefault();
    }

    private void ButtonSaveRoster_OnClick(object? sender, RoutedEventArgs e)
    {
        var names = (RosterBox.Text ?? "")
            .Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries)
            .Select(s => s.Trim())
            .Where(s => s.Length > 0);

        Store.ReplaceStudents(names);
        RosterBox.Text = string.Join(Environment.NewLine, Store.Students);
        RosterHintTextBlock.Text = $"已保存 {Store.Students.Count} 个名字";
        RefreshStudents();
    }

    private void ButtonAddLeave_OnClick(object? sender, RoutedEventArgs e)
    {
        if (StudentCombo.SelectedItem is not string name || name.Length == 0)
        {
            AddResultTextBlock.Text = "先在上面「全班名单」里填几个名字。";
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

        AddResultTextBlock.Text = $"已添加 {records.Count} 天：{name}（{period switch { LeavePeriod.Am => "上午", LeavePeriod.Pm => "下午", _ => "全天" }}）。";
    }

    private void ButtonDeleteLeave_OnClick(object? sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: LeaveEntryRow row })
        {
            Store.RemoveRecord(row.Record.Name, row.Record.Date);
        }
    }

    private void RefreshWeek()
    {
        var today = DateOnly.FromDateTime(ExactTime.GetCurrentLocalDateTime());
        var monday = today.AddDays(-(((int)today.DayOfWeek + 6) % 7));

        var rows = new List<LeaveDayRow>();
        for (var i = 0; i < 7; i++)
        {
            var date = monday.AddDays(i);
            rows.Add(new LeaveDayRow(
                $"{WeekdayName(date.DayOfWeek)} {date:MM-dd}" + (date == today ? "（今天）" : ""),
                Store.ForDate(date).Select(r => new LeaveEntryRow(r)).ToList()));
        }

        WeekList.ItemsSource = rows;
    }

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

/// <summary>一周里的一天。</summary>
public sealed record LeaveDayRow(string Header, IReadOnlyList<LeaveEntryRow> Entries)
{
    public bool IsEmpty => Entries.Count == 0;
}

/// <summary>某天的一条请假。删除按钮的 Tag 绑的就是它。</summary>
public sealed record LeaveEntryRow(LeaveRecord Record)
{
    public string Text => Record.Period switch
    {
        LeavePeriod.Am => $"{Record.Name}（上午）{Suffix()}",
        LeavePeriod.Pm => $"{Record.Name}（下午）{Suffix()}",
        _ => $"{Record.Name}（全天）{Suffix()}",
    };

    private string Suffix() => string.IsNullOrWhiteSpace(Record.Reason) ? "" : $" · {Record.Reason}";
}
