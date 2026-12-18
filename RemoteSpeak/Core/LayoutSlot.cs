namespace RemoteSpeak.Core;

/// <summary>
/// 时间表中的一个时间点，脱离 ClassIsland 宿主类型的轻量表示。
/// </summary>
/// <param name="TimeType">0 = 上课，1 = 课间休息，2 = 分割线，3 = 行动</param>
/// <param name="Start">开始时间</param>
/// <param name="End">结束时间</param>
public readonly record struct LayoutSlot(int TimeType, TimeSpan Start, TimeSpan End);
