namespace RemoteSpeak.Core;

/// <summary>
/// 连堂判定。
/// </summary>
/// <remarks>
/// 两个入口：
/// <list type="bullet">
/// <item><see cref="IsMidConsecutiveClass"/>：站在「课间」时的判定，给行动内部用。</item>
/// <item><see cref="IsDoubleLesson"/>：完整判定，覆盖「正在上课」和「课间」两种状态，
/// 语义对齐 ExtraIsland 的「下节课连堂」规则，给规则集用。</item>
/// </list>
/// 找「下一节」必须用 <c>End &gt; now</c>，不能用 <c>Start &gt; now</c>：
/// 连堂时下一节可能已经开始（StartTime &lt;= now），用 Start 会漏掉它。
/// </remarks>
public static class ConsecutiveClassLogic
{
    /// <summary>
    /// 当前是否处在连堂的课间（即：弹 U 盘应该跳过）。
    /// </summary>
    public static bool IsMidConsecutiveClass(
        IReadOnlyList<LayoutSlot> layouts,
        IReadOnlyList<string?> subjectNameByClassIndex,
        TimeSpan now,
        TimeSpan maxBreakGap)
    {
        if (!TryGetNeighbourClasses(layouts, now, out var prev, out var next)) return false;
        return IsSameSubject(subjectNameByClassIndex, prev.ClassIndex, next.ClassIndex)
               && next.Start - prev.End <= maxBreakGap;
    }

    /// <summary>
    /// 是否连堂。语义对齐 ExtraIsland 的「下节课连堂」：
    /// 上课时比当前科目和下一节科目，课间时比刚结束的和即将开始的。
    /// </summary>
    /// <param name="isInClass">当前是否正在上课</param>
    /// <param name="currentSubjectName">当前科目名（上课时有效）</param>
    /// <param name="nextSubjectName">下一节课科目名</param>
    public static bool IsDoubleLesson(
        bool isInClass,
        string? currentSubjectName,
        string? nextSubjectName,
        IReadOnlyList<LayoutSlot> layouts,
        IReadOnlyList<string?> subjectNameByClassIndex,
        TimeSpan now,
        TimeSpan maxBreakGap)
    {
        var classes = layouts.Where(x => x.TimeType == 0).ToList();

        if (isInClass)
        {
            // 上课时：当前这节 vs 后来那节
            var index = classes.FindIndex(x => x.Start <= now && now < x.End);
            if (index < 0 || index + 1 >= classes.Count) return false;

            if (string.IsNullOrEmpty(currentSubjectName) || string.IsNullOrEmpty(nextSubjectName)) return false;
            if (!SubjectEquals(currentSubjectName, nextSubjectName)) return false;

            var gap = classes[index + 1].Start - classes[index].End;
            return gap <= maxBreakGap;
        }

        if (!TryGetNeighbourClasses(layouts, now, out var prev, out var next)) return false;
        return IsSameSubject(subjectNameByClassIndex, prev.ClassIndex, next.ClassIndex)
               && next.Start - prev.End <= maxBreakGap;
    }

    static bool TryGetNeighbourClasses(
        IReadOnlyList<LayoutSlot> layouts, TimeSpan now,
        out ClassSlot prev, out ClassSlot next)
    {
        ClassSlot? found = null, following = null;
        var classIndex = 0;

        foreach (var item in layouts)
        {
            if (item.TimeType != 0) continue;

            if (item.End <= now)
                found = new ClassSlot(classIndex, item.Start, item.End);
            else if (following is null)
                following = new ClassSlot(classIndex, item.Start, item.End);

            classIndex++;
        }

        prev = found ?? default;
        next = following ?? default;
        return found is not null && following is not null;
    }

    static bool IsSameSubject(IReadOnlyList<string?> names, int a, int b)
    {
        var before = NameOf(names, a);
        var after = NameOf(names, b);
        return !string.IsNullOrEmpty(before) && SubjectEquals(before, after);
    }

    static bool SubjectEquals(string? a, string? b)
        => !string.IsNullOrEmpty(a) && string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    static string? NameOf(IReadOnlyList<string?> names, int index)
        => index >= 0 && index < names.Count ? names[index] : null;

    readonly record struct ClassSlot(int ClassIndex, TimeSpan Start, TimeSpan End);
}
