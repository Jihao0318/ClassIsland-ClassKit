<div align="center">

<img src="Icon.svg" width="112" alt="班级管理">

<h1>班级管理</h1>

<p>教室里的那块顶栏，加上请假、喊话、取景和下课自动弹出 U 盘——一个插件装齐。</p>

<p>
  <img alt="ClassIsland 2.1+" src="https://img.shields.io/badge/ClassIsland-2.1%2B-2ea44f?style=flat-square">
  <img alt=".NET 8" src="https://img.shields.io/badge/.NET-8.0-512BD4?style=flat-square">
  <img alt="Windows" src="https://img.shields.io/badge/Platform-Windows-0078D4?style=flat-square">
  <img alt="GPL-3.0" src="https://img.shields.io/badge/License-GPLv3-blue?style=flat-square">
</p>

<p>
  <a href="https://github.com/Jihao0318/ClassIsland-ClassKit/releases/latest"><img alt="Release" src="https://img.shields.io/github/v/release/Jihao0318/ClassIsland-ClassKit?style=flat-square"></a>
</p>

<p>
  <a href="#功能">功能</a> ·
  <a href="#安装">安装</a> ·
  <a href="#配置">配置</a> ·
  <a href="#构建">构建</a> ·
  <a href="docs/http-api.md">接口文档</a> ·
  <a href="docs/troubleshooting.md">排障</a>
</p>

</div>

---

## 功能

### 远程喊话

- **安卓控制端 / 网页 / 脚本**都能发，人在哪都能让教室开口
- **先看画面再喊**：GET /snapshot 抓一帧本机摄像头，确认教室里有谁
- **同一句念几遍**（1–5），画面只显示一次
- **只通知不朗读**：需要安静时只弹提醒，不出声
- **打断式播报**：新消息直接顶掉上一条，不会排成长队
- **多 Token 权限**：分别控制能否通知、朗读、取景、改请假
- **右下角提示窗**：喊话时在右下角再弹一个，和中间提醒并存，可关

### 请假名单

- **多天一次录入**：本周 / 下一周 × 任意几个礼拜，选时段（全天 / 上午 / 下午）和原因（病假 / 事假）
- **挂到主界面**：上课时显示完整名单，课间压成姓氏；没人请假显示自定义文字（默认「全勤」）
- **上课播报**：每节课念一遍，同一科连堂只念第一节
- **右下角提示窗**：标题 + 名单 + 「我知道了」；除按钮外整窗点击穿透，按钮可设延迟出现
- **网页端增删**：手机打开网页就能登记和删除，不用回教室

### 下课弹出 U 盘

- **每节课下课自动弹出**：延迟几秒等老师保存完课件，再安全弹出可移动磁盘；放学也会弹一次
- **只弹该弹的**：默认每节课下课都弹，也可打开「连堂中间不弹出」
- **不强行卸载**：有文件占用就放弃并提示原因，绝不硬拆
- **弹出后提示**：可选不提示 / ClassIsland 提醒 / Windows 通知 / 右下角提示窗
- **广播信号**：弹出成功后给自动化发信号，想接什么动作自己配
- **手动行动**：自动化里也可以直接用「弹出可移动磁盘」

### 服务

- **HTTP 接口**：/health、/speak、/snapshot、/leave，见 [接口文档](docs/http-api.md)
- **日志**：每条请求留一行，最多 300 条，Token 永不记录
- **使用记录**：每条 Token 记今日播报次数、取景次数和最近使用时间

## 安装

1. 从 [Releases](../../releases/latest) 下载 RemoteSpeak.cipx。
2. ClassIsland → **设置 → 插件 → 从本地文件安装**，选择该文件。
3. 重启 ClassIsland。
4. **设置 → 提醒 → 启用提醒语音**（默认关着，不开只有画面）。
5. **设置 → 外部设置 → 班级管理 → 服务**，打开 HTTP 服务。

设置项分成四页，都在侧边栏「班级管理」下面：**远程喊话** · **请假名单** · **U盘** · **服务**。

手机端在同一个 Release 里下载 RemoteBroadcast_*.apk，按引导填教室电脑的地址和 Token。

