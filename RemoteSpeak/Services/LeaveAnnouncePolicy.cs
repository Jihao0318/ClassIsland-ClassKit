using RemoteSpeak.Models;

namespace RemoteSpeak.Services;

/// <summary>一次上课时要不要播报请假，取决于这几件事。</summary>
public sealed record LeaveAnnounceContext(
    bool SameSubjectAsPrevious,
    int TodayCount);

/// <summary>
/// 播报规则的纯函数部分：单独拎出来是为了能不装 ClassIsland 就跑断言。
/// </summary>
public static class LeaveAnnouncePolicy
{
    /// <summary>有人请假、且不是同课连堂，就值得反应；提醒和窗口各自再按开关决定。</summary>
    public static bool ShouldReact(LeaveAnnounceContext context) =>
        context.TodayCount > 0
        && !context.SameSubjectAsPrevious;

    /// <summary>
    /// 在课表的 Classes 里定位「本节」和「上一节」的下标。
    /// Classes 可能按时间点一一对齐（含课间），也可能只含上课项——两种都认，
    /// 认不出来就返回 null，让调用方当作「不是同一科」，宁可多播一次也不吞掉。
    /// </summary>
    /// <param name="classCount">Classes 的条数。</param>
    /// <param name="timeLayoutCount">时间表项数（含课间）。</param>
    /// <param name="workItemCount">时间表里上课项的条数。</param>
    /// <param name="index">当前时间表项下标。</param>
    /// <param name="workIndex">当前项之前的上课项条数（本节是第几节，0 基）。</param>
    public static (int Current, int Previous)? ResolveClassPositions(
        int classCount,
        int timeLayoutCount,
        int workItemCount,
        int index,
        int workIndex)
    {
        if (index <= 0 || workIndex <= 0)
        {
            return null;
        }

        if (classCount == timeLayoutCount && index < classCount)
        {
            return (index, index - 1);
        }

        if (classCount == workItemCount && workIndex < classCount)
        {
            return (workIndex, workIndex - 1);
        }

        return null;
    }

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
