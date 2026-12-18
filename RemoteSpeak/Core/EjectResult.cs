namespace RemoteSpeak.Core;

/// <summary>
/// 一次弹出尝试的结果。
/// </summary>
/// <param name="Drive">盘符，如 <c>F:</c></param>
/// <param name="Label">卷标，读不到则为空串</param>
/// <param name="Success">是否弹出成功</param>
/// <param name="Message">失败原因；成功时为空串</param>
public readonly record struct EjectResult(string Drive, string Label, bool Success, string Message);
