using System.Text.Json.Serialization;

namespace RemoteSpeak.Models;

/// <summary>
/// 请假原因的取值。只认病假和事假，界面上不给自定义。
/// 存的是短码，显示和朗读时再转成中文。
/// </summary>
public static class LeaveReasons
{
    public const string Sick = "sick";
    public const string Personal = "personal";

    /// <summary>旧数据里可能存着中文，读进来先统一成短码。</summary>
    public static string Normalize(string? reason) => reason?.Trim() switch
    {
        Sick or "病假" => Sick,
        Personal or "事假" => Personal,
        _ => "",
    };

    /// <summary>岛上显示的括号里的字。</summary>
    public static string ToLabel(string? reason) => Normalize(reason) switch
    {
        Sick => "病假",
        Personal => "事假",
        _ => "",
    };

    /// <summary>朗读时接在名字后面的「因病」「因事」。</summary>
    public static string ToSpeech(string? reason) => Normalize(reason) switch
    {
        Sick => "因病",
        Personal => "因事",
        _ => "",
    };
}

/// <summary>一次请假覆盖的时段。</summary>
public enum LeavePeriod
{
    /// <summary>全天</summary>
    Full,

    /// <summary>只在上午</summary>
    Am,

    /// <summary>只在下午</summary>
    Pm,
}

/// <summary>
/// 一条请假记录：一个人 + 一天 + 一个时段。
/// 连续几天或一周只请某几天，就是同一个人的多条记录，不存区间——
/// 改期、删掉其中一天都只是删一行，不用处理区间拆分。
/// </summary>
public sealed class LeaveRecord
{
    public string Name { get; set; } = "";

    /// <summary>请假日期，JSON 里是 yyyy-MM-dd。</summary>
    public DateOnly Date { get; set; }

    public LeavePeriod Period { get; set; } = LeavePeriod.Full;

    /// <summary>请假原因：<see cref="LeaveReasons.Sick"/>、<see cref="LeaveReasons.Personal"/> 或空。</summary>
    public string Reason { get; set; } = "";
}

/// <summary>leaves.json 的根。名单和请假放一起，一个文件就是全部数据。</summary>
public sealed class LeaveDocument
{
    public int Version { get; set; } = 1;

    public List<LeaveRecord> Leaves { get; set; } = [];
}
