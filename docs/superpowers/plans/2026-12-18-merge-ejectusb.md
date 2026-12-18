# 合并 EjectUsb（下课自动弹出 U 盘）到「班级管理」

日期：2026-12-18

## 决策（用户已确认）

- 侧边栏：放进现有「班级管理」分组，新增一页「U盘」，设置项与运行日志放在同一页。
- 提示方式：沿用原三档（不提示 / ClassIsland 提醒 / Windows 通知），再加一档「右下角提示窗」（复用现有 ToastWindow）。
- 不迁移独立版 EjectUsb 的旧配置。

## 结构

| 文件 | 责任 |
| --- | --- |
| Core/LayoutSlot.cs、EjectResult.cs、EjectNotice.cs、ConsecutiveClassLogic.cs、RemovableDriveEjector.cs | 纯逻辑，零宿主依赖（namespace RemoteSpeak.Core） |
| Models/UsbEjectSettings.cs | U盘设置模型（含新增 NotificationMode.Toast = 3） |
| Models/UsbLogEntry.cs | 运行日志条目 |
| Services/UsbLogService.cs、UsbWatcher.cs、UsbNotifyService.cs、UsbBroadcastService.cs、UsbEjectService.cs、UsbEjectNotificationProvider.cs | 宿主接入层 |
| Actions/EjectRemovableAction.cs | 自动化手动行动 |
| Views/SettingsPages/UsbSettingsPage.axaml(.cs) | 「U盘」页（设置 + 日志） |
| Models/Settings.cs | 新增 Usb 属性，FixUp 钳制数值 |
| Plugin.cs | DI 注册、保存钩子、页面与行动注册 |
| ServerCheck/Program.cs | 移植纯逻辑断言（--usb） |

## 约定

- 默认：Enabled=true、SkipConsecutiveClass=false、DelaySeconds=3、AllRemovable、NotificationMode=Windows。
- 右弹提示窗用现有 ToastWindow(title, body, LeaveSettings look, seconds)，8 秒自动收起，可点 ✕。
- 版本 1.5.0.0。
