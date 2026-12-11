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

        // 闭区间：差值 31 就是 32 天，所以这里是 >=。
        if (to.DayNumber - from.DayNumber >= MaxRangeDays)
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
    /// 一次写入若干天的请假：逐天替换同名同日的旧记录，其余记录原样保留。
    /// 读快照和写回都在同一把锁里完成，HTTP 和设置页同时提交也不会互相覆盖。
    /// 条数上限只算本次提交，不会被区间里的旧记录连累。
    /// </summary>
    public bool MergeDates(IReadOnlyCollection<DateOnly> dates, IEnumerable<LeaveRecord> items)
    {
        var additions = items.Select(Clone).ToList();
        if (ValidateBatch(dates, additions) != null)
        {
            return false;
        }

        lock (_sync)
        {
            foreach (var item in additions)
            {
                _document.Leaves.RemoveAll(l => l.Date == item.Date && string.Equals(l.Name, item.Name, StringComparison.Ordinal));
                _document.Leaves.Add(item);
            }

            SaveLocked();
        }

        Changed?.Invoke(this, EventArgs.Empty);
        return true;
    }

    /// <summary>校验一次批量写入。返回 null 表示合法。</summary>
    public static string? ValidateBatch(IReadOnlyCollection<DateOnly> dates, IReadOnlyList<LeaveRecord> items)
    {
        if (dates.Count == 0)
        {
            return "日期不能为空";
        }

        if (items.Count > MaxItems)
        {
            return $"一次最多 {MaxItems} 条";
        }

        var allowed = dates.ToHashSet();
        foreach (var item in items)
        {
            var name = item.Name ?? "";
            if (name.Length == 0)
            {
                return "名字不能为空";
            }

            if (name.Length > MaxNameLength)
            {
                return $"名字最长 {MaxNameLength} 字：{name}";
            }

            if (!allowed.Contains(item.Date))
            {
                return $"日期 {item.Date:yyyy-MM-dd} 不在这次提交的范围里";
            }

            if (item.Reason != null && item.Reason.Length > MaxReasonLength)
            {
                return $"请假原因最长 {MaxReasonLength} 字：{name}";
            }
        }

        return null;
    }

    /// <summary>删掉某个人某天的那一条。找不到就是 false，别的失败不会出现。</summary>
    public bool RemoveRecord(string name, DateOnly date)
    {
        int removed;
        lock (_sync)
        {
            removed = _document.Leaves.RemoveAll(l => l.Date == date && string.Equals(l.Name, name, StringComparison.Ordinal));
            if (removed > 0)
            {
                SaveLocked();
            }
        }

        if (removed == 0)
        {
            return false;
        }

        Changed?.Invoke(this, EventArgs.Empty);
        return true;
    }

    /// <summary>复姓，判断姓氏时要先认这两个字，别把「欧阳」拆成「欧」。</summary>
    private static readonly string[] CompoundSurnames =
    [
        "欧阳", "司马", "上官", "诸葛", "东方", "皇甫", "尉迟", "公孙", "慕容", "长孙",
        "宇文", "司徒", "夏侯", "令狐", "钟离", "端木", "南宫", "独孤", "轩辕", "百里",
        "呼延", "西门", "第五", "万俟", "闻人", "太史", "申屠", "公羊", "赫连", "澹台",
        "淳于", "单于", "子车",
    ];

    /// <summary>取姓氏：复姓取两个字，其余取第一个字。</summary>
    public static string Surname(string name)
    {
        var trimmed = (name ?? "").Trim();
        if (trimmed.Length == 0)
        {
            return "";
        }

        foreach (var compound in CompoundSurnames)
        {
            if (trimmed.StartsWith(compound, StringComparison.Ordinal))
            {
                return compound;
            }
        }

        return trimmed[..1];
    }

    /// <summary>
    /// 上课时用的紧凑格式：只写姓氏，顿号隔开——「请假:张、李、钱」。
    /// 上课后岛上那一行要省地方，完整名字留给课前那几分钟。
    /// </summary>
    public static string FormatCompact(IReadOnlyList<LeaveRecord> today, LeaveLineOptions options)
    {
        if (today.Count == 0)
        {
            return options.AllClearText;
        }

        return options.Prefix + string.Join("、", today.Select(r => Surname(r.Name)));
    }

    /// <summary>岛上那一行字。没人请假时按设置显示「今日全勤」或者干脆不显示。</summary>
    public static string FormatLine(IReadOnlyList<LeaveRecord> today, LeaveLineOptions options)
    {
        if (today.Count == 0)
        {
            return options.AllClearText;
        }

        var max = Math.Max(1, options.MaxNames);
        // 名字之间只留一个空格：顿号自带一大截空白，岛上那一行本来就窄。
        var text = string.Join(" ", today.Take(max).Select(r => Label(r, options.ShowReason)));
        if (today.Count > max)
        {
            text += $" 等 {today.Count} 人";
        }

        return options.Prefix + text;
    }

    public const int MaxItems = 200;
    public const int MaxRangeDays = 31;
    public const int MaxNameLength = 20;
    public const int MaxReasonLength = 20;

    /// <summary>
    /// 岛上那一行里的一个人：只有名字，必要时加英文括号的原因。
    /// 上午/下午不上岛——它只决定这个人此刻该不该出现。
    /// </summary>
    private static string Label(LeaveRecord record, bool showReason)
    {
        var reason = LeaveReasons.ToLabel(record.Reason);
        return showReason && reason.Length > 0 ? $"{record.Name}（{reason}）" : record.Name;
    }

    private static LeaveRecord Clone(LeaveRecord source) => new()
    {
        Name = (source.Name ?? "").Trim(),
        Date = source.Date,
        Period = source.Period,
        Reason = LeaveReasons.Normalize(source.Reason),
    };

    /// <summary>读取时顺手修一遍：去掉空名字、同名同日只留最后一条、名单去重。</summary>
    private static LeaveDocument Normalize(LeaveDocument document)
    {
        document.Leaves ??= [];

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
    string Prefix = "请假:",
    bool ShowReason = false,
    int MaxNames = 6,
    string AllClearText = "全勤");
