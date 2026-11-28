using CommunityToolkit.Mvvm.ComponentModel;

namespace RemoteSpeak.Models;

/// <summary>
/// 请假组件的显示设置。每个摆到岛上的组件各存一份，和请假数据无关。
/// </summary>
public partial class LeaveComponentSettings : ObservableObject
{
    /// <summary>那一行的前缀。</summary>
    [ObservableProperty]
    private string _prefix = "请假：";

    /// <summary>是否在名字后面带上病假/事假。</summary>
    [ObservableProperty]
    private bool _showReason;

    /// <summary>最多列几个名字，超出的折成「等 N 人」。</summary>
    [ObservableProperty]
    private int _maxNames = 6;

    /// <summary>没人请假时显示「今日全勤」；关掉就整块不显示。</summary>
    [ObservableProperty]
    private bool _showAllClear = true;
}
