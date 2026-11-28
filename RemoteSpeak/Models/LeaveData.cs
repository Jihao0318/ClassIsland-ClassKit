using System.Text.Json.Serialization;

namespace RemoteSpeak.Models;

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

    /// <summary>病假/事假之类，岛上默认不显示。</summary>
    public string Reason { get; set; } = "";
}

/// <summary>leaves.json 的根。名单和请假放一起，一个文件就是全部数据。</summary>
public sealed class LeaveDocument
{
    public int Version { get; set; } = 1;

    /// <summary>全班名字，只用于手机端渲染勾选列表，不参与校验。</summary>
    public List<string> Students { get; set; } = [];

    public List<LeaveRecord> Leaves { get; set; } = [];
}
