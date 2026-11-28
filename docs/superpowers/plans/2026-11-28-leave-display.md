# 请假播报 + 侧边栏折叠 实施计划

> **For agentic workers:** REQUIRED SUB-SKILL: Use subagent-driven-development (recommended) or executing-plans. Steps use checkbox (`- [ ]`) syntax.

**Goal:** 侧边栏折成「班级管理」分组、请假播报改成独立提醒提供方（每节课、同课连堂跳过、两个开关）、岛上组件文案搬到请假页可自定义。

**Spec:** `docs/superpowers/specs/2026-11-28-leave-display-design.md`（v3）

## Global Constraints

- 不引入新依赖；构建必须 0 警告 0 错误
- 播报用提醒（排队），保证排在宿主「上课」提醒之后；不直接碰 `ISpeechService`
- 计时统一走 `IExactTimeService`
- ServerCheck 的 `--leave` 自检必须继续全绿，新增逻辑要有断言

## Review Focus

- 同课连堂：`CurrentClassPlan` 为 null、`Classes` 为空、`Index` 越界时不能崩，应当照常播报
- 上午/下午分界前后同一份数据要算出不同名单，播报与岛上显示必须一致
- 提醒提供方未就绪（`SpeakState.Provider` 之外的路径）时不能抛异常打断上课事件
- 分组里只注册了两页或注册顺序变了，侧边栏不能出现没有内容的分组头
- 请假页改名/搬家后，旧配置（`settings.json` 里没有新字段）要能补默认值

---

### Task 1: 播报规则抽成纯函数 + 断言

**Files:**
- Create: `RemoteSpeak/Services/LeaveAnnouncePolicy.cs`
- Modify: `ServerCheck/ServerCheck.csproj`、`ServerCheck/Program.cs`

**Interfaces:**
- `enum LeaveAnnounceDecision { Skip, DailyOnly }` 不需要——用 `bool ShouldAnnounce(LeaveAnnounceContext ctx)`
- `record LeaveAnnounceContext(bool Enabled, bool EveryClass, bool AlreadyAnnouncedToday, bool SameSubjectAsPrevious, int TodayCount)`
- `static bool ShouldAnnounce(LeaveAnnounceContext ctx)`：全部为 `Enabled && TodayCount > 0 && !SameSubjectAsPrevious && (EveryClass || !AlreadyAnnouncedToday)`
- `static string BuildSpeech(IReadOnlyList<LeaveRecord> today)` → `今天有 2 位同学请假：张三、李四。`；空 → `""`

- [ ] **Step 1** 写 `LeaveAnnouncePolicy.cs`（纯静态，无 Avalonia/ClassIsland 依赖）
- [ ] **Step 2** `ServerCheck.csproj` 加 `Compile` 项
- [ ] **Step 3** 断言：空名单不播、关总开关不播、同课不播、`EveryClass=false` 且今天念过不播、正常情况播；`BuildSpeech` 单复数（1 人 / 2 人）措辞
- [ ] **Step 4** `dotnet run --project ServerCheck -- --leave` → `failed=0`
- [ ] **Step 5** 提交 `feat(leave): add announce policy with same-subject skipping`

### Task 2: 独立提醒提供方「请假」

**Files:**
- Create: `RemoteSpeak/Services/LeaveNotificationProvider.cs`
- Modify: `RemoteSpeak/Plugin.cs`

**Interfaces:**
- `[NotificationProviderInfo("<GUID>", "请假", "\uE716", "每天上课时播报请假名单")]`
- `class LeaveNotificationProvider : NotificationProviderBase`，构造函数注入 `ILessonsService`、`LeaveStore`、`Settings`、`IExactTimeService`
- `void AnnounceNow()` —— 测试按钮和 OnClass 共用

