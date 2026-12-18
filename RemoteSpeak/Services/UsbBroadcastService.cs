using System.Reflection;
using ClassIsland.Shared;

namespace RemoteSpeak.Services;

/// <summary>
/// 广播 ClassIsland 的「收到信号时」信号，供自动化使用。
/// </summary>
public static class UsbBroadcastService
{
    const string TypeName = "ClassIsland.Services.Automation.Triggers.SignalTriggerHandlerService";

    static Type? _type;
    static bool _resolved;

    public static void Emit(string signalName, UsbLogService log)
    {
        // 必须和自动化里「收到信号时」填写的名字完全一致，所以这里统一去掉首尾空白。
        signalName = signalName.Trim();

        if (signalName.Length == 0)
        {
            log.Info("未设置广播信号名，跳过广播");
            return;
        }

        var type = ResolveType();
        var host = IAppHost.Host;

        if (type is null || host is null)
        {
            log.Warn($"找不到信号服务，无法广播 {signalName}");
            return;
        }

        try
        {
            var service = host.Services.GetService(type);
            if (service is null)
            {
                log.Warn($"信号服务未注册，无法广播 {signalName}");
                return;
            }

            type.GetMethod("EmitSignal")?.Invoke(service, new object?[] { signalName, false });
            log.Info($"已广播信号：「{signalName}」（自动化里的信号名必须与此完全一致）");
        }
        catch (Exception ex)
        {
            log.Warn($"广播信号失败：{ex.Message}");
        }
    }

    static Type? ResolveType()
    {
        if (_resolved) return _type;
        _resolved = true;

        _type = Type.GetType(TypeName + ", ClassIsland");
        if (_type is not null) return _type;

        foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
        {
            _type = assembly.GetType(TypeName);
            if (_type is not null) break;
        }

        return _type;
    }
}
