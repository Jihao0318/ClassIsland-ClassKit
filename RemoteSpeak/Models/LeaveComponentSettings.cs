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

    /// <summary>
    /// 没人请假时显示的文本，默认「全勤」。留空就什么都不显示——
    /// ClassIsland 的组件在没内容时会留一块空白，所以这里得有一行字撑着。
    /// </summary>
    [ObservableProperty]
    private string _allClearText = "全勤";
}
