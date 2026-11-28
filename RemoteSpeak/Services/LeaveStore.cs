using System.Text.Json;
using System.Text.Json.Serialization;
using RemoteSpeak.Models;

namespace RemoteSpeak.Services;

/// <summary>
/// 请假数据的存取与查询。数据量最多几百条，整份读进内存、改完整份写回，
/// 不引数据库。写盘走 .tmp + 原子替换，断电最多丢这一次没写完的改动，
/// 不会留下半个 JSON。文件坏了就改名留档重来，绝不把插件拖崩。
/// </summary>
public sealed class LeaveStore
{
    public static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
    };

    private readonly object _sync = new();
    private readonly string _path;
    private LeaveDocument _document = new();

    public LeaveStore(string path)
    {
        _path = path;
    }

    /// <summary>数据变了（HTTP 写入、设置页修改）后触发，岛上组件靠它刷新。</summary>
    public event EventHandler? Changed;

    /// <summary>数据文件路径。</summary>
    public string Path => _path;

    public IReadOnlyList<string> Students
    {
        get
        {
            lock (_sync)
            {
                return [.. _document.Students];
            }
        }
    }

    /// <summary>读盘。文件不存在当空数据；解析失败把原文件改名成 .bad 留档后重建。</summary>
    public void Load()
    {
        lock (_sync)
        {
            try
            {
                if (!File.Exists(_path))
                {
                    _document = new LeaveDocument();
                    return;
                }

                var json = File.ReadAllText(_path);
                _document = Normalize(JsonSerializer.Deserialize<LeaveDocument>(json, JsonOptions) ?? new LeaveDocument());
            }
            catch (Exception ex) when (ex is JsonException or IOException or NotSupportedException or ArgumentException)
            {
                PreserveBrokenLocked();
                _document = new LeaveDocument();
            }
        }
    }

    /// <summary>整体替换名单。空名字丢掉，重复名字只留第一个。</summary>
    public void ReplaceStudents(IEnumerable<string> names)
    {
        var cleaned = new List<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var raw in names)
        {
            var name = (raw ?? "").Trim();
            if (name.Length == 0 || !seen.Add(name))
            {
                continue;
            }

            cleaned.Add(name);
        }

        lock (_sync)
        {
            _document.Students = cleaned;
            SaveLocked();
        }

        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>指定日期当天的全部请假记录，按名字排序。</summary>
    public IReadOnlyList<LeaveRecord> ForDate(DateOnly date) => ForRange(date, date);

    /// <summary>闭区间内的全部请假记录，按日期、名字排序。</summary>
    public IReadOnlyList<LeaveRecord> ForRange(DateOnly from, DateOnly to)
    {
        lock (_sync)
        {
            return _document.Leaves
                .Where(l => l.Date >= from && l.Date <= to)
                .OrderBy(l => l.Date)
                .ThenBy(l => l.Name, StringComparer.Ordinal)
                .ToArray();
        }
    }

    /// <summary>
    /// 今天此刻应该在岛上显示的请假名单：上午请假的人下午自动不显示，下午请假的上午不显示。
    /// 分界按 noonHour 算，不读课表。
    /// </summary>
    public IReadOnlyList<LeaveRecord> Today(DateTime now, int noonHour)
    {
        var morning = now.Hour < noonHour;
        return ForDate(DateOnly.FromDateTime(now))
            .Where(r => r.Period switch
            {
                LeavePeriod.Am => morning,
                LeavePeriod.Pm => !morning,
                _ => true,
            })
            .ToArray();
    }

    /// <summary>校验一次提交。返回 null 表示全部合法，否则返回给调用方看的错误说明。</summary>
    public static string? Validate(DateOnly from, DateOnly to, IReadOnlyList<LeaveRecord> items)
    {
        if (from > to)
        {
            return "from 不能晚于 to";
        }

        if (to.DayNumber - from.DayNumber > MaxRangeDays)
        {
            return $"一次最多改 {MaxRangeDays} 天";
        }

        if (items.Count > MaxItems)
        {
            return $"一次最多 {MaxItems} 条";
        }

        foreach (var item in items)
        {
            var name = item.Name?.Trim() ?? "";
            if (name.Length == 0)
            {
                return "名字不能为空";
            }

            if (name.Length > MaxNameLength)
            {
                return $"名字最长 {MaxNameLength} 字：{name}";
            }

            if (item.Date < from || item.Date > to)
            {
                return $"日期 {item.Date:yyyy-MM-dd} 不在 {from:yyyy-MM-dd} 到 {to:yyyy-MM-dd} 之间";
            }

            if (item.Reason != null && item.Reason.Length > MaxReasonLength)
            {
                return $"请假原因最长 {MaxReasonLength} 字：{name}";
            }
        }

        return null;
    }

    /// <summary>
    /// 用 items 整体替换 [from, to] 内的请假记录。先校验，不合法直接返回 false 且一个字节都不改。
    /// 同名同日重复时后者覆盖前者。
    /// </summary>
    public bool ReplaceRange(DateOnly from, DateOnly to, IEnumerable<LeaveRecord> items)
    {
        var list = items.Select(Clone).ToList();
        if (Validate(from, to, list) != null)
        {
            return false;
        }

        lock (_sync)
        {
            _document.Leaves.RemoveAll(l => l.Date >= from && l.Date <= to);
            foreach (var item in list)
            {
                _document.Leaves.RemoveAll(l => l.Date == item.Date && string.Equals(l.Name, item.Name, StringComparison.Ordinal));
                _document.Leaves.Add(item);
            }

            SaveLocked();
        }

        Changed?.Invoke(this, EventArgs.Empty);
        return true;
    }

    /// <summary>
    /// 在 [from, to] 里追加几条请假，保留原有的其他记录。
    /// 设置页「添加请假」用：一次选一周就一次写进来，不用一天一天点。
    /// </summary>
    public bool MergeRange(DateOnly from, DateOnly to, IEnumerable<LeaveRecord> items)
    {
        var additions = items.Select(Clone).ToList();
        var existing = ForRange(from, to)
            .Where(l => !additions.Any(a => a.Date == l.Date && string.Equals(a.Name, l.Name, StringComparison.Ordinal)))
            .ToList();

        return ReplaceRange(from, to, existing.Concat(additions).ToList());
    }

    /// <summary>删掉某个人某天的那一条。</summary>
    public bool RemoveRecord(string name, DateOnly date)
    {
        var remaining = ForDate(date)
            .Where(l => !string.Equals(l.Name, name, StringComparison.Ordinal))
            .ToList();

        return ReplaceRange(date, date, remaining);
    }

    /// <summary>岛上那一行字。没人请假时按设置显示「今日全勤」或者干脆不显示。</summary>
    public static string FormatLine(IReadOnlyList<LeaveRecord> today, LeaveLineOptions options)
    {
        if (today.Count == 0)
        {
            return options.ShowAllClear ? "今日全勤" : "";
        }

        var max = Math.Max(1, options.MaxNames);
        var text = string.Join("、", today.Take(max).Select(r => Label(r, options.ShowReason)));
        if (today.Count > max)
        {
            text += $" 等 {today.Count} 人";
        }

        return options.Prefix + text;
    }

    /// <summary>朗读稿：今天请假的有：张三、李四。没人请假返回空串，调用方据此不念。</summary>
    public static string BuildAnnounce(IReadOnlyList<LeaveRecord> today) =>
        today.Count == 0 ? "" : $"今天请假的有：{string.Join("、", today.Select(r => r.Name))}。";

    public const int MaxItems = 200;
    public const int MaxRangeDays = 31;
    public const int MaxNameLength = 20;
    public const int MaxReasonLength = 20;

    private static string Label(LeaveRecord record, bool showReason)
    {
        var text = record.Name;
        text += record.Period switch
        {
            LeavePeriod.Am => "(上午)",
            LeavePeriod.Pm => "(下午)",
            _ => "",
        };
        if (showReason && !string.IsNullOrWhiteSpace(record.Reason))
        {
            text += $"（{record.Reason.Trim()}）";
        }

        return text;
    }

    private static LeaveRecord Clone(LeaveRecord source) => new()
    {
        Name = (source.Name ?? "").Trim(),
        Date = source.Date,
        Period = source.Period,
        Reason = (source.Reason ?? "").Trim(),
    };

    /// <summary>读取时顺手修一遍：去掉空名字、同名同日只留最后一条、名单去重。</summary>
    private static LeaveDocument Normalize(LeaveDocument document)
    {
        document.Leaves ??= [];
        document.Students ??= [];

        var students = new List<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var raw in document.Students)
        {
            var name = (raw ?? "").Trim();
            if (name.Length > 0 && seen.Add(name))
            {
                students.Add(name);
            }
        }

        document.Students = students;

        var leaves = new List<LeaveRecord>();
        foreach (var record in document.Leaves)
        {
            if (record == null)
            {
                continue;
            }

            var clone = Clone(record);
            if (clone.Name.Length == 0)
            {
                continue;
            }

            leaves.RemoveAll(l => l.Date == clone.Date && string.Equals(l.Name, clone.Name, StringComparison.Ordinal));
            leaves.Add(clone);
        }

        document.Leaves = leaves;
        return document;
    }

    private void SaveLocked()
    {
        var directory = System.IO.Path.GetDirectoryName(_path);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        var tmp = _path + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(_document, JsonOptions));
        File.Move(tmp, _path, true);
    }

    private void PreserveBrokenLocked()
    {
        try
        {
            if (File.Exists(_path))
            {
                File.Move(_path, _path + ".bad", true);
            }
        }
        catch (IOException)
        {
            // 留档失败就算了，不能因为存档把插件拖崩。
        }
    }
}

/// <summary>岛上那一行的显示选项，来自组件设置。</summary>
public sealed record LeaveLineOptions(
    string Prefix = "请假：",
    bool ShowReason = false,
    int MaxNames = 6,
    bool ShowAllClear = true);
