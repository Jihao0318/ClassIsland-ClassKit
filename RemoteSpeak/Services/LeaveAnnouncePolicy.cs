using RemoteSpeak.Models;

namespace RemoteSpeak.Services;

/// <summary>一次上课时要不要播报请假，取决于这几件事。</summary>
public sealed record LeaveAnnounceContext(
    bool Enabled,
    bool SameSubjectAsPrevious,
    int TodayCount);

/// <summary>
/// 播报规则的纯函数部分：单独拎出来是为了能不装 ClassIsland 就跑断言。
/// </summary>
public static class LeaveAnnouncePolicy
{
    /// <summary>总开关打开、确实有人请假、且不是同课连堂，才播。</summary>
    public static bool ShouldAnnounce(LeaveAnnounceContext context) =>
        context.Enabled
        && context.TodayCount > 0
        && !context.SameSubjectAsPrevious;

    /// <summary>
    /// 朗读稿：今天张三因病、李四因事请假。没人请假返回空串。
    /// 不报人数——报一遍人数再报一遍名字，等于同一件事说两遍。
    /// </summary>
    public static string BuildSpeech(IReadOnlyList<LeaveRecord> today)
    {
        if (today.Count == 0)
        {
            return "";
        }

        var people = today.Select(r => r.Name + LeaveReasons.ToSpeech(r.Reason));
        return $"今天{string.Join("、", people)}请假。";
    }
}
