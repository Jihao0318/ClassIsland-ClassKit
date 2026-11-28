# 请假显示 设计稿 v3

日期：2026-11-28　状态：待批

## 本次要改的（相对 v2.1）

### 1. 侧边栏折叠

- 三个页面收进同一个分组：`AddSettingsPageGroup("seewo.remotespeak.group", "\uE4D0", "班级管理")`
- 三个页面都打 `[Group("seewo.remotespeak.group")]`
- 注册顺序决定子项顺序：**远程喊话 → 请假名单 → 服务**（服务最下）
- 宿主把分组头绑到组内第一页（`SettingsWindowNew.axaml.cs:177-186`），所以点「班级管理」= 打开「远程喊话」；不再单独保留一个班级管理页
- 原入口页改名为「服务」，内容不变：HTTP 服务、访问 Token、接口一览、日志

### 2. 请假播报改成独立提醒提供方

`LeaveNotificationProvider : NotificationProviderBase`，注册 `[NotificationProviderInfo(guid, "请假", ...)]`。
在提醒管理里能单独配语音、音效、特效；插件这边只管什么时候发、发什么字。

触发：订阅 `ILessonsService.OnClass`，按下面的规则决定发不发；发的话是一条只有遮罩的提醒：

- 遮罩文字：`请假`
- 朗读：`今天有 2 位同学请假：张三、李四。`
- 时长：按语速估算（复用现有 `Settings.EstimateOverlayDuration` 的思路，但不超上限）

规则（全部满足才发）：

1. `Settings.Leave.AnnounceEnabled`（总开关，默认关）为真
2. 今天此刻有请假的人（按上午/下午分界过滤后的名单非空）
3. `AnnounceEveryClass` 为真时每节课都发；为假时当天只发一次
4. 同一科连堂：当前节与上一节的 `SubjectId` 相同则跳过（`CurrentClassPlan.Classes[i].Index` 相邻）

> 跨午休的同一科也按相邻算，照样跳过。

### 3. 岛上组件与文本配置

组件 `LeaveComponent` 只负责显示，不再有自己的设置控件。
所有文案搬到 **班级管理 → 请假名单** 页，存在 `Settings.Leave`：

| 字段 | 默认 | 说明 |
| --- | --- | --- |
| `Prefix` | `请假：` | 有人请假时那一行的前缀 |
| `AllClearText` | `全勤` | 没人请假时显示的文字；留空则不显示 |
| `ShowReason` | false | 名字后面是否带病假/事假 |
| `MaxNames` | 6 | 最多列几个名字，超出折成「等 N 人」 |

显示规则不变：`请假：张三、李四(上午)`；无人请假显示 `全勤`；超过上限 `请假：张三 等 8 人`。

### 4. 开关

| 字段 | 默认 | 说明 |
| --- | --- | --- |
| `AnnounceEnabled` | false | 上课播报请假的总开关 |
| `AnnounceEveryClass` | true | 每节课都念；关掉则当天只念第一次上课 |
| `AnnounceTimes` | 1 | 念几遍（1-5） |
| `NoonBoundaryHour` | 12 | 上午/下午分界 |

### 5. 测试按钮

- 名单非空：立刻发一条「请假」提醒（不受「已经念过」「同课连堂」限制）
- 名单为空：**不出声**，页面上显示「今天没人请假，实际不会播报」

## 不做

- 不做班级管理独立页面（分组头代替）
- 不做「只出声不弹画面」的试验（提醒特效由用户在提醒管理里配）
- 安卓端登记页仍是下一步
