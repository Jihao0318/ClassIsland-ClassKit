using System.Diagnostics;
using System.IO;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Threading;
using FluentAvalonia.UI.Controls;
using ClassIsland.Core.Attributes;
using ClassIsland.Core.Abstractions.Controls;
using ClassIsland.Core.Enums.SettingsWindow;
using ClassIsland.Shared;
using RemoteSpeak.Models;
using RemoteSpeak.Services;

namespace RemoteSpeak.Views.SettingsPages;

/// <summary>
/// 插件入口页：只放公共的东西——HTTP 服务、访问 Token、接口说明、日志，
/// 以及跳去「远程喊话」「请假名单」两个功能页的卡片。
/// </summary>
[Group(SettingsGroupIds.Group)]
[SettingsPageInfo(
    "seewo.remotespeak.settings",
    "服务",
    "\uE4D0",
    "\uE4D0",
    SettingsPageCategory.External)]
public partial class RemoteSpeakSettingsPage : SettingsPageBase
{
    private SpeakState State => IAppHost.GetService<SpeakState>();

    private RequestLog Log => IAppHost.GetService<RequestLog>();

    public Settings Settings => IAppHost.GetService<Plugin>().Settings;

    public string AboutText =>
        $"班级管理\n版本：{IAppHost.GetService<Plugin>().Info.Manifest.Version}\n" +
        $"把网页、脚本发来的文字用 ClassIsland 的提醒画面和语音引擎播出来，再把每天的请假名单挂到主界面上。";

    public RemoteSpeakSettingsPage()
    {
        InitializeComponent();
        DataContext = this;
    }

    protected override void OnAttachedToVisualTree(Avalonia.VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        State.StatusChanged += OnStatusChanged;
        Log.Changed += OnLogChanged;
        RefreshStatus();
        RefreshLog();
    }

    protected override void OnDetachedFromVisualTree(Avalonia.VisualTreeAttachmentEventArgs e)
    {
        State.StatusChanged -= OnStatusChanged;
        Log.Changed -= OnLogChanged;
        base.OnDetachedFromVisualTree(e);
    }

    private void OnStatusChanged(object? sender, EventArgs e)
    {
        // 状态是在线程池上改的，回到 UI 线程才能动控件。
        Dispatcher.UIThread.Post(RefreshStatus);
    }

    private void OnLogChanged(object? sender, EventArgs e)
    {
        Dispatcher.UIThread.Post(RefreshLog);
    }

    private void RefreshStatus()
    {
        StatusTextBlock.Text = State.IsRunning
            ? $"正在监听 {State.Address}"
            : Settings.HttpServiceEnabled ? "未监听" : "已关闭";
        ErrorTextBlock.Text = State.LastError;
        ErrorTextBlock.IsVisible = State.LastError.Length > 0;
    }

    private async void ButtonAddToken_OnClick(object? sender, RoutedEventArgs e)
    {
        var box = new TextBox
        {
            Text = $"Token {Settings.Tokens.Count + 1}",
            Watermark = "Token 名称",
            MinWidth = 260,
        };

        var dialog = new ContentDialog
        {
            Title = "新增 Token",
            Content = box,
            PrimaryButtonText = "添加",
            CloseButtonText = "取消",
            DefaultButton = ContentDialogButton.Primary,
        };

        if (await dialog.ShowAsync() != ContentDialogResult.Primary)
        {
            return;
        }

        var name = box.Text?.Trim();
        Settings.Tokens.Add(new ApiToken
        {
            Name = string.IsNullOrWhiteSpace(name) ? $"Token {Settings.Tokens.Count + 1}" : name,
            Value = ApiToken.NewValue(),
        });
    }

    private async void ButtonDeleteToken_OnClick(object? sender, RoutedEventArgs e)
    {
        if (sender is not Button { DataContext: ApiToken token })
        {
            return;
        }

        var dialog = new ContentDialog
        {
            Title = "删除 Token",
            Content = $"确定删除「{token.Name}」吗？删除后使用这个 Token 的调用方会立刻被拒绝。",
            PrimaryButtonText = "删除",
            CloseButtonText = "取消",
            DefaultButton = ContentDialogButton.Close,
        };

        if (await dialog.ShowAsync() == ContentDialogResult.Primary)
        {
            Settings.Tokens.Remove(token);
        }
    }

    private void ButtonCopyToken_OnClick(object? sender, RoutedEventArgs e)
    {
        if (sender is Button { DataContext: ApiToken token })
        {
            _ = CopyAsync(token.Value);
        }
    }

    private async Task CopyAsync(string text)
    {
        var clipboard = TopLevel.GetTopLevel(this)?.Clipboard;
        if (clipboard != null)
        {
            await clipboard.SetTextAsync(text);
        }
    }

    private void RefreshLog()
    {
        var entries = Log.Snapshot();
        LogItemsControl.ItemsSource = entries;
        LogEmptyTextBlock.IsVisible = entries.Count == 0;
        LogCountTextBlock.Text = entries.Count == 0 ? "暂无记录" : $"共 {entries.Count} 条";
        LogHintTextBlock.Text = LogHint;
    }

    private const string LogHint =
        "画面和朗读是两码事：这里只记插件自己看得见的——请求被拒、发送提醒时抛的异常、监听中断与重绑失败。"
        + "Edge TTS 连不上、429、语音生成超时都发生在宿主的语音服务里，ISpeechService 不会把失败回调给插件，"
        + "那部分要点「打开 ClassIsland 日志目录」去宿主的日志里查。";

    private void ButtonClearLog_OnClick(object? sender, RoutedEventArgs e) => Log.Clear();

    private void ButtonOpenLog_OnClick(object? sender, RoutedEventArgs e)
    {
        // 还没出过错就没有这个文件，那时打开它所在的文件夹。
        Open(File.Exists(Log.FilePath) ? Log.FilePath : Path.GetDirectoryName(Log.FilePath) ?? Log.FilePath);
    }

    private void ButtonOpenHostLogs_OnClick(object? sender, RoutedEventArgs e) =>
        Open(ClassIsland.Core.CommonDirectories.AppLogFolderPath);

    private void Open(string path)
    {
        try
        {
            Process.Start(new ProcessStartInfo { FileName = path, UseShellExecute = true });
        }
        catch (Exception ex)
        {
            // 打不开也要说清楚，别让人对着没反应的按钮猜。
            LogHintTextBlock.Text = $"打不开 {path}：{ex.Message}";
        }
    }

    private async void ButtonCopyExample_OnClick(object? sender, RoutedEventArgs e)
    {
        var clipboard = TopLevel.GetTopLevel(this)?.Clipboard;
        if (clipboard == null)
        {
            return;
        }

        var token = Settings.Tokens.FirstOrDefault(t => t.Enabled && t.Value.Length > 0)?.Value ?? "";
        await clipboard.SetTextAsync(CallExample.Build(Settings.HttpPort, token, Settings.SnapshotEnabled));
    }
}