装完没声音或连不上，看 [排障说明](docs/troubleshooting.md)。

## 配置

### 服务

| 项目 | 默认 | 说明 |
| --- | --- | --- |
| HTTP 服务 | 关闭 | 关闭时完全不监听 |
| 端口 | 8765 | 被占用时换一个，服务会自动重试 |
| 访问 Token | 空 | 可建多条，分别控制通知 / 朗读 / 取景 / 考勤；一条都没有时不校验 |
| 记录正常请求 | 开启 | 关掉只记错误 |

### 远程喊话

| 项目 | 默认 | 说明 |
| --- | --- | --- |
| 遮罩文字 | 远程播报 | 提醒遮罩上显示的短语 |
| 遮罩时长 | 2 秒 | |
| 语速 | 4.5 字/秒 | 只用来估算正文停留时间 |
| 重复遍数 | 1 | 1–5；调用时也可以单独指定 |
| 正文最长 | 120 秒 | 长文本不会一直占着画面 |
| 朗读语音 | 开启 | 关掉只弹提醒和窗口 |
| 右下角提示窗 | 开启，10 秒 | 与中间提醒并存 |
| 摄像头取景 | 关闭 | 可选摄像头与出图尺寸 |

### 请假名单

| 项目 | 默认 | 说明 |
| --- | --- | --- |
| 前缀 | 请假: | 岛上名单前面的字 |
| 没人请假时 | 全勤 | 留空就不显示 |
| 最多列几个 | 6 | 超出的折成「等 N 人」 |
| 请假类型 | 显示 | 名字后面带病假 / 事假 |
| 上课朗读 | 关闭 | 每节课念一遍，同科连堂只念第一节 |
| 朗读语音 | 开启 | 关掉只弹提醒和窗口 |
| 上午 / 下午分界 | 12 点 | 按本机时间算，不读课表 |
| 右下角提示窗 | 开启，45 秒 | 标题、名单、「我知道了」 |
| 按钮延迟 | 15 秒 | 这段时间不显示按钮，强制先看名单 |
| 显示比例 | 160% | 100% = 宽 380，字号与内边距一起缩放 |

### U盘

| 项目 | 默认 | 说明 |
| --- | --- | --- |
| 启用下课自动弹出 | 开启 | 总开关 |
| 下课后延迟 | 3 秒 | 等课件保存完再弹 |
| 连堂中间不弹出 | 关闭 | 打开后同科相邻两节只在最后一节下课时弹 |
| 课间阈值 | 15 分钟 | 超过就不算连堂（用于午休） |
| 弹出范围 | 所有可移动卷 | 也可只弹指定盘符；USB 总线上的卷也认 |
| 弹出后提示 | Windows 通知 | 可选不提示 / ClassIsland 提醒 / 右下角提示窗 |
| 提示文字 | 空 | 支持 {盘符} / {数量} 占位符 |
| 广播信号名 | U盘已弹出 | 留空不广播 |

## 构建

需要 .NET 8 SDK。

```bash
git clone https://github.com/Jihao0318/ClassIsland-ClassKit.git
cd ClassIsland-ClassKit

dotnet build RemoteSpeak/RemoteSpeak.csproj -c Release -p:CreateCipx=true -p:GenerateHashSummary=false
```

产物：RemoteSpeak/cipx/RemoteSpeak.cipx。

逻辑自检（不需要 ClassIsland）：

```bash
dotnet run --project ServerCheck -- --leave
dotnet run --project ServerCheck -- --usb
```

推送到 main 或发 PR 时 CI 会构建并打包；推送 v1.4.0.0 这类 tag 会自动发布 Release。更多见 [开发说明](docs/development.md)。

## 反馈

> 本项目代码由 AI 编写，如有不足请口下留情。

遇到问题、想加功能，欢迎提 [Issue](https://github.com/Jihao0318/ClassIsland-ClassKit/issues)；也欢迎直接提交 [PR](https://github.com/Jihao0318/ClassIsland-ClassKit/pulls)。

## 许可证

[GPL-3.0](LICENSE)
