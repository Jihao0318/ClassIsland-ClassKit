using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.VisualTree;
using ClassIsland.Core;
using Avalonia.Threading;
using Avalonia.Animation;
using RemoteSpeak.Models;
using RemoteSpeak.Services;

namespace RemoteSpeak.Views;

/// <summary>
/// 右下角的请假提示窗：亚克力无边框、置顶、不占任务栏，停留几秒自己收。
/// 结构照 ConvenientText 的 UsbNotificationWindow：
/// ExtendClientArea + NoChrome + TransparencyLevelHint=AcrylicBlur，
/// 内容放在圆角 Border 里，标题栏自己画、自己接管拖动。
/// </summary>
public partial class ToastWindow : Window
{
    private readonly DispatcherTimer _tick = new() { Interval = TimeSpan.FromSeconds(1) };
    private readonly int _totalSeconds;
    private int _leftSeconds;
    private int _ackLeftSeconds;
    private int _peopleCount;
    private bool _paused;

    public ToastWindow()
    {
        InitializeComponent();
        _totalSeconds = 8;
        _leftSeconds = _totalSeconds;
        WireUp();
    }

    public ToastWindow(IReadOnlyList<LeaveRecord> today, LeaveSettings look, int? seconds = null, bool acknowledge = true)
        : this(
            string.IsNullOrWhiteSpace(look.ToastTitle) ? "今日请假" : look.ToastTitle.Trim(),
            today.Count == 0
                ? look.AllClearText
                : string.Join("\n", today.Select(record =>
                {
                    var reason = LeaveReasons.ToLabel(record.Reason);
                    return reason.Length > 0 ? $"{record.Name}（{reason}）" : record.Name;
                })),
            look,
            seconds,
            acknowledge)
    {
    }

    /// <summary>通用：任意标题 + 正文，外观沿用请假页那套设置。</summary>
    public ToastWindow(string title, string body, LeaveSettings look, int? seconds = null, bool acknowledge = false)
    {
        InitializeComponent();

        // 请假那种要求「点我知道了才关」，就把右上角的叉去掉，换成底部的动作栏。
        ActionBar.IsVisible = acknowledge;
        CloseButton.IsVisible = !acknowledge;
        AckButton.Click += (_, _) => Close();

        _peopleCount = body.Split('\n').Length;

        // 按钮先出来，但前几秒是灰的、点不动，按秒倒计时。
        _ackLeftSeconds = acknowledge ? Math.Clamp(look.ToastAckDelaySeconds, 0, 600) : 0;
        SetAckEnabled(_ackLeftSeconds <= 0);

        _totalSeconds = Math.Clamp(seconds ?? look.ToastSeconds, 3, 600);
        _leftSeconds = _totalSeconds;

        TitleText.Text = string.IsNullOrWhiteSpace(title) ? "提示" : title;
        NamesText.Text = body;

        ApplyAppearance(look);
        WireUp();
    }

