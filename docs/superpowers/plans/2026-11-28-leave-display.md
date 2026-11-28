# 请假显示 Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use subagent-driven-development (recommended) or executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** 给 RemoteSpeak 插件加「今天谁请假」：JSON 存多日请假、HTTP 拉取/提交整周、岛上组件显示、可选上课朗读，并把设置页拆成入口 / 远程喊话 / 请假三页。

**Architecture:** 存储层 `LeaveStore`（纯 C#，不依赖 Avalonia/ClassIsland，可被 ServerCheck 直接编译测试）+ 请求解析层 `LeaveRequest`/`LeaveQuery`（同 `SpeakRequest` 风格）+ HTTP 层在 `RemoteSpeakServer` 里加两条路由 + 显示层一个 `ComponentBase` + 朗读层一个订阅 `ILessonsService.OnClass` 的服务。

**Tech Stack:** .NET 8、System.Text.Json、CommunityToolkit.Mvvm、Avalonia、ClassIsland.PluginSdk 2.1.0.1。**不引入 SQLite。**

**Spec:** `docs/superpowers/specs/2026-11-28-leave-display-design.md`

## Global Constraints

- 新增体积 0：不引入任何新 NuGet 包（System.Text.Json、CommunityToolkit.Mvvm 已在用）
- 存储文件：`PluginConfigFolder/leaves.json`，写入必须走 `.tmp` + 原子替换
- 日期一律 `yyyy-MM-dd` 字符串；时间一律取 `IExactTimeService.GetCurrentLocalDateTime()`，**不许用 `DateTime.Now`** 做业务判断（现有日志/统计里的 `DateTime.Now` 不动）
- 时长/数量上限：`items` ≤ 200、单次范围 ≤ 31 天、`name` ≤ 20 字、`reason` ≤ 20 字
- 名字允许不在名单里（转学生），不拒绝，只提示
- HTTP 错误响应沿用现有格式 `{"ok":false,"error":"..."}`，状态码沿用 400/401/403/404/405/413/503
- 提交信息用 Conventional Commits（`feat:` / `fix:` / `refactor:`）

## Review Focus

- 坏掉的 `leaves.json`（截断、乱码、手改错字段）：插件必须照常启动，原文件改名 `.bad` 留档后重建空数据
- 时段边界：上午请假的人在 12:00 之后必须从岛上消失，下午请假的 12:00 前不显示；全天的人不变
- 跨天：昨天请假的不能出现在今天；今天的数据不因为过 0 点被删掉（本周视图还要看得到）
- 并发写：HTTP 写入与设置页修改同时发生，不能写出半个文件、不能让内存与磁盘不一致
- 名字里带空格/全角符号/超长：接口按原样接受或按上限 400，不能截断后写入

---

## File Structure

| 文件 | 职责 |
| --- | --- |
| `RemoteSpeak/Models/LeaveData.cs` | `LeavePeriod` 枚举、`LeaveRecord`、`LeaveDocument`（纯数据 + JSON） |
| `RemoteSpeak/Services/LeaveStore.cs` | 读盘/原子写盘/查询/范围替换/校验/格式化文本 |
| `RemoteSpeak/Services/LeaveRequest.cs` | HTTP 请求体与查询串的解析（纯函数） |
| `RemoteSpeak/Services/RemoteSpeakServer.cs` | 改：加 `/leave` 路由 + `needLeave` 鉴权 |
| `RemoteSpeak/Services/RemoteSpeakHostService.cs` | 改：把 store 接到 server 的两个回调上 |
| `RemoteSpeak/Models/Settings.cs` | 改：加 `Leave` 嵌套设置 |
| `RemoteSpeak/Models/ApiToken.cs` | 改：`AllowLeave`、`TokenUseKind.Leave` |
| `RemoteSpeak/Plugin.cs` | 改：`LeaveStore` 单例、注册组件/页面/朗读服务 |
| `RemoteSpeak/Views/Components/LeaveComponent*` | 新增：岛上组件 + 设置控件 |
| `RemoteSpeak/Views/SettingsPages/{RemoteSpeak,Speak,Leave}SettingsPage*` | 新增/拆分三页 |
| `RemoteSpeak/Services/LeaveAnnouncer.cs` | 新增：上课朗读 |
| `ServerCheck/ServerCheck.csproj` | 改：把 `LeaveData/LeaveStore/LeaveRequest` 编进来 |
| `ServerCheck/Program.cs` | 改：末尾追加请假断言 |
| `docs/http-api.md` | 改：补 `/leave` 契约 |

