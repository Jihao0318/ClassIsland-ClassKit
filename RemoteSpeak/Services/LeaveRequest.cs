using System.Globalization;
using System.Net;
using System.Text.Json;
using RemoteSpeak.Models;

namespace RemoteSpeak.Services;

/// <summary>GET /leave 的查询串：要哪一段日期。解析失败时 Error 非空。</summary>
public sealed record LeaveQuery(DateOnly From, DateOnly To, string? Error)
{
    /// <summary>
    /// 解析 ?from=&amp;to=。两个都不给就按 today 算本周一到周日；
    /// 只给一个算写错了，直接报错——猜一半的范围比报错更容易让人改错东西。
    /// </summary>
    public static LeaveQuery Parse(string? rawQuery, DateTime today)
    {
        DateOnly? from = null;
        DateOnly? to = null;

        if (!string.IsNullOrWhiteSpace(rawQuery))
        {
            foreach (var pair in rawQuery.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries))
            {
                var kv = pair.Split('=', 2);
                var key = WebUtility.UrlDecode(kv[0]);
                var value = kv.Length > 1 ? WebUtility.UrlDecode(kv[1]) : "";

                if (string.Equals(key, "from", StringComparison.OrdinalIgnoreCase))
                {
                    if (!TryDate(value, out var parsed))
                    {
                        return new(default, default, "from 要是 yyyy-MM-dd");
                    }

                    from = parsed;
                }
                else if (string.Equals(key, "to", StringComparison.OrdinalIgnoreCase))
                {
                    if (!TryDate(value, out var parsed))
                    {
                        return new(default, default, "to 要是 yyyy-MM-dd");
                    }

                    to = parsed;
                }
            }
        }

        if (from == null && to == null)
        {
            var day = DateOnly.FromDateTime(today);
            var monday = day.AddDays(-(((int)day.DayOfWeek + 6) % 7));
            return new(monday, monday.AddDays(6), null);
        }

        if (from == null || to == null)
        {
            return new(default, default, "from 和 to 要么都给，要么都不给");
        }

        return Checked(from.Value, to.Value);
    }

    internal static LeaveQuery Checked(DateOnly from, DateOnly to)
    {
        if (from > to)
        {
            return new(from, to, "from 不能晚于 to");
        }

        if (to.DayNumber - from.DayNumber > LeaveStore.MaxRangeDays)
        {
            return new(from, to, $"一次最多查 {LeaveStore.MaxRangeDays} 天");
        }

        return new(from, to, null);
    }

    private static bool TryDate(string value, out DateOnly date) =>
        DateOnly.TryParseExact(value, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out date);
}