    /// <summary>
    /// 尺寸按比例放大；配色两种来源：
    ///   跟随岛上 —— 直接从主窗口那层 Border.line-background 读出当前底色、不透明度、圆角；
    ///   白色亚克力 —— AcrylicBlur 上盖 91% 白。
    /// </summary>
    private void ApplyAppearance(LeaveSettings settings)
    {
        var scale = Math.Clamp(settings.ToastScale, 60, 250) / 100.0;

        Width = 380 * scale;
        MaxHeight = 360 * scale;

        TitleText.FontSize = 15 * scale;
        NamesText.FontSize = 14 * scale;
        NamesText.LineHeight = 22 * scale;
        CloseButton.Width = 28 * scale;
        CloseButton.Height = 28 * scale;
        CloseButton.FontSize = 12 * scale;
        // 上面留够：标题贴着圆角上沿会显得头重脚轻；下沿比上沿略小一点才顺眼。
        RootBorder.Padding = new Thickness(20 * scale, 16 * scale, 16 * scale, 12 * scale);

        // 标题和名单之间要留出和下面动作栏同一量级的呼吸感，之前写死 8 太挤。
        TitleBar.Margin = new Thickness(0, 0, 0, 14 * scale);

        // 动作栏的留白也要乘比例，否则窗口放大后这条线会挤到名单底下。
        ActionBar.Margin = new Thickness(0, 18 * scale, 0, 0);
        ActionBar.Padding = new Thickness(0, 12 * scale, 0, 0);

        // 按钮比正文小一档、不加粗：有底色再加粗会抢戏。
        AckButton.FontSize = 13 * scale;
        AckButton.FontWeight = FontWeight.Normal;
        AckButton.Padding = new Thickness(11 * scale, 5 * scale, 11 * scale, 5 * scale);
        AckButton.MinHeight = 32 * scale;
        AckButton.CornerRadius = new CornerRadius(4 * scale);

        AckHintText.FontSize = 12 * scale;
        AckHintText.Margin = new Thickness(0, 0, 12 * scale, 0);
        RootBorder.BorderThickness = new Thickness(1);
        RootBorder.BoxShadow = BoxShadows.Parse("0 4 8 2 #48000000");

        // 白色亚克力：真磨砂，底色再盖一层足够实的白，不然字发飘。
        TransparencyLevelHint = new[] { WindowTransparencyLevel.AcrylicBlur };
        RequestedThemeVariant = ThemeVariant.Light;
        RootBorder.Background = new SolidColorBrush(Color.FromArgb(0xE8, 0xFF, 0xFF, 0xFF));
        RootBorder.CornerRadius = new CornerRadius(12 * scale);
        RootBorder.BorderBrush = new SolidColorBrush(Colors.Black, 0.10);

        if (!settings.ToastAcrylic)
        {
            // 低对比度壁纸下磨砂反而糊字，关掉就是普通不透明窗。
            TransparencyLevelHint = new[] { WindowTransparencyLevel.None };
            var opaque = TryGetThemeBrush("SolidBackgroundFillColorBaseBrush")
                         ?? new SolidColorBrush(Color.Parse("#FFF3F3F3"));
            Background = opaque;
            RootBorder.Background = opaque;
        }
    }

    private void WireUp()
    {
        // 进场：淡入，稍微上浮一点
        this.Transitions = new Transitions
        {
            new DoubleTransition { Property = OpacityProperty, Duration = TimeSpan.FromMilliseconds(180) },
        };

        TitleBar.PointerPressed += (_, e) =>
        {
            if (e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
            {
                BeginMoveDrag(e);
            }
        };

        CloseButton.Click += (_, _) => Close();

        // 鼠标悬停时暂停倒计时，刚要看就收掉很烦
        RootBorder.PointerEntered += (_, _) => _paused = true;
        RootBorder.PointerExited += (_, _) => _paused = false;

        Opened += (_, _) =>
        {
            PlaceBottomRight();
            Opacity = 1;
            _tick.Tick += OnTick;
            _tick.Start();
        };

        SizeChanged += (_, _) => PlaceBottomRight();
    }

    /// <summary>贴右下角：按屏幕工作区和 DPI 缩放算像素位置。</summary>
    private void PlaceBottomRight()
    {
        var screen = Screens.ScreenFromWindow(this) ?? Screens.Primary;
        if (screen is null || Bounds.Width <= 0 || Bounds.Height <= 0)
        {
            return;
        }

        var area = screen.WorkingArea;
        var scaling = Math.Max(0.5, RenderScaling);
        var margin = (int)Math.Round(16 * scaling);
        var width = (int)Math.Round(Bounds.Width * scaling);
        var height = (int)Math.Round(Bounds.Height * scaling);

        Position = new PixelPoint(
            Math.Max(area.X, area.X + area.Width - width - margin),
            Math.Max(area.Y, area.Y + area.Height - height - margin));
    }

    /// <summary>
    /// 倒计时没走完之前按钮是灰的、点不动。倒计时写在左边的说明里，
    /// 按钮本身的字不变，宽度也就不会一秒一跳。
    /// </summary>
    private void SetAckEnabled(bool enabled)
    {
        AckButton.IsEnabled = enabled;
        AckHintText.Text = enabled
            ? $"{_peopleCount} 人请假"
            : $"{_peopleCount} 人请假 · {_ackLeftSeconds} 秒后可关闭";
    }

    private void OnTick(object? sender, EventArgs e)
    {
        if (_ackLeftSeconds > 0)
        {
            _ackLeftSeconds--;
            SetAckEnabled(_ackLeftSeconds <= 0);
        }

        if (_paused)
        {
            return;
        }

        _leftSeconds--;
        if (_leftSeconds > 0)
        {
            return;
        }

        _tick.Stop();
        Close();
    }

    private IBrush? TryGetThemeBrush(string key) =>
        this.TryFindResource(key, out var value) && value is IBrush brush ? brush : null;

    protected override void OnClosed(EventArgs e)
    {
        _tick.Stop();
        _tick.Tick -= OnTick;
        base.OnClosed(e);
    }
}