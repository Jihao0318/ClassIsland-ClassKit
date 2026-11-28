# 请假显示 + 设置页拆分 设计稿 v2.1

日期：2026-11-28　状态：待批　覆盖 v2（存储改为 JSON）

## 1. 设置页跳转：能做，而且很便宜

结论：插件注册的设置页可以用 URI 直达，一行代码。依据（ClassIsland master 源码）：

- `ClassIsland/App.axaml.cs:925` — `HandleAppNavigation("settings", args => GetService<SettingsWindowNew>().OpenUri(args.Uri))`
- `ClassIsland/Views/SettingsWindowNew.axaml.cs:490` — `OpenUri` 取 `uri.Segments[2]` 当页面 id，到 `SettingsWindowRegistryService.Registered` 里查
- 插件通过 `AddSettingsPage` 注册的页面就在 `Registered` 里，所以 `classisland://app/settings/<你的页面id>` 可直达
- 参考项目 `SystemToolsSettingsPageSystemToolsSettingsPage.axaml.cs:544` 就是这么跳的：`classisland://app/settings/systemtools.settings.more?ci_keepHistory=true`

`ci_keepHistory=true` 保留返回栈（跳过去还能点返回）。

### 三个页面

| id | 名称 | 内容 |
| --- | --- | --- |
| `seewo.remotespeak` | 远程播报 | HTTP 服务开关 / 端口 / 运行状态、访问 Token 列表、日志、两个入口卡片 |
| `seewo.remotespeak.speak` | 远程喊话 | 遮罩文字、遮罩时长、语速、正文最长、重复遍数、摄像头取景、记录正常请求 |
| `seewo.remotespeak.leave` | 请假 | 名单维护、本周总览、今日请假勾选、朗读开关 |

入口卡片用 `ci:UriNavigationCommands.UriNavigationCommand` + `CommandParameter="classisland://app/settings/...?ci_keepHistory=true"`，纯 XAML，不写 code-behind（与 SystemTools 一致）。

现有 366 行的 `RemoteSpeakSettingsPage.axaml` 按上表拆开，Token 列表和日志留在主页。

> 备选（不做）：页内三栏切换。SystemTools 关于页的写法是 `TabStrip` + `TabStripItem`，`SelectedIndex` 双向绑定，各面板用 `IsVisible` 绑 `IsHelpTab` 这类派生属性。要改随时能改，只是它没有「返回」，也不能从左侧导航直达。

## 2. 数据：单个 JSON 文件

**不引入 SQLite**：50 人 × 一周最多 250 条，全量文件 < 30 KB，`System.Text.Json` 是 .NET 自带（项目已在用），新增体积 0。

文件：`PluginConfigFolder/leaves.json`。

```json
{
  "version": 1,
  "students": ["张三", "李四", "王五"],
  "leaves": [
    { "name": "张三", "date": "2026-11-27", "period": "full", "reason": "病假" }
  ]
}
```

规则：

- 同一人同一天最多一条：写入时替换同 `(name, date)` 的记录，`period` 是这条的属性（`full` / `am` / `pm`）
- 不存「区间」：连续请假就是同一个人多条日期。改期、删掉其中一天都只是删一条，不用处理区间拆分
- 跨天不清理任何数据，查询按 `date` 走
- **原子写入**：序列化到 `leaves.json.tmp`，再 `File.Move(tmp, path, overwrite: true)` 覆盖，避免断电留下半个文件
- **读不出来不自爆**：JSON 解析失败就把原文件改名成 `leaves.json.bad` 留档，重建空数据，插件照常启动
- 名单在 `students`；`leaves` 里允许出现名单外的名字（转学生），只提示不拒绝
- 存储全部封在 `LeaveStore` 一个类里；哪天数据涨到几千条要换 SQLite，只改这个类，HTTP 契约和界面不动

## 3. 多日请假怎么表达

一条记录 = 一个人 + 一天 + 一个时段。

- 一周都请假：5 条（周一到周五）
- 这周请周三、周五：2 条
- 连续请三天：3 条

客户端不需要懂区间语义：拉一周回来改，改完整体交回。

## 4. HTTP

### `GET /leave?from=2026-11-24&to=2026-11-30`
缺省 = 本周一到周日（按 `IExactTimeService` 的今天算）。

```json
{
  "ok": true,
  "from": "2026-11-24",
  "to": "2026-11-30",
  "today": "2026-11-28",
  "students": ["张三", "李四"],
  "items": [
    { "name": "张三", "date": "2026-11-27", "period": "full", "reason": "病假" }
  ]
}
```

### `PUT /leave` — 范围替换
```json
{
  "from": "2026-11-24",
  "to": "2026-11-30",
  "items": [
    { "name": "张三", "date": "2026-11-27", "period": "full", "reason": "病假" }
  ]
}
```

- 先整体校验，全部合法才开始改：`date` 在 [from,to] 内、`name` 非空且 ≤ 20 字、`period` 合法、`reason` ≤ 20 字；任意一条不合法整个请求 400，内存和文件都不动
- 校验通过后：内存里删掉该区间 → 插入新记录 → 一次性落盘（原子替换）
- 空 `items` = 这段时间没人请假
- 成功回 `200 {"ok":true,"count":1}`，并且立刻刷新岛上组件

### 权限
- Token 新增 `AllowLeave`（默认 true，与 AllowSnapshot 一致）
- `GET /permissions` 增加 `"leave"` 字段，安卓端靠它决定要不要显示请假页
- `TokenUseKind` 增加 `Leave`，统计里多一列「考勤」

### 并发
两人同时改同一周 → 后提交的覆盖先提交的。这是「拉下来改完再提交」的固有代价，当前只有一两个人用，先接受；真要防就加版本号回 409，等出问题再说。

## 5. 岛上组件

`LeaveComponent : ComponentBase<LeaveComponentSettings>`，一行 `TextBlock`，数据来自 `LeaveStore` 的单例。

- 今天 = `leaves where date == today`，再按上午/下午过滤：分界时间做成设置，默认 `12:00`（不读课表，省事且够用）
- 没人请假 → 默认「今日全勤」（可改成隐藏）
- ≤ 6 人 → `请假：张三、李四`；更多人 → `请假：张三、李四 等 8 人`
- 半天标后缀 `张三(下午)`；是否显示请假类型（`张三(病)`）默认关
- 设置项：无请假时显示/隐藏、前缀文字、是否显示类型、最多列几个名字

## 6. 朗读

- 开关在请假页（全局一份），默认关
- 订阅 `ILessonsService.OnClass`，当天第一次进入上课状态时念一次，当天已念过就跳过
- 文本：`今天请假的有：张三、李四。` 无人请假不念
- 走现有 `RemoteSpeakProvider` 发一条提醒，不新写语音代码；会打断正在播的其他内容，可接受

## 7. 安卓端（第二步，不动插件端）

- 周视图：周一~周五一行一天，点某天进当天勾选
- 「连续请假」：选人 → 选起止日期 → 一次 `PUT`
- 底部栏入口由 `/permissions` 的 `leave` 决定是否显示

## 8. 验证

- 纯函数：今日名单（含时段过滤）、周视图分组、岛上文本格式化（空 / 1 人 / 7 人 / 半天）
- `ServerCheck --leave`：临时 JSON 文件跑断言——写入多日数据、今日列表、本周分组、范围替换、半天过滤、坏文件重建
- curl 全流程：`GET /leave` → `PUT /leave`（三天连续）→ `GET` 校验 → `PUT` 空数组 → 回全勤
- 页面：三个页面能互相跳、返回栈正常、Token 权限勾选生效
