namespace RemoteSpeak.Services;

/// <summary>
/// 岛上那一行什么时候完整显示、什么时候压成姓氏。
/// 完整窗口以打铃为中点：前半段在下课前、后半段在上课后，两边各占一半。
/// </summary>
public static class LeaveDisplayPolicy
{
    /// <param name="inClass">当前是不是上课状态。</param>
    /// <param name="untilNextClass">距离下一节上课还有多久（非上课时有效）。</param>
    /// <param name="sinceClassStart">本节已经上了多久（上课时有效）。</param>
    /// <param name="totalMinutes">完整显示的总分钟数，0 表示永远紧凑。</param>
    public static bool IsFullWindow(bool inClass, TimeSpan untilNextClass, TimeSpan sinceClassStart, int totalMinutes)
    {
        if (totalMinutes <= 0)
        {
            return false;
        }

        // 一半在铃前、一半在铃后。
        var half = TimeSpan.FromMinutes(totalMinutes / 2.0);
        return inClass
            ? sinceClassStart >= TimeSpan.Zero && sinceClassStart < half
            : untilNextClass > TimeSpan.Zero && untilNextClass <= half;
    }
}
