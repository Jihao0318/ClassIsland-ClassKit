using System.Globalization;
using System.Net;
using System.Text.Json;
using RemoteSpeak.Models;

namespace RemoteSpeak.Services;

/// <summary>GET /leave 的查询串：要哪一段日期。解析失败时 <see cref="Error"/> 非空。</summary>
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

/// <summary>PUT /leave 的请求体：一段日期 + 这段日期的完整名单。解析失败时 <see cref="Error"/> 非空。</summary>
public sealed record LeavePutRequest(DateOnly From, DateOnly To, IReadOnlyList<LeaveRecord> Items, string? Error)
{
    public static LeavePutRequest Parse(string body)
    {
        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(body);
        }
        catch (JsonException)
        {
            return new(default, default, [], "body 不是合法的 JSON");
        }

        using (document)
        {
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                return new(default, default, [], "body 要是一个对象");
            }

            if (!TryReadDate(root, "from", out var from) || !TryReadDate(root, "to", out var to))
            {
                return new(default, default, [], "from 和 to 要是 yyyy-MM-dd");
            }

            if (!root.TryGetProperty("items", out var itemsField) || itemsField.ValueKind != JsonValueKind.Array)
            {
                return new(default, default, [], "items 要是一个数组，清空就传 []");
            }

            var items = new List<LeaveRecord>();
            foreach (var element in itemsField.EnumerateArray())
            {
                if (element.ValueKind != JsonValueKind.Object)
                {
                    return new(from, to, [], "items 里的每一项都要是对象");
                }

                var name = element.TryGetProperty("name", out var nameField) && nameField.ValueKind == JsonValueKind.String
                    ? (nameField.GetString() ?? "").Trim()
                    : "";
                if (name.Length == 0)
                {
                    return new(from, to, [], "items 里每一项都要有 name");
                }

                if (!TryReadDate(element, "date", out var date))
                {
                    return new(from, to, [], $"每一项的 date 要是 yyyy-MM-dd：{name}");
                }

                var period = LeavePeriod.Full;
                if (element.TryGetProperty("period", out var periodField) && periodField.ValueKind != JsonValueKind.Null)
                {
                    if (periodField.ValueKind != JsonValueKind.String)
                    {
                        return new(from, to, [], "period 只能是 full、am 或 pm");
                    }

                    switch ((periodField.GetString() ?? "").ToLowerInvariant())
                    {
                        case "full":
                        case "":
                            period = LeavePeriod.Full;
                            break;
                        case "am":
                            period = LeavePeriod.Am;
                            break;
                        case "pm":
                            period = LeavePeriod.Pm;
                            break;
                        default:
                            return new(from, to, [], "period 只能是 full、am 或 pm");
                    }
                }

                var reason = element.TryGetProperty("reason", out var reasonField) && reasonField.ValueKind == JsonValueKind.String
                    ? (reasonField.GetString() ?? "").Trim()
                    : "";

                items.Add(new LeaveRecord
                {
                    Name = name,
                    Date = date,
                    Period = period,
                    Reason = reason,
                });
            }

            var error = LeaveStore.Validate(from, to, items);
            return new(from, to, items, error);
        }
    }

    private static bool TryReadDate(JsonElement element, string property, out DateOnly date)
    {
        date = default;
        if (!element.TryGetProperty(property, out var field) || field.ValueKind != JsonValueKind.String)
        {
            return false;
        }

        return DateOnly.TryParseExact(field.GetString(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out date);
    }
}

/// <summary>PUT /leave 的处理结果。</summary>
public readonly record struct LeavePutReply(bool Ok, string? Error, int Count);