---

### Task 1: LeaveStore + 纯函数 + 自检

**Files:**
- Create: `RemoteSpeak/Models/LeaveData.cs`、`RemoteSpeak/Services/LeaveStore.cs`
- Modify: `ServerCheck/ServerCheck.csproj`、`ServerCheck/Program.cs`
- Test: `ServerCheck/Program.cs`（追加断言段）

**Interfaces:**
- Produces:
  - `enum LeavePeriod { Full, Am, Pm }`
  - `class LeaveRecord { string Name; DateOnly Date; LeavePeriod Period; string Reason; }`（JSON 里 `date` 是 `yyyy-MM-dd`、`period` 是 `full|am|pm`）
  - `class LeaveStore`：`LeaveStore(string path)`、`void Load()`、`IReadOnlyList<string> Students { get; }`、`void ReplaceStudents(IEnumerable<string>)`、`IReadOnlyList<LeaveRecord> ForDate(DateOnly)`、`IReadOnlyList<LeaveRecord> ForRange(DateOnly, DateOnly)`、`static string? Validate(DateOnly from, DateOnly to, IEnumerable<LeaveRecord>)`、`bool ReplaceRange(DateOnly, DateOnly, IEnumerable<LeaveRecord>)`、`static string FormatLine(IReadOnlyList<LeaveRecord> today, DateTime now, int noonHour, LeaveLineOptions options)`、`static string BuildAnnounce(IReadOnlyList<LeaveRecord> today)`、`event EventHandler? Changed`
  - `record LeaveLineOptions(string Prefix = "请假：", bool ShowReason = false, int MaxNames = 6, bool ShowAllClear = true)`
  - `IReadOnlyList<LeaveRecord> Today(DateTime now, int noonHour)`（实例方法：`ForDate(now)` 再按时段过滤）

- [ ] **Step 1: 写 `LeaveData.cs`**：枚举 + 两个类；`LeaveStore` 用 `JsonSerializerOptions { WriteIndented = true, Converters = { new JsonStringEnumConverter() } }`，字段名 camelCase。
- [ ] **Step 2: 写 `LeaveStore.cs` 的存储部分**：`Load()` 读不到文件就当空文档；解析异常时 `File.Move(path, path + ".bad", true)` 后重建；`Save()` 写 `path + ".tmp"` 再 `File.Move(tmp, path, true)`。所有读写包在一个私有 `object _sync` 里。
- [ ] **Step 3: 写查询/替换**：`ReplaceRange` 先 `Validate`，非空错误返回 `false` 且不改内存；通过则删掉 `[from,to]` 内记录、插入（同名同日后者覆盖前者），保存，触发 `Changed`。
- [ ] **Step 4: 写格式化**：`FormatLine` 空 → `options.ShowAllClear ? "今日全勤" : ""`；非空 → 前缀 + 名字（`Period` 非 `Full` 时后缀 `(上午)`/`(下午)`，`ShowReason` 且 `Reason` 非空时加 `（原因）`），超过 `MaxNames` 时 `前 N 个 + " 等 M 人"`。`BuildAnnounce` → `今天请假的有：A、B。`，空串返回 `""`。
- [ ] **Step 5: 追加断言**（`ServerCheck/Program.cs` 末尾，`Directory.Delete` 之前），覆盖：今日过滤（`am` 在 11:00 显示、13:00 不显示；`pm` 反之；`full` 一直在）、跨天（昨天的不出现在今天、本周视图仍有）、范围替换（写入 3 天后删到 1 天）、同名同日覆盖、越界日期/超长名字返回错误且数据不变、坏 JSON 重建、`FormatLine` 的 0/1/7 人三种输出、`BuildAnnounce` 空串。
- [ ] **Step 6: 跑自检**：`dotnet run --project ServerCheck` → 末行 `failed=0`。
- [ ] **Step 7: 提交**：`feat(leave): add json store with multi-day records`

