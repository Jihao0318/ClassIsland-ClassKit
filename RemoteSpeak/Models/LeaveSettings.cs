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

    /// <summary>上课播报请假的总开关（提醒 + 右下角窗口）。</summary>
    [ObservableProperty]
    private bool _announceEnabled;

    /// <summary>播报时是否出声；关掉只弹提醒和窗口，不念。</summary>
    [ObservableProperty]
    private bool _announceSpeechEnabled = true;


    /// <summary>朗读念几遍，1-5。</summary>
    [ObservableProperty]
    private int _announceTimes = 1;

    /// <summary>上午/下午的分界小时，按本机时间算，不读课表。</summary>
    [ObservableProperty]
    private int _noonBoundaryHour = 12;

    /// <summary>播报时在右下角弹一个提示窗（和中间的提醒并存）。</summary>
    [ObservableProperty]
    private bool _toastEnabled = true;

    /// <summary>提示窗停留多少秒后自动收起。</summary>
    [ObservableProperty]
    private int _toastSeconds = 45;

    /// <summary>提示窗标题。</summary>
    [ObservableProperty]
    private string _toastTitle = "今日请假";


    /// <summary>提示窗显示比例（百分比），100 = 宽 380。</summary>
    [ObservableProperty]
    private int _toastScale = 160;

    /// <summary>提示窗是否用亚克力磨砂；关掉就是不透明窗。</summary>
    [ObservableProperty]
    private bool _toastAcrylic = true;

    /// <summary>「我知道了」出现后先灰几秒才能点，这段时间强制看。</summary>
    [ObservableProperty]
    private int _toastAckDelaySeconds = 10;


    /// <summary>估算请假正文停留时长用的语速（字/秒），和远程喊话那套分开。</summary>
    [ObservableProperty]
    private double _wordsPerSecond = 4.5;

    /// <summary>请假提醒正文最长显示多少秒。</summary>
    [ObservableProperty]
    private int _maxDurationSeconds = 120;

    /// <summary>按字数估算正文该停留多久，跟远程喊话那套算法一致，但参数是自己的。</summary>
    public TimeSpan EstimateOverlayDuration(string text, int times = 1)
    {
        var seconds = text.Length * Math.Max(times, 1) / WordsPerSecond + 2;
        return TimeSpan.FromSeconds(Math.Min(Math.Max(seconds, 3), MaxDurationSeconds));
    }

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
        WordsPerSecond = WordsPerSecond is > 0.5 and < 50 ? WordsPerSecond : 4.5;
        MaxDurationSeconds = Math.Clamp(MaxDurationSeconds, 5, 600);
        // 按钮还灰着窗口就自己关了，等于永远点不到：停留时间必须比倒计时长。
        ToastAckDelaySeconds = Math.Clamp(ToastAckDelaySeconds, 0, 597);
        ToastSeconds = Math.Clamp(ToastSeconds, ToastAckDelaySeconds + 3, 600);
        ToastScale = Math.Clamp(ToastScale, 60, 250);
        ToastAckDelaySeconds = Math.Clamp(ToastAckDelaySeconds, 0, 600);
        ToastTitle = string.IsNullOrWhiteSpace(ToastTitle) ? "今日请假" : ToastTitle.Trim();
    }
}
