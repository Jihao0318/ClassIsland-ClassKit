using System.Timers;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Styling;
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
public partial class LeaveToastWindow : Window
{
    private readonly System.Timers.Timer _tick = new(1000);
    private readonly int _totalSeconds;
    private int _leftSeconds;
    private bool _paused;

    public LeaveToastWindow()
    {
        InitializeComponent();
        _totalSeconds = 8;
        _leftSeconds = _totalSeconds;
        WireUp();
    }

    public LeaveToastWindow(IReadOnlyList<LeaveRecord> today, LeaveSettings settings)
    {
        InitializeComponent();

        _totalSeconds = Math.Clamp(settings.ToastSeconds, 3, 60);
        _leftSeconds = _totalSeconds;

        TitleText.Text = string.IsNullOrWhiteSpace(settings.ToastTitle) ? "今日请假" : settings.ToastTitle.Trim();
        NamesText.Text = today.Count == 0
            ? settings.AllClearText
            : string.Join("\n", today.Select(record =>
            {
                var reason = LeaveReasons.ToLabel(record.Reason);
                return reason.Length > 0 ? $"{record.Name}（{reason}）" : record.Name;
            }));

        ApplyAppearance(settings);
        WireUp();
    }

    /// <summary>尺寸按比例放大，外观固定成白色的 Windows 亚克力。</summary>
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
        RootBorder.CornerRadius = new CornerRadius(12 * scale);

        if (settings.ToastStyle == 0)
        {
            // 跟随岛上：用主窗口那层 SmokeFillColor，主题也跟着宿主走。
            RequestedThemeVariant = null;
            RootBorder.Background = TryGetThemeBrush("SmokeFillColorDefaultBrush")
                                    ?? new SolidColorBrush(Color.FromArgb(0xCC, 0x20, 0x20, 0x20));
        }
        else
        {
            // 白色亚克力：固定浅色主题，磨砂层叠一层半透明白。
            RequestedThemeVariant = ThemeVariant.Light;
            RootBorder.Background = new SolidColorBrush(Color.FromArgb(0xC2, 0xFF, 0xFF, 0xFF));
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
