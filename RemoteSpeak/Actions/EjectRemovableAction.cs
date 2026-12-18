using ClassIsland.Core.Abstractions.Automation;
using ClassIsland.Core.Attributes;
using Microsoft.Extensions.Logging;
using RemoteSpeak.Core;

namespace RemoteSpeak.Actions;

/// <summary>
/// 单纯的「弹出可移动磁盘」行动，不带任何条件判断，供自动化手动调用。
/// 下课自动弹出是插件后台服务做的，不依赖这个行动。
/// </summary>
[ActionInfo("seewo.remotespeak.ejectRemovable", "弹出可移动磁盘", null, addDefaultToMenu: true, defaultGroupToMenu: "U盘")]
public class EjectRemovableAction(ILogger<EjectRemovableAction> logger) : ActionBase
{
    protected override async Task OnInvoke()
    {
        await base.OnInvoke();

        var targets = RemovableDriveEjector.FindTargets(true, 'F');
        if (targets.Count == 0)
        {
            logger.LogInformation("[班级管理·U盘] 没有可移动磁盘");
            return;
        }

        foreach (var drive in targets)
        {
            var result = RemovableDriveEjector.Eject(drive);
            if (result.Success)
                logger.LogInformation("[班级管理·U盘] {Drive} 已弹出", drive);
            else
                logger.LogWarning("[班级管理·U盘] {Drive} 弹出失败：{Reason}", drive, result.Message);
        }
    }
}
