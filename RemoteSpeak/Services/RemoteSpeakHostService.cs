using System.Text.Json;
using ClassIsland.Core.Abstractions.Services;
using Microsoft.Extensions.Hosting;
using RemoteSpeak.Models;

namespace RemoteSpeak.Services;

/// <summary>
/// 把 <see cref="RemoteSpeakServer"/> 挂到宿主生命周期上，并让端口、Token、总开关在设置里改完立刻生效。
/// 服务起不来只记录原因给设置页看，绝不把插件本身拖崩。
/// </summary>
public sealed class RemoteSpeakHostService : IHostedService, IDisposable
{
    private readonly SpeakState _state;
    private readonly Settings _settings;
    private readonly RequestLog _log;
    private readonly CameraSnapshotter _camera;
    private readonly LeaveStore _leaves;
    private readonly IExactTimeService _exactTime;
    private readonly RemoteSpeakServer _server;
    private readonly object _sync = new();

    public RemoteSpeakHostService(
        SpeakState state,
        Settings settings,
        RequestLog log,
        CameraSnapshotter camera,
        LeaveStore leaves,
        IExactTimeService exactTime)
    {
        _state = state;
        _settings = settings;
        _log = log;
        _camera = camera;
        _leaves = leaves;
        _exactTime = exactTime;
        _server = new RemoteSpeakServer(
            Speak,
            log,
            Capture,
            GetLeave,
            AddLeave,
            RemoveLeave,
            () => _exactTime.GetCurrentLocalDateTime());
        // 后台自己恢复（重绑定成功、监听中断）也要反映到设置页，不能只在改设置时更新一次。
        _server.Changed += (_, _) => _state.SetStatus(_server.Address, _server.LastError);
    }

    public Task StartAsync(CancellationToken cancellationToken)
    {
        _settings.PropertyChanged += OnSettingsPropertyChanged;
        Apply();
        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken cancellationToken)
    {
        _settings.PropertyChanged -= OnSettingsPropertyChanged;
        lock (_sync)
        {
            _server.Stop();
        }

        return Task.CompletedTask;
    }

    public void Dispose()
    {
        _settings.PropertyChanged -= OnSettingsPropertyChanged;
        lock (_sync)
        {
            _server.Dispose();
        }
    }

    private void OnSettingsPropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(Settings.LogRequests))
        {
            // 记不记正常请求不关监听的事，改完下一条请求就照新值走。
            _log.LogRequests = _settings.LogRequests;
            return;
        }

        if (e.PropertyName is not (nameof(Settings.HttpServiceEnabled) or nameof(Settings.HttpPort) or nameof(Settings.Tokens)
                                   or nameof(Settings.SnapshotEnabled)))
        {
            return;
        }

        // 绑定回调整个跑在 UI 线程上，重监听涉及关旧监听器，挪到线程池去做。
        Task.Run(Apply);
    }

    private void Apply()
    {
        lock (_sync)
        {
            _log.LogRequests = _settings.LogRequests;
            string error;
            if (!_settings.HttpServiceEnabled)
            {
                _server.Stop();
                error = string.Empty;
            }
            else
            {
                // 先停再起，端口、Token、取景开关一起按最新值生效。
                _server.Stop();
                error = _server.Start(_settings.HttpPort, _settings.Tokens, _settings.SnapshotEnabled) ?? string.Empty;
            }

            _state.SetStatus(_server.Address, error);
        }
    }

    /// <summary>请假读取：这段日期的记录 + 全班名单，拼成手机端直接渲染的 JSON。</summary>
    private string GetLeave(DateOnly from, DateOnly to)
    {
        var items = _leaves.ForRange(from, to).Select(r => new
        {
            name = r.Name,
            date = r.Date.ToString("yyyy-MM-dd"),
            period = r.Period switch
            {
                LeavePeriod.Am => "am",
                LeavePeriod.Pm => "pm",
                _ => "full",
            },
            reason = r.Reason,
        });

        var today = DateOnly.FromDateTime(_exactTime.GetCurrentLocalDateTime());
        return JsonSerializer.Serialize(new
        {
            ok = true,
            from = from.ToString("yyyy-MM-dd"),
            to = to.ToString("yyyy-MM-dd"),
            today = today.ToString("yyyy-MM-dd"),
            items,
        });
    }

    /// <summary>一次请求写一批人 × 一批天。校验失败原样交回原因，由 HTTP 层回 400。</summary>
    private LeaveReply AddLeave(LeaveAddRequest request)
    {
        var dates = request.Dates.OrderBy(d => d).ToList();
        var records = dates
            .SelectMany(date => request.Names.Select(name => new LeaveRecord
            {
                Name = name,
                Date = date,
                Period = request.Period,
                Reason = request.Reason,
            }))
            .ToList();

        if (!_leaves.MergeRange(dates[0], dates[^1], records))
        {
            return new LeaveReply(false, LeaveStore.Validate(dates[0], dates[^1], records) ?? "请假数据不合法", 0);
        }

        return new LeaveReply(true, null, records.Count);
    }

    /// <summary>删掉一个人一天的请假。</summary>
    private LeaveReply RemoveLeave(LeaveRemoveRequest request)
    {
        var exists = _leaves.ForDate(request.Date)
            .Any(r => string.Equals(r.Name, request.Name, StringComparison.Ordinal));
        if (!exists)
        {
            return new LeaveReply(false, $"没有 {request.Name} 在 {request.Date:yyyy-MM-dd} 的请假记录", 0);
        }

        return _leaves.RemoveRecord(request.Name, request.Date)
            ? new LeaveReply(true, null, 1)
            : new LeaveReply(false, "删除失败", 0);
    }

    /// <summary>
    /// 取景参数每次现取，换设备、改分辨率都不用重起监听。
    /// </summary>
    private Task<SnapshotFrame> Capture(CancellationToken cancellationToken)
        => _camera.CaptureAsync(_settings.SnapshotDeviceId, _settings.SnapshotResolution, cancellationToken);

    private async Task<bool> Speak(string text, int? repeat, SpeakOptions options)
    {
        var provider = _state.Provider;
        if (provider == null)
        {
            return false;
        }

        try
        {
            await provider.SpeakAsync(text, repeat, options).ConfigureAwait(false);
            return true;
        }
        catch (Exception ex)
        {
            // 发不出去也要在设置页留一行字，否则调用方只会看到一个没有下文的 500。
            lock (_sync)
            {
                _state.SetStatus(_server.Address, $"发送失败：{ex.GetType().Name} {ex.Message}");
            }

            throw;
        }
    }
}
