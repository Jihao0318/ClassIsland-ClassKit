using CommunityToolkit.Mvvm.ComponentModel;

namespace RemoteSpeak.Models;

/// <summary>
/// 请假模块的全局设置：岛上的文案和上课播报的开关都在这儿。
/// 名单和请假记录不在这里，在 leaves.json。
/// </summary>
public partial class LeaveSettings : ObservableObject
{
    /// <summary>岛上那一行有人请假时的前缀。</summary>
    [ObservableProperty]
    private string _prefix = "请假:";

    /// <summary>
    /// 没人请假时岛上显示的文字，默认「全勤」。
    /// ClassIsland 的组件没内容会留一块空白，所以这里得有一行字撑着；留空就不显示。
    /// </summary>
    [ObservableProperty]
    private string _allClearText = "全勤";

    /// <summary>名字后面是否带病假/事假。</summary>
    [ObservableProperty]
    private bool _showReason = true;

    /// <summary>最多列几个名字，超出的折成「等 N 人」。</summary>
    [ObservableProperty]
    private int _maxNames = 6;

    /// <summary>上课播报请假的总开关。</summary>
    [ObservableProperty]
    private bool _announceEnabled;

    /// <summary>播报时名单用滚动条显示；关掉就用一行静态文本。</summary>
    [ObservableProperty]
    private bool _useRollingOverlay = true;

    /// <summary>朗读念几遍，1-5。</summary>
    [ObservableProperty]
    private int _announceTimes = 1;

    /// <summary>上午/下午的分界小时，按本机时间算，不读课表。</summary>
    [ObservableProperty]
    private int _noonBoundaryHour = 12;

    /// <summary>上课前多少分钟开始显示完整名单；上课后只显示姓氏。</summary>
    [ObservableProperty]
    private int _fullBeforeClassMinutes = 3;

    /// <summary>旧配置里字段缺失或被人手改成越界值时钳回来。</summary>
    public void FixUp()
    {
        Prefix = (Prefix ?? "").Trim();
        // 旧版本默认前缀是全角冒号，全角冒号后面自带一块空白；升级时统一换成半角。
        if (Prefix.Length == 0 || Prefix == "请假：")
        {
            Prefix = "请假:";
        }

        AllClearText = (AllClearText ?? "").Trim();
        MaxNames = Math.Clamp(MaxNames, 1, 20);
        AnnounceTimes = Math.Clamp(AnnounceTimes, 1, 5);
        NoonBoundaryHour = NoonBoundaryHour is >= 0 and <= 23 ? NoonBoundaryHour : 12;
        FullBeforeClassMinutes = Math.Clamp(FullBeforeClassMinutes, 0, 60);
        FullBeforeClassMinutes = Math.Clamp(FullBeforeClassMinutes, 0, 60);
    }
}
