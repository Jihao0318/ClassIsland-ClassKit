using System.Timers;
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
    private readonly System.Timers.Timer _tick = new(1000);
    private readonly int _totalSeconds;
    private int _leftSeconds;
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

        // 请假那种要求「点我知道了才关」，就把右上角的叉去掉，换成右下角的按钮。
        AckButton.IsVisible = acknowledge;
        CloseButton.IsVisible = !acknowledge;
        AckButton.Click += (_, _) => Close();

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
        RootBorder.Padding = new Thickness(20 * scale, 14 * scale, 16 * scale, 18 * scale);
        RootBorder.BorderThickness = new Thickness(1);
        RootBorder.BoxShadow = BoxShadows.Parse("0 4 8 2 #48000000");

        if (settings.ToastStyle == 0)
        {
            // 岛不是亚克力：窗口只做透明，底色是一层带不透明度的实色 + 1px 描边 + 投影。
            TransparencyLevelHint = new[] { WindowTransparencyLevel.Transparent };
            RequestedThemeVariant = null;

            var look = ReadIslandLook();
            RootBorder.Background = look.Background;
            RootBorder.CornerRadius = new CornerRadius(look.CornerRadius);
            RootBorder.BorderBrush = TryGetThemeBrush("ControlElevationBorderBrush")
                                     ?? new SolidColorBrush(Colors.Black, 0.1);
        }
        else
        {
            // 白色亚克力：真磨砂，底色再盖一层足够实的白，不然字发飘。
            TransparencyLevelHint = new[] { WindowTransparencyLevel.AcrylicBlur };
            RequestedThemeVariant = ThemeVariant.Light;
            RootBorder.Background = new SolidColorBrush(Color.FromArgb(0xE8, 0xFF, 0xFF, 0xFF));
            RootBorder.CornerRadius = new CornerRadius(12 * scale);
            RootBorder.BorderBrush = new SolidColorBrush(Colors.Black, 0.10);
        }

        if (!settings.ToastAcrylic)
        {
            // 低对比度壁纸下磨砂反而糊字，关掉就是普通不透明窗。
            TransparencyLevelHint = new[] { WindowTransparencyLevel.None };
            var opaque = TryGetThemeBrush("SolidBackgroundFillColorBaseBrush")
                         ?? new SolidColorBrush(settings.ToastStyle == 0
                             ? Color.Parse("#FF202020")
                             : Color.Parse("#FFF3F3F3"));
            Background = opaque;
            RootBorder.Background = opaque;
        }
    }

    /// <summary>读主窗口上那层岛的当前外观：底色、不透明度、圆角。</summary>
    private (IBrush Background, double CornerRadius) ReadIslandLook()
    {
        var fallbackBrush = TryGetThemeBrush("SolidBackgroundFillColorSecondaryBrush")
                            ?? new SolidColorBrush(Color.FromArgb(0xCC, 0x20, 0x20, 0x20));

        var main = AppBase.Current?.MainWindow;
        if (main is null)
        {
            return (fallbackBrush, 12);
        }

        // 视觉树里找岛那层背景（ClassIsland 的 Border.line-background）
        var island = main.GetVisualDescendants()
            .OfType<Border>()
            .FirstOrDefault(border => border.Classes.Contains("line-background"));

        if (island == null)
        {
            return (fallbackBrush, 12);
        }

        var radius = island.CornerRadius.TopLeft;
        return (WithOpacity(island.Background ?? fallbackBrush, island.Opacity), radius > 0 ? radius : 12);
    }

    /// <summary>
    /// 岛是把 Opacity 设在整层 Border 上的；我们的 Border 里还有文字，
    /// 所以把不透明度乘进底色本身，别让字一起变淡。
    /// </summary>
    private static IBrush WithOpacity(IBrush brush, double opacity)
    {
        if (brush is ISolidColorBrush solid)
        {
            var color = solid.Color;
            var alpha = (byte)Math.Clamp(color.A * Math.Clamp(opacity, 0, 1), 0, 255);
            return new SolidColorBrush(Color.FromArgb(alpha, color.R, color.G, color.B), solid.Opacity);
        }

        return brush;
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
            _tick.Elapsed += OnTick;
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

    private void OnTick(object? sender, ElapsedEventArgs e)
    {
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
        Dispatcher.UIThread.Post(() =>
        {
            if (IsVisible)
            {
                Close();
            }
        });
    }

    private IBrush? TryGetThemeBrush(string key) =>
        this.TryFindResource(key, out var value) && value is IBrush brush ? brush : null;

    protected override void OnClosed(EventArgs e)
    {
        _tick.Stop();
        _tick.Elapsed -= OnTick;
        _tick.Dispose();
        base.OnClosed(e);
    }
}