---

### Task 2: 设置与 Token 权限

**Files:**
- Modify: `RemoteSpeak/Models/Settings.cs`、`RemoteSpeak/Models/ApiToken.cs`、`RemoteSpeak/Services/RemoteSpeakServer.cs`
- Test: `ServerCheck/Program.cs`

**Interfaces:**
- Consumes: Task 1 的 `LeaveStore`（本任务暂不接）
- Produces:
  - `Settings.Leave` : `LeaveSettings { bool AnnounceEnabled = false; int AnnounceTimes = 1; int NoonBoundaryHour = 12; }`
  - `ApiToken.AllowLeave`（默认 `true`）、`TokenUseKind.Leave`、`ApiToken.UsageText` 里多一列 `考勤 N`
  - `RemoteSpeakServer.CheckToken(..., bool needLeave, ...)`
  - `/permissions` 返回体多 `"leave"` 字段

- [ ] **Step 1: `Settings.cs` 加 `LeaveSettings` 嵌套类**（`ObservableObject`，三个字段，`partial void OnXxxChanged` 钳 `AnnounceTimes` 到 1–5、`NoonBoundaryHour` 到 0–23），`Settings` 上加 `[ObservableProperty] private LeaveSettings _leave = new();`，`FixUp()` 里补钳制。
- [ ] **Step 2: `ApiToken.cs`** 加 `AllowLeave`，`TokenUseKind` 加 `Leave`，`RecordUse` 分支 + `TodayLeaveCount` + `UsageText` 拼接。
- [ ] **Step 3: `RemoteSpeakServer.cs`** 给 `CheckToken` 加 `needLeave` 参数（默认 false 的现有调用点全部补命名参数），`/permissions` 响应加 `leave = token?.AllowLeave ?? true`。
- [ ] **Step 4: 断言**：`/permissions` 带 `leave`；`AllowLeave=false` 的 token 在 `needLeave` 下 403；未配置 token 时放行。
- [ ] **Step 5: `dotnet run --project ServerCheck` → `failed=0`**
- [ ] **Step 6: 提交**：`feat(leave): add leave settings and token permission`

---

### Task 3: HTTP `/leave`

**Files:**
- Create: `RemoteSpeak/Services/LeaveRequest.cs`
- Modify: `RemoteSpeak/Services/RemoteSpeakServer.cs`、`RemoteSpeak/Services/RemoteSpeakHostService.cs`、`RemoteSpeak/Plugin.cs`、`ServerCheck/ServerCheck.csproj`、`docs/http-api.md`
- Test: `ServerCheck/Program.cs`

**Interfaces:**
- Consumes: `LeaveStore.ForRange/ReplaceRange/Validate`、`Settings.Leave`
- Produces:
  - `record LeaveQuery(DateOnly From, DateOnly To, string? Error)` + `static LeaveQuery Parse(string? rawQuery, DateTime today)`（缺省本周一~周日；格式错 → `Error`）
  - `record LeavePutRequest(DateOnly From, DateOnly To, IReadOnlyList<LeaveRecord> Items, string? Error)` + `static LeavePutRequest Parse(string body)`
  - `RemoteSpeakServer` 构造函数新增 `Func<DateOnly, DateOnly, string>? onGetLeave`、`Func<LeavePutRequest, (bool Ok, string? Error, int Count)>? onPutLeave`（默认 null → `/leave` 回 503）