/// <summary>
/// POST /leave 的请求体：一批人 × 一批日期 × 一个时段 × 一个原因。
/// 一次请求就是一次「发送请假请求」，不用像以前那样把整周拉下来改完再整体交回。
/// </summary>
public sealed record LeaveAddRequest(
    IReadOnlyList<string> Names,
    IReadOnlyList<DateOnly> Dates,
    LeavePeriod Period,
    string Reason,
    string? Error)
{
    public static LeaveAddRequest Parse(string body)
    {
        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(body);
        }
        catch (JsonException)
        {
            return Fail("body 不是合法的 JSON");
        }

        using (document)
        {
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                return Fail("body 要是一个对象");
            }

            if (!TryReadNames(root, out var names, out var nameError))
            {
                return Fail(nameError!);
            }

            if (!TryReadDates(root, out var dates, out var dateError))
            {
                return Fail(dateError!);
            }

            var period = LeavePeriod.Full;
            if (root.TryGetProperty("period", out var periodField) && periodField.ValueKind != JsonValueKind.Null)
            {
                if (periodField.ValueKind != JsonValueKind.String)
                {
                    return Fail("period 只能是 full、am 或 pm");
                }

                switch ((periodField.GetString() ?? "").ToLowerInvariant())
                {
                    case "full":
                    case "":
                        break;
                    case "am":
                        period = LeavePeriod.Am;
                        break;
                    case "pm":
                        period = LeavePeriod.Pm;
                        break;
                    default:
                        return Fail("period 只能是 full、am 或 pm");
                }
            }

            var rawReason = root.TryGetProperty("reason", out var reasonField) && reasonField.ValueKind == JsonValueKind.String
                ? reasonField.GetString()
                : "";
            var reason = LeaveReasons.Normalize(rawReason);
            if (rawReason is not (null or "") && reason.Length == 0)
            {
                return Fail("reason 只能是 sick、personal 或留空");
            }

            if (names.Count * dates.Count > LeaveStore.MaxItems)
            {
                return Fail($"一次最多 {LeaveStore.MaxItems} 条（{names.Count} 人 × {dates.Count} 天）");
            }

            return new LeaveAddRequest(names, dates, period, reason, null);
        }
    }

    private static LeaveAddRequest Fail(string error) => new([], [], LeavePeriod.Full, "", error);

    private static bool TryReadNames(JsonElement root, out IReadOnlyList<string> names, out string? error)
    {
        names = [];
        error = null;

        if (!root.TryGetProperty("names", out var field) || field.ValueKind != JsonValueKind.Array)
        {
            error = "names 要是一个数组";
            return false;
        }

        var list = new List<string>();
        foreach (var element in field.EnumerateArray())
        {
            if (element.ValueKind != JsonValueKind.String)
            {
                error = "names 里每一项都要是字符串";
                return false;
            }

            var name = (element.GetString() ?? "").Trim();
            if (name.Length == 0)
            {
                error = "名字不能为空";
                return false;
            }

            if (name.Length > LeaveStore.MaxNameLength)
            {
                error = $"名字最长 {LeaveStore.MaxNameLength} 字：{name}";
                return false;
            }

            if (!list.Contains(name, StringComparer.Ordinal))
            {
                list.Add(name);
            }
        }

        if (list.Count == 0)
        {
            error = "至少要有一个名字";
            return false;
        }

        if (list.Count > 50)
        {
            error = "一次最多 50 个人";
            return false;
        }

        names = list;
        return true;
    }

    private static bool TryReadDates(JsonElement root, out IReadOnlyList<DateOnly> dates, out string? error)
    {
        dates = [];
        error = null;

        if (!root.TryGetProperty("dates", out var field) || field.ValueKind != JsonValueKind.Array)
        {
            error = "dates 要是一个数组";
            return false;
        }

        var list = new List<DateOnly>();
        foreach (var element in field.EnumerateArray())
        {
            if (element.ValueKind != JsonValueKind.String ||
                !DateOnly.TryParseExact(element.GetString(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
            {
                error = "dates 里每一项都要是 yyyy-MM-dd";
                return false;
            }

            if (!list.Contains(date))
            {
                list.Add(date);
            }
        }

        if (list.Count == 0)
        {
            error = "至少要有一天";
            return false;
        }

        if (list.Count > LeaveStore.MaxRangeDays)
        {
            error = $"一次最多 {LeaveStore.MaxRangeDays} 天";
            return false;
        }

        dates = list;
        return true;
    }
}

/// <summary>DELETE /leave 的请求体：删掉一个人一天的请假。</summary>
public sealed record LeaveRemoveRequest(string Name, DateOnly Date, string? Error)
{
    public static LeaveRemoveRequest Parse(string body)
    {
        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(body);
        }
        catch (JsonException)
        {
            return new("", default, "body 不是合法的 JSON");
        }

        using (document)
        {
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                return new("", default, "body 要是一个对象");
            }

            var name = root.TryGetProperty("name", out var nameField) && nameField.ValueKind == JsonValueKind.String
                ? (nameField.GetString() ?? "").Trim()
                : "";
            if (name.Length == 0)
            {
                return new("", default, "要有 name");
            }

            if (!root.TryGetProperty("date", out var dateField) ||
                dateField.ValueKind != JsonValueKind.String ||
                !DateOnly.TryParseExact(dateField.GetString(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
            {
                return new(name, default, "date 要是 yyyy-MM-dd");
            }

            return new(name, date, null);
        }
    }
}

/// <summary>写请假、删请假的结果。</summary>
public readonly record struct LeaveReply(bool Ok, string? Error, int Count);