- [ ] **Step 1** 订阅 `LessonsService.OnClass`；处理器里取 `Today(...)`、算 `SameSubjectAsPrevious`、问 `LeaveAnnouncePolicy.ShouldAnnounce`
- [ ] **Step 2** `SameSubjectAsPrevious` 实现：`CurrentClassPlan.ValidTimeLayoutItems.Take(CurrentSelectedIndex).Count(x => x.TimeType == 0)` 得到当前节序号，比较 `Classes` 里 `Index` 相邻两条的 `SubjectId`；任何一步取不到就返回 false（照常播报）
- [ ] **Step 3** 发提醒：`ShowNotification(new NotificationRequest { MaskContent = CreateTwoIconsMask("请假", hasRightIcon: false, factory: x => { x.SpeechContent = speech; x.Duration = ...; }) })`，`IsSpeechEnabled` 只在这里开一次
- [ ] **Step 4** `Plugin.cs` 注册 `services.AddNotificationProvider<LeaveNotificationProvider>();`，并把 `SpeakState` 之外再存一个 `LeaveState`（或直接 `services.AddSingleton(provider)` 的反向引用）给测试按钮用
- [ ] **Step 5** 构建 + 提交 `feat(leave): add dedicated leave notification provider`

### Task 3: 设置项与开关

**Files:**
- Modify: `RemoteSpeak/Models/LeaveSettings.cs`、`RemoteSpeak/Models/Settings.cs`

**Interfaces:** `LeaveSettings` 增加 `Prefix`、`AllClearText`、`ShowReason`、`MaxNames`、`AnnounceEveryClass`，`FixUp()` 钳制

- [ ] **Step 1** 加字段 + `FixUp` 钳制（`MaxNames` 1–20，`AllClearText` 允许空）
- [ ] **Step 2** 删掉 `LeaveComponentSettings`（组件不再有自己的设置），`LeaveLineOptions` 从 `Settings.Leave` 构造
- [ ] **Step 3** 构建 + 提交

### Task 4: 岛上组件改用全局文案

**Files:**
- Modify: `RemoteSpeak/Views/Components/LeaveComponent.axaml.cs`、`RemoteSpeak/Plugin.cs`
- Delete: `RemoteSpeak/Views/Components/LeaveComponentSettingsControl.axaml(.cs)`、`RemoteSpeak/Models/LeaveComponentSettings.cs`

- [ ] **Step 1** 组件改成 `ComponentBase`（非泛型），`Refresh()` 从 `Settings.Leave` 取文案
- [ ] **Step 2** `Plugin.cs` 改 `services.AddComponent<LeaveComponent>();`
- [ ] **Step 3** 构建 + 提交

### Task 5: 请假页加文案设置与总开关

**Files:**
- Modify: `RemoteSpeak/Views/SettingsPages/LeaveSettingsPage.axaml(.cs)`

- [ ] **Step 1** 顶部加「岛上显示」展开项：前缀、无人请假时显示、是否显示请假类型、最多列几个名字（四行，实时保存）
- [ ] **Step 2** 朗读区加「每节课都念」开关；测试按钮改成走 `LeaveNotificationProvider.AnnounceNow()`，空名单只显示提示不出声
- [ ] **Step 3** 构建 + 提交

### Task 6: 侧边栏折叠成「班级管理」

**Files:**
- Modify: `RemoteSpeak/Plugin.cs`、三个设置页的 `[SettingsPageInfo]` / `[Group]`、`RemoteSpeakSettingsPage` 改名「服务」

- [ ] **Step 1** `services.AddSettingsPageGroup("seewo.remotespeak.group", "\uE4D0", "班级管理")`
- [ ] **Step 2** 注册顺序改成 远程喊话 → 请假名单 → 服务，三页都加 `[Group("seewo.remotespeak.group")]`
- [ ] **Step 3** 入口页 `SettingsPageInfo` 名称改「服务」
- [ ] **Step 4** 构建 + 打包 + 提交

### Task 7: 收尾

- [ ] 更新 `docs/http-api.md`（如果请假接口有变；本次无接口变更则跳过）
- [ ] README 功能清单核对一遍
- [ ] `dotnet run --project ServerCheck -- --leave` + `dotnet build ... -p:CreateCipx=true` 全绿，产物复制出来