- [ ] **Step 1: `LeaveRequest.cs`**：`LeaveQuery.Parse` 手工解析 `from`/`to`（`System.Net.WebUtility.UrlDecode` + `split('&')`，不引入 `System.Web`），非法日期 → `Error`；缺省按 `today` 算周一~周日。`LeavePutRequest.Parse` 用 `JsonDocument`，字段缺失/类型错 → `Error`，逐条转 `LeaveRecord`。
- [ ] **Step 2: server 路由**：`HandleAsync` 里在 `/speak` 之前插 `if (path == "/leave")`；`GET` 校验 token(`needLeave`) → `onGetLeave` → `200` + JSON；`PUT` 读 body（复用 64KB 上限）→ `LeavePutRequest.Parse` → `onPutLeave` → `400`/`200 ` - 方法错 405。
- [ ] **Step 3: HostService 接线**：构造函数多收 `LeaveStore` 与 `Settings`，实现两个回调——`Get` 用 `ForRange` + `Students` 拼 JSON；`Put` 调 `ReplaceRange`，成功把 `TokenUseKind.Leave` 记一笔并写日志 `PUT /leave · N 天 M 条`。
- [ ] **Step 4: `Plugin.cs`** 注册 `LeaveStore` 单例（`PluginConfigFolder + "leaves.json"`，`Load()`），传给 HostService。
- [ ] **Step 5: 断言**：假回调下 `GET /leave` 200、`PUT` 400（坏 JSON/越界/超长名）、405（`POST /leave`）、401/403（token）、503（回调为 null）。
- [ ] **Step 6: 更新 `docs/http-api.md`**：端点表加两行，新增「请假」小节（字段、缺省周、范围替换语义、并发说明）。
- [ ] **Step 7: `dotnet run --project ServerCheck` + `dotnet build RemoteSpeak/RemoteSpeak.csproj -c Release -p:CreateCipx=true -p:GenerateHashSummary=false`**
- [ ] **Step 8: 提交**：`feat(leave): serve leave records over http`

---

### Task 4: 岛上组件

**Files:**
- Create: `RemoteSpeak/Models/LeaveComponentSettings.cs`、`RemoteSpeak/Views/Components/LeaveComponent.axaml(.cs)`、`RemoteSpeak/Views/Components/LeaveComponentSettingsControl.axaml(.cs)`
- Modify: `RemoteSpeak/Plugin.cs`

**Interfaces:**
- Consumes: `LeaveStore.Today/FormatLine/Changed`、`Settings.Leave.NoonBoundaryHour`、`IExactTimeService`
- Produces: `LeaveComponent : ComponentBase<LeaveComponentSettings>`，`[ComponentInfo("6C0F3B2E-...", "请假名单", "\uE121", "...")]`；`LeaveComponentSettings { string Prefix="请假："; bool ShowReason=false; int MaxNames=6; bool ShowAllClear=true; }`

- [ ] **Step 1: XAML 一行 `TextBlock`**（`TextWrapping="Wrap"`，`x:Name="Line"`），根节点 `ci:ComponentBase x:TypeArguments="models:LeaveComponentSettings"`；设置控件同款 + 四个设置项。
- [ ] **Step 2: 刷新逻辑**：`OnAttachedToVisualTree` 里取 `LeaveStore`/`IExactTimeService`/`Settings`、订阅 `store.Changed` 与一个 60 秒 `DispatcherTimer`（跨 12:00 边界时也要变），`OnDetachedFromVisualTree` 里全部退订——照 `CatchphraseComponent` 的写法。每次刷新在 UI 线程上重算 `Line.Text`。
- [ ] **Step 3: `Plugin.cs` `services.AddSingleton<LeaveStore>()` 之后加 `services.AddComponent<LeaveComponent, LeaveComponentSettingsControl>()`。
- [ ] **Step 4: 构建**：`dotnet build RemoteSpeak/RemoteSpeak.csproj -c Release -p:CreateCipx=true -p:GenerateHashSummary=false` → 无警告新增、cipx 生成。
- [ ] **Step 5: 手动验证**（写进提交说明）：装进 ClassIsland → 组件设置里拖入「请假名单」→ 改 `leaves.json` 或 `PUT /leave` → 岛上文字变化。
- [ ] **Step 6: 提交**：`feat(leave): add island component`

---

### Task 5: 设置页拆三页

