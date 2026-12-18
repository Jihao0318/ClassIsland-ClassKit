namespace RemoteSpeak.Core;

/// <summary>
/// 弹出结果的提示文案。纯字符串处理，不依赖 ClassIsland 宿主，方便单测。
/// </summary>
public static class EjectNotice
{
    /// <summary>默认的弹出成功提示文字。</summary>
    public const string DefaultTemplate = "U盘已安全弹出，可以拔下。";

    /// <summary>成功提示的标题。</summary>
    public const string SuccessTitle = "U盘已弹出";

    /// <summary>失败提示的标题。</summary>
    public const string FailureTitle = "U盘弹出失败";

    /// <summary>
    /// 按模板生成成功提示的正文。
    /// </summary>
    /// <remarks>
    /// 模板里支持两个占位符：<c>{盘符}</c> 替换成实际弹出的盘符（多个用「、」连接），
    /// <c>{数量}</c> 替换成弹出的盘数量。模板留空时用 <see cref="DefaultTemplate"/>。
    /// </remarks>
    /// <param name="template">用户自定义的提示文字，可为空</param>
    /// <param name="drives">本次弹出的盘符</param>
    public static string Success(string? template, IReadOnlyList<string> drives)
    {
        var text = string.IsNullOrWhiteSpace(template) ? DefaultTemplate : template.Trim();
        var list = drives is { Count: > 0 } ? string.Join("、", drives) : "U盘";
        return text
            .Replace("{盘符}", list)
            .Replace("{数量}", (drives?.Count ?? 0).ToString());
    }

    /// <summary>
    /// 按失败结果生成失败提示的正文，形如 <c>F：有文件正在使用</c>。
    /// </summary>
    public static string Failure(IReadOnlyList<EjectResult> failed)
    {
        if (failed is null || failed.Count == 0) return "";

        return string.Join("；", failed.Select(x =>
            x.Drive + "：" + (string.IsNullOrWhiteSpace(x.Message) ? "未知原因" : x.Message)));
    }
}
