using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Animation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Threading;
using RemoteSpeak.Models;
using RemoteSpeak.Services;

namespace RemoteSpeak.Views;

/// <summary>
/// 右下角提示窗：无边框、亚克力、置顶、不占任务栏。
/// 请假那个（acknowledge）额外要两件事：除「我知道了」以外的区域点击穿透，
/// 按钮在最初几秒不出现，逼着人先看名单。
/// 计时全部跑在 UI 线程上（DispatcherTimer），不跨线程碰控件。
/// </summary>
public partial class ToastWindow : Window
{
    private const int GwlExStyle = -20;
    private const int WsExTransparent = 0x20;
    private const int WsExToolWindow = 0x80;
    private const int WsExNoActivate = 0x08000000;

    [StructLayout(LayoutKind.Sequential)]
    private struct Point32
    {
        public int X;
        public int Y;
    }

    [DllImport("user32.dll")]
    private static extern bool GetCursorPos(out Point32 point);

    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")]
    private static extern IntPtr GetWindowLongPtr(IntPtr hWnd, int index);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")]
    private static extern IntPtr SetWindowLongPtr(IntPtr hWnd, int index, IntPtr value);

    private readonly DispatcherTimer _tick = new() { Interval = TimeSpan.FromSeconds(1) };
    private readonly DispatcherTimer _poll = new() { Interval = TimeSpan.FromMilliseconds(50) };

    private int _totalSeconds;
    private int _leftSeconds;
    private int _ackLeftSeconds;
    private bool _paused;
    private bool _clickThrough;
    private IntPtr _hwnd;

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

        _totalSeconds = Math.Clamp(seconds ?? look.ToastSeconds, 3, 3600);
        _leftSeconds = _totalSeconds;

        // 请假：没有叉，用右下角的「我知道了」，前几秒连按钮都不给。
        // 远程喊话：保留右上角的叉，正常交互。
        _clickThrough = acknowledge;
        CloseButton.IsVisible = !acknowledge;
        AckButton.IsVisible = acknowledge;

        if (acknowledge)
        {
            var delay = Math.Clamp(look.ToastAckDelaySeconds, 0, 600);
            AckButton.Click += (_, _) => Close();

            // 按钮先出来，但前几秒是灰的、点不动，按秒倒计时。
            _ackLeftSeconds = delay;
            SetAckEnabled(delay <= 0);
        }

        TitleText.Text = string.IsNullOrWhiteSpace(title) ? "提示" : title;
        NamesText.Text = body;