**Files:**
- Create: `RemoteSpeak/Views/SettingsPages/SpeakSettingsPage.axaml(.cs)`、`RemoteSpeak/Views/SettingsPages/LeaveSettingsPage.axaml(.cs)`
- Modify: `RemoteSpeak/Views/SettingsPages/RemoteSpeakSettingsPage.axaml(.cs)`、`RemoteSpeak/Plugin.cs`

**Interfaces:**
- Consumes: `Settings.Leave`、`LeaveStore.Students/ReplaceStudents/ForRange/ReplaceRange`、现有 `SpeakState`/`RequestLog`/`Settings`
- Produces: 三个 `[SettingsPageInfo(` id `, 名称, 图标)]` —— `seewo.remotespeak` / `seewo.remotespeak.speak` / `seewo.remotespeak.leave`

- [ ] **Step 1: 建 `SpeakSettingsPage`**：把现有页里「遮罩/朗读/取景/记录」相关 `SettingsExpander` 整段搬过去（端口、Token、状态、日志留在主页）。
- [ ] **Step 2: 主页加两张入口卡片**：两张 `fa:SettingsExpanderItem`（或 `Button`），`Command="{x:Static ci:UriNavigationCommands.UriNavigationCommand}"`、`CommandParameter="classisland://app/settings/seewo.remotespeak.speak?ci_keepHistory=true"`（请假页同理），`xmlns:ci` 已存在。
- [ ] **Step 3: 建 `LeaveSettingsPage`**：名单区（`TextBox` 多行，一行一个名字，失焦时 `ReplaceStudents`）+ 本周总览（`ItemsControl` 按天分组，显示 `周三 · 张三(全天)`）+ 今日勾选（名单 `CheckBox` ↔ `ReplaceRange(今天, 今天)`）+ 朗读开关与遍数。
- [ ] **Step 4: `Plugin.cs`** 注册两个新页；三个页面的 id 与 XAML 里的 `CommandParameter` 必须一字不差。
- [ ] **Step 5: 构建 + 手动验证**：三页能互跳、返回键回到入口页、Token 与请假权限勾选生效。
- [ ] **Step 6: 提交**：`refactor(settings): split into entry, speak and leave pages`

---

### Task 6: 上课朗读

**Files:**
- Create: `RemoteSpeak/Services/LeaveAnnouncer.cs`
- Modify: `RemoteSpeak/Plugin.cs`、`docs/http-api.md`（行为说明一句）

**Interfaces:**
- Consumes: `ILessonsService.OnClass`、`SpeakState.Provider`、`LeaveStore.Today`、`Settings.Leave`、`IExactTimeService`
- Produces: `LeaveAnnouncer : IHostedService`（`StartAsync` 订阅，`StopAsync` 退订），内部 `DateOnly? _announcedDate`

- [ ] **Step 1: 服务骨架**：`StartAsync` 拿 `ILessonsService` 订阅 `OnClass`；处理器里 `AnnounceEnabled` 为假、今天无人请假、或 `_announcedDate == today` 时直接返回。
- [ ] **Step 2: 播报**：取 `Today(now, noonHour)` → `BuildAnnounce` → 非空则 `SpeakState.Provider?.SpeakAsync(text, Settings.Leave.AnnounceTimes, SpeakOptions.Default)`，成功后记 `_announcedDate`。异常只记日志，不冒泡。
- [ ] **Step 3: 注册**：`services.AddHostedService<LeaveAnnouncer>()`（放在 provider 之后）。
- [ ] **Step 4: 构建 + 手动验证**：打开朗读开关 → 调试菜单触发上课事件 → 听到名单；同一天第二次触发不再念。
- [ ] **Step 5: 提交**：`feat(leave): announce absences at first class`

---

## 收尾

- 跑一遍 `dotnet run --project ServerCheck` 和 `dotnet build ... -p:CreateCipx=true`，把输出贴进 PR 描述
- curl 全流程（`GET` → `PUT` 三天 → `GET` → `PUT` 空 → 全勤）
- README「功能」列表补一行「请假名单」；`docs/http-api.md` 已在 Task 3 改过
