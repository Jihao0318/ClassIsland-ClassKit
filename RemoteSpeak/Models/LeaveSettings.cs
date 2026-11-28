using CommunityToolkit.Mvvm.ComponentModel;

namespace RemoteSpeak.Models;

/// <summary>
/// 请假模块的全局设置。名单和请假记录不在这里，在 leaves.json 里。
/// </summary>
public partial class LeaveSettings : ObservableObject
{
    /// <summary>每天第一次上课时朗读今天的请假名单。</summary>
    [ObservableProperty]
    private bool _announceEnabled;

    /// <summary>朗读念几遍，1-5。</summary>
    [ObservableProperty]
    private int _announceTimes = 1;

    /// <summary>上午/下午的分界小时，按本机时间算，不读课表。</summary>
    [ObservableProperty]
    private int _noonBoundaryHour = 12;

    /// <summary>旧配置里字段缺失或被人手改成越界值时钳回来。</summary>
    public void FixUp()
    {
        AnnounceTimes = Math.Clamp(AnnounceTimes, 1, 5);
        NoonBoundaryHour = NoonBoundaryHour is >= 0 and <= 23 ? NoonBoundaryHour : 12;
    }
}