        ApplyAppearance(look);
        WireUp();
    }

    /// <summary>
    /// 白色亚克力：窗体的 AcrylicBlur 提供磨砂，圆角 Border 铺一层 Fluent 的
    /// AcrylicBackgroundFillColorDefaultBrush（浅色主题下就是那层半透明白），
    /// 再补 1px 描边和投影。颜色全部来自主题资源，不写死色值。
    /// </summary>
    private void ApplyAppearance(LeaveSettings settings)
    {
        var scale = Math.Clamp(settings.ToastScale, 60, 250) / 100.0;

        // 宽度按内容算：名字越长越宽，短就窄一点；上限卡住后由 TextBlock 折行。
        var lines = NamesText.Text?.Split('\n') ?? [];
        var longest = lines.Length == 0 ? 0 : lines.Max(line => line.Length);
        var namesWidth = Math.Clamp(longest * 14.0, 110, 240);
        var titleWidth = (TitleText.Text?.Length ?? 0) * 15.0;
        var need = Math.Max(titleWidth, namesWidth + (AckButton.IsVisible ? 150 + 12 : 0));

        Width = Math.Clamp(need + 34, 230, 420) * scale;
        MaxHeight = 400 * scale;

        TitleText.FontSize = 15 * scale;
        NamesText.FontSize = 14 * scale;
        NamesText.LineHeight = 22 * scale;
        CloseButton.Width = 28 * scale;
        CloseButton.Height = 28 * scale;
        CloseButton.FontSize = 12 * scale;

        // 「我知道了」按 1.0 版的比例整体放大：字号、内边距、圆角一起走，别只放大盒子。
        AckButton.FontSize = 13 * scale;
        AckButton.Padding = new Thickness(20 * scale, 8 * scale, 20 * scale, 8 * scale);
        AckButton.CornerRadius = new CornerRadius(6 * scale);
        // 固定宽度：倒计时每秒换一次字数，不定宽的话按钮左右会一直抖。
        AckButton.Width = 150 * scale;
        AckButton.Margin = new Thickness(0, 12 * scale, 0, 0);

        RootBorder.Padding = new Thickness(16 * scale, 14 * scale, 16 * scale, 16 * scale);
        RootBorder.CornerRadius = new CornerRadius(12 * scale);
        RootBorder.BorderThickness = new Thickness(1);

        TransparencyLevelHint = new[] { WindowTransparencyLevel.AcrylicBlur };
        RequestedThemeVariant = ThemeVariant.Light;

        RootBorder.Background = TryGetThemeBrush("AcrylicBackgroundFillColorDefaultBrush")
                                ?? new SolidColorBrush(Color.FromArgb(0xE8, 0xFF, 0xFF, 0xFF));
        RootBorder.BorderBrush = TryGetThemeBrush("CardStrokeColorDefaultBrush")
                                 ?? new SolidColorBrush(Colors.Black, 0.08);
        RootBorder.BoxShadow = BoxShadows.Parse("0 4 8 2 #48000000");
    }

    private void WireUp()
    {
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

        // 只有不穿透的窗口才收得到鼠标事件；穿透的那种靠轮询判断。
        if (!_clickThrough)
        {
            RootBorder.PointerEntered += (_, _) => _paused = true;
            RootBorder.PointerExited += (_, _) => _paused = false;
        }

        Opened += (_, _) =>
        {
            PlaceBottomRight();
            Opacity = 1;

            _tick.Tick += OnTick;
            _tick.Start();

            if (_clickThrough)
            {
                _hwnd = TryGetPlatformHandle()?.Handle ?? IntPtr.Zero;
                _poll.Tick += OnPoll;
                _poll.Start();
            }
        };

        SizeChanged += (_, _) => PlaceBottomRight();
    }

    /// <summary>
    /// 穿透状态下窗口收不到鼠标事件，所以自己看光标：
    /// 压到「我知道了」上就临时取消穿透，让那一下点得中；其余位置一直穿透。
    /// 每次都重新写一遍样式：Avalonia 显示窗口时会重设扩展样式，缓存状态会失真。
    /// </summary>
    private void OnPoll(object? sender, EventArgs e)
    {
        if (!IsVisible)
        {
            return;
        }

        try
        {
            if (_hwnd == IntPtr.Zero)
            {
                _hwnd = TryGetPlatformHandle()?.Handle ?? IntPtr.Zero;
            }

            // 倒计时期间按钮点不动，就别为它取消穿透，让点击落到下面的窗口去。
            var overButton = AckButton.IsVisible && AckButton.IsEnabled && IsUnderCursor(AckButton);
            SetClickThrough(!overButton);
        }
        catch (Exception)
        {
            // 轮询出问题就当没穿透，别把窗口卡死。
        }
    }

    private void SetClickThrough(bool enabled)
    {
        if (_hwnd == IntPtr.Zero)
        {
            return;
        }

        try
        {
            var style = GetWindowLongPtr(_hwnd, GwlExStyle).ToInt64();
            var target = enabled
                ? style | WsExTransparent | WsExToolWindow | WsExNoActivate
                : style & ~WsExTransparent;

            if (target != style)
            {
                SetWindowLongPtr(_hwnd, GwlExStyle, new IntPtr(target));
            }
        }
        catch (Exception)
        {
            // 拿不到句柄或系统不让改：窗口退化成普通窗口，不影响显示。
        }
    }

    private static bool IsUnderCursor(Control control)
    {
        if (!control.IsVisible || control.Bounds.Width <= 0 || control.Bounds.Height <= 0)
        {
            return false;
        }

        if (!GetCursorPos(out var cursor))
        {
            return false;
        }

        var topLeft = control.PointToScreen(new Point(0, 0));
        var bottomRight = control.PointToScreen(new Point(control.Bounds.Width, control.Bounds.Height));

        // 留 2px 余量，贴着边点也算在里面。
        return cursor.X >= topLeft.X - 2 && cursor.X <= bottomRight.X + 2
            && cursor.Y >= topLeft.Y - 2 && cursor.Y <= bottomRight.Y + 2;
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

    /// <summary>倒计时没走完之前，按钮是灰的、点不动。</summary>
    private void SetAckEnabled(bool enabled)
    {
        AckButton.IsEnabled = enabled;
        AckButton.Content = enabled ? "我知道了" : $"我知道了（{_ackLeftSeconds}）";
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

        _poll.Stop();
        _poll.Tick -= OnPoll;

        base.OnClosed(e);
    }
}