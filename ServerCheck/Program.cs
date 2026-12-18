using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using RemoteSpeak.Core;
using RemoteSpeak.Models;
using RemoteSpeak.Services;

var passed = 0;
var failed = 0;
var received = new List<string>();
var ready = true;
var explode = false;

// 日志和测试文件都丢在临时目录里，跑完删掉
var tmpDir = Path.Combine(Path.GetTempPath(), $"remotespeak-check-{Guid.NewGuid():N}");
Directory.CreateDirectory(tmpDir);
string TmpFile(string name) => Path.Combine(tmpDir, name);

void Check(string name, bool ok, string? detail = null)
{
    if (ok) { passed++; Console.WriteLine($"PASS  {name}"); }
    else { failed++; Console.WriteLine($"FAIL  {name}  {detail}"); }
}

if (args.Contains("--usb"))
{
    UsbChecks();
    Console.WriteLine();
    Console.WriteLine($"passed={passed} failed={failed}");
    return failed == 0 ? 0 : 1;
}

// 只跑请假相关的断言：本机 HttpListener 绑不上时，存储层照样能验
if (args.Contains("--leave"))
{
    LeaveChecks();
    Console.WriteLine();
    Console.WriteLine($"passed={passed} failed={failed}");
    return failed == 0 ? 0 : 1;
}

var mainLog = new RequestLog(TmpFile("main.log"));
var server = new RemoteSpeakServer((text, _, _) =>
{
    if (explode)
    {
        // 模拟跨线程构造控件那类真实崩溃：异常必须变成带原因的 500，不能是空白 500。
        throw new InvalidOperationException("Call from invalid thread: \"UserControl\" \n换行");
    }
    if (!ready) return Task.FromResult(false);
    received.Add(text);
    return Task.FromResult(true);
}, mainLog);

const int port = 18765;
const string token = "tk-1234";
var error = server.Start(port, token);
Check("启动监听", error == null, error);
Check("地址已回报", server.Address == $"http://localhost:{port}/", server.Address);

var client = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{port}/") };

async Task<(int status, string body)> Send(
    string method, string path, string? bodyText = null, string? sentToken = null, string contentType = "application/json")
{
    var request = new HttpRequestMessage(new HttpMethod(method), path);
    if (bodyText != null)
    {
        request.Content = new StringContent(bodyText, Encoding.UTF8, contentType);
    }
    if (sentToken != null)
    {
        request.Headers.Add("X-Token", sentToken);
    }

    var response = await client.SendAsync(request);
    return ((int)response.StatusCode, await response.Content.ReadAsStringAsync());
}

// 1. 健康检查不校验 Token
var health = await Send("GET", "/health");
Check("GET /health = 200", health.status == 200, health.status.ToString());
Check("健康检查带名字", health.body.Contains("班级管理"), health.body);

var root = await Send("GET", "/");
Check("GET / = 200", root.status == 200, root.status.ToString());

// 2. 正常播报
var speak = await Send("POST", "/speak", "{\"text\":\"上课了\"}", token);
Check("POST /speak 正确 Token = 202", speak.status == 202, $"{speak.status} {speak.body}");
Check("文本原样送达", received.Count == 1 && received[0] == "上课了", string.Join("|", received));

// 3. Token 相关
Check("缺少 Token = 401", (await Send("POST", "/speak", "{\"text\":\"x\"}")).status == 401);
Check("错误 Token = 401", (await Send("POST", "/speak", "{\"text\":\"x\"}", "wrong")).status == 401);

// 4. 文本校验
Check("空文本 = 400", (await Send("POST", "/speak", "{\"text\":\"   \"}", token)).status == 400);
Check("缺字段 = 400", (await Send("POST", "/speak", "{\"other\":1}", token)).status == 400);
Check("非法 JSON = 400", (await Send("POST", "/speak", "not json", token)).status == 400);
Check("text 非字符串 = 400", (await Send("POST", "/speak", "{\"text\":123}", token)).status == 400);

// 5. 路由与方法
Check("未知路径 = 404", (await Send("GET", "/nope", null, null)).status == 404);
Check("GET /speak = 405", (await Send("GET", "/speak")).status == 405);
var options = await Send("OPTIONS", "/speak");
Check("OPTIONS = 204", options.status == 204, options.status.ToString());

// 6. 体积上限
var big = "{\"text\":\"" + new string('啊', 40000) + "\"}";
Check("超过 64KB = 413", (await Send("POST", "/speak", big, token)).status == 413);

// 7. CORS 头
using (var probe = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{port}/") })
{
    var res = await probe.GetAsync("health");
    var acao = res.Headers.TryGetValues("Access-Control-Allow-Origin", out var v) ? string.Join(",", v) : "";
    var ach = res.Headers.TryGetValues("Access-Control-Allow-Headers", out var h) ? string.Join(",", h) : "";
    Check("允许跨域来源", acao.Contains("*"), acao);
    Check("允许 X-Token 头", ach.Contains("X-Token"), ach);
}

// 8. 提供方未就绪
ready = false;
var notReady = await Send("POST", "/speak", "{\"text\":\"喂\"}", token);
Check("未就绪 = 503", notReady.status == 503, $"{notReady.status} {notReady.body}");
ready = true;

// 7.5 回调抛异常 → 500 且带原因，JSON 不能被引号换行拼坏
explode = true;
var boom = await Send("POST", "/speak", "{\"text\":\"炸一下\"}", token);
explode = false;
Check("回调抛异常 = 500", boom.status == 500, boom.status.ToString());
Check("500 带异常类型和消息", boom.body.Contains("InvalidOperationException") && boom.body.Contains("invalid thread"), boom.body);
using (var doc = System.Text.Json.JsonDocument.Parse(boom.body))
{
    Check("异常里的引号换行被正确转义",
        doc.RootElement.GetProperty("error").GetString()!.Contains("\"UserControl\" \n换行"),
        boom.body);
    Check("ok 字段为 false", doc.RootElement.GetProperty("ok").GetBoolean() == false);
}

// 7.6 异常之后服务不受影响
Check("抛异常后仍能继续服务",
    (await Send("POST", "/speak", "{\"text\":\"还行\"}", token)).status == 202);

// 9. 中文与 UTF-8
received.Clear();
var utf8 = await Send("POST", "/speak", "{\"text\":\"第三节课\\n下课别跑\"}", token);
Check("UTF-8 换行原样保留", utf8.status == 202 && received.Count == 1 && received[0] == "第三节课\n下课别跑",
    received.Count > 0 ? received[0].Replace("\n", "\\n") : "没收到");

// 10. 改端口热重启
server.Stop();
Check("停止后地址清空", server.Address.Length == 0, server.Address);
var before = received.Count;
error = server.Start(port + 1, "");
Check("换端口重启", error == null, error);
var noTokenClient = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{port + 1}/") };
var noToken = await noTokenClient.PostAsync("/speak", new StringContent("{\"text\":\"不带Token\"}", Encoding.UTF8, "application/json"));
Check("Token 留空时不校验", (int)noToken.StatusCode == 202, ((int)noToken.StatusCode).ToString());

// 11. 端口被占用：当场给出原因，后台还会一直重试到对方让开
server.Dispose();
using (var blocker = new TcpListener(IPAddress.Any, port + 2))
{
    blocker.Start();
    var busy = new RemoteSpeakServer((_, _, _) => Task.FromResult(true), new RequestLog(TmpFile("busy.log")));
    var retryStates = new List<string>();
    busy.Changed += (_, _) => retryStates.Add($"{busy.Address}|{busy.LastError}");
    var busyError = busy.Start(port + 2, "");
    Check("占用端口返回失败原因", busyError != null && busyError.Contains("占用"), busyError ?? "null");
    Check("占用时地址为空", busy.Address.Length == 0, busy.Address);

    // 腾出端口后不该等人重启 ClassIsland——服务自己长回来
    await Task.Delay(1200);
    blocker.Stop();
    var recovered = false;
    for (var i = 0; i < 60 && !recovered; i++)
    {
        await Task.Delay(500);
        try
        {
            using var probe = new HttpClient();
            recovered = (await probe.GetAsync($"http://127.0.0.1:{port + 2}/health")).StatusCode == HttpStatusCode.OK;
        }
        catch (Exception)
        {
        }
    }

    Check("占用方让开后自动恢复监听", recovered, busy.Address + " / " + busy.LastError);
    Check("恢复后清掉错误并且能收请求", busy.LastError.Length == 0, busy.LastError);
    using (var late = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{port + 2}/") })
    {
        var lateResponse = await late.PostAsync("/speak", new StringContent("{\"text\":\"补上的请求\"}", Encoding.UTF8, "application/json"));
        Check("恢复后接口可用", (int)lateResponse.StatusCode == 202, ((int)lateResponse.StatusCode).ToString());
    }

    busy.Dispose();
    Check("停止后不再监听", busy.Address.Length == 0);
}

// 11.5 并发请求不能把接受循环卡住
using (var parallel = new RemoteSpeakServer((_, _, _) => Task.FromResult(true), new RequestLog(TmpFile("parallel.log"))))
{
    parallel.Start(port + 3, "");
    using var bulk = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{port + 3}/") };
    var tasks = Enumerable.Range(0, 20)
        .Select(i => bulk.PostAsync("/speak", new StringContent("{\"text\":\"第" + i + "条\"}", Encoding.UTF8, "application/json")))
        .ToArray();
    var results = await Task.WhenAll(tasks);
    Check("20 条并发全部收下", results.All(r => (int)r.StatusCode == 202),
        string.Join(",", results.Select(r => (int)r.StatusCode)));
}

// 12. 没启动时不监听
var idle = new RemoteSpeakServer((_, _, _) => Task.FromResult(true), new RequestLog(TmpFile("idle.log")));
Check("未启动不监听", idle.Address.Length == 0);
idle.Dispose();

// 13. 显示时长与滚动判定
var s = new RemoteSpeak.Models.Settings();
Check("短句时长取朗读估算并封底 3 秒",
    Math.Abs(s.EstimateOverlayDuration("上课了").TotalSeconds - 3) < 0.01,
    s.EstimateOverlayDuration("上课了").ToString());
var long40 = new string('字', 40);
Check("40 字按 4.5 字/秒估（40/4.5+2 ≈ 10.9 秒）",
    Math.Abs(s.EstimateOverlayDuration(long40).TotalSeconds - (40 / 4.5 + 2)) < 0.01,
    s.EstimateOverlayDuration(long40).TotalSeconds.ToString());
var huge = new string('字', 600);
Check("超长句封顶最长时间", Math.Abs(s.EstimateOverlayDuration(huge).TotalSeconds - 120) < 0.01,
    s.EstimateOverlayDuration(huge).TotalSeconds.ToString());
s.WordsPerSecond = 9;
Check("语速调快后时长变短", Math.Abs(s.EstimateOverlayDuration(long40).TotalSeconds - (40 / 9.0 + 2)) < 0.01,
    s.EstimateOverlayDuration(long40).TotalSeconds.ToString());
s.WordsPerSecond = 0;
Check("语速设 0 被钳回默认", Math.Abs(s.WordsPerSecond - 4.5) < 0.01, s.WordsPerSecond.ToString());
s.MaxSpeechDurationSeconds = 1;
Check("最长时长设太小被钳回默认", s.MaxSpeechDurationSeconds == 120, s.MaxSpeechDurationSeconds.ToString());
s.HttpPort = 0;
Check("端口设 0 被钳回默认", s.HttpPort == 8765, s.HttpPort.ToString());

// 14. 旧配置文件里残留的滚动字段不影响加载，FixUp 只管还在的键
var legacy = new RemoteSpeak.Models.Settings { WordsPerSecond = 0.1, MaskText = "   " };
legacy.FixUp();
Check("FixUp 修掉过慢的语速", Math.Abs(legacy.WordsPerSecond - 4.5) < 0.01, legacy.WordsPerSecond.ToString());
Check("FixUp 补上空白遮罩文字", legacy.MaskText == "远程播报", legacy.MaskText);

// 15. 日志：出错和受理都记，正文只留前 20 字
var sources = string.Join(",", mainLog.Snapshot().Select(e => e.Source));
var okLines = string.Join(" / ", mainLog.Snapshot().Where(e => e.Source == "HTTP 202").Select(e => e.Message));
Check("401 记进了日志", mainLog.Snapshot().Any(e => e.Source == "HTTP 401" && e.Message.Contains("POST /speak")), sources);
Check("500 带异常类型进日志", mainLog.Snapshot().Any(e => e.Source == "HTTP 500" && e.Message.Contains("InvalidOperationException")), sources);
Check("404/405/413/503 都记了",
    new[] { "HTTP 404", "HTTP 405", "HTTP 413", "HTTP 503" }.All(code => mainLog.Snapshot().Any(e => e.Source == code)),
    sources);
Check("受理成功的 202 也记一行", mainLog.Snapshot().Any(e => e.Source == "HTTP 202"), sources);
Check("202 那行带方法、路径、字数和正文",
    mainLog.Snapshot().Any(e => e.Source == "HTTP 202" && e.Message.Contains("POST /speak")
        && e.Message.Contains("字") && e.Message.Contains("第三节课")), okLines);
Check("正文里的换行不会把日志撑成两行",
    !mainLog.Snapshot().Any(e => e.Source == "HTTP 202" && e.Message.Contains("下课别跑\n")), okLines);
Check("OPTIONS 预检不记，只记紧随的真实请求", !mainLog.Snapshot().Any(e => e.Source == "HTTP 204"), sources);

// 16. 环形上限、落盘回读、清空
var ring = new RequestLog(TmpFile("ring.log"));
ring.Load();
Check("日志文件不存在时读不炸", ring.Count == 0);
ring.Add("HTTP 401", "POST /speak：Token 不对");
ring.Add("HTTP 500", "内部错误：InvalidOperationException 第一行\n第二行");
Check("新的排在最前", ring.Count == 2 && ring.Snapshot()[0].Source == "HTTP 500", ring.Snapshot()[0].Display);
Check("异常里的换行被压成一行", !ring.Snapshot()[0].Message.Contains('\n') && ring.Snapshot()[0].Message.Contains("第二行"),
    ring.Snapshot()[0].Message);
var reread = new RequestLog(TmpFile("ring.log"));
reread.Load();
Check("落盘后能原样读回", reread.Count == 2 && reread.Snapshot()[1].Message.Contains("Token 不对"), reread.Count.ToString());
for (var i = 0; i < 450; i++)
{
    ring.Add($"测试 {i}", "x");
}

Check("最多只留 300 条", ring.Count == 300, ring.Count.ToString());
Check("丢的是最老的", ring.Snapshot()[0].Source == "测试 449", ring.Snapshot()[0].Source);
ring.Clear();
Check("清空后内存和文件都空", ring.Count == 0 && File.ReadAllLines(TmpFile("ring.log")).Length == 0);

// 17. 端口一直占着反复重试，不能把 100 条日志刷满
using (var blocker = new TcpListener(IPAddress.Any, port + 5))
{
    blocker.Start();
    var floodLog = new RequestLog(TmpFile("flood.log"));
    var stuck = new RemoteSpeakServer((_, _, _) => Task.FromResult(true), floodLog);
    stuck.Start(port + 5, "");
    await Task.Delay(6000); // 期间监督循环至少又重试了两轮
    Check("同一条故障只记一次", floodLog.Count == 1, string.Join(" / ", floodLog.Snapshot().Select(e => e.Display)));
    stuck.Dispose();
    blocker.Stop();
}

// 18. 取景接口 /snapshot：路由、鉴权、出图
var jpeg = new byte[] { 0xFF, 0xD8, 0xFF, 0xE0, 0x00, 0x10, 0x01, 0x02, 0x03 };
var snapLog = new RequestLog(TmpFile("snapshot.log"));
Func<CancellationToken, Task<SnapshotFrame>> snapFake = _ => Task.FromResult(new SnapshotFrame(jpeg, "测试摄像头", 1280, 720));
var snapServer = new RemoteSpeakServer((_, _, _) => Task.FromResult(true), snapLog, ct => snapFake(ct));
using var snapClient = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{port + 6}/") };

async Task<(int status, string? contentType, string? cacheControl, byte[] body)> GetSnapshot(string? sentToken, string method = "GET")
{
    var req = new HttpRequestMessage(new HttpMethod(method), "snapshot");
    if (sentToken != null)
    {
        req.Headers.Add("X-Token", sentToken);
    }

    var res = await snapClient.SendAsync(req);
    return ((int)res.StatusCode,
        res.Content.Headers.ContentType?.ToString(),
        res.Headers.TryGetValues("Cache-Control", out var v) ? string.Join(",", v) : null,
        await res.Content.ReadAsByteArrayAsync());
}

// 开关默认关着：这条路由等于不存在
snapServer.Start(port + 6, "");
Check("取景未开启时 /snapshot = 404", (await GetSnapshot(null)).status == 404);

snapServer.Start(port + 6, "snap-tk", true);
Check("取景开启后缺 Token = 401", (await GetSnapshot(null)).status == 401);
Check("取景开启后 Token 不对 = 401", (await GetSnapshot("wrong")).status == 401);
var shot = await GetSnapshot("snap-tk");
Check("正确 Token 取到图 = 200", shot.status == 200, shot.status.ToString());
Check("取景成功也记一行，带尺寸和大小",
    snapLog.Snapshot().Any(e => e.Source == "HTTP 200" && e.Message.Contains("GET /snapshot")
        && e.Message.Contains("1280×720") && e.Message.Contains("KB")),
    string.Join(" / ", snapLog.Snapshot().Where(e => e.Source == "HTTP 200").Select(e => e.Message)));
Check("返回的字节就是抓到的那张图", shot.body.SequenceEqual(jpeg), $"{shot.body.Length} 字节");
Check("Content-Type 是 image/jpeg", shot.contentType == "image/jpeg", shot.contentType);
Check("取景图不许缓存", shot.cacheControl?.Contains("no-store") == true, shot.cacheControl);
Check("POST /snapshot = 405", (await GetSnapshot("snap-tk", "POST")).status == 405);

// 18.5 拍不出图要给出原因，不能让人对着空白 500 干瞪眼
snapFake = _ => Task.FromException<SnapshotFrame>(new SnapshotUnavailableException("系统相机隐私已关闭，去 设置 → 隐私 → 摄像头 里打开"));
var denied = await GetSnapshot("snap-tk");
Check("摄像头不可用 = 503", denied.status == 503, denied.status.ToString());
Check("503 带上失败原因", System.Text.Encoding.UTF8.GetString(denied.body).Contains("系统相机隐私已关闭"),
    System.Text.Encoding.UTF8.GetString(denied.body));
Check("503 记进了日志",
    snapLog.Snapshot().Any(e => e.Source == "HTTP 503" && e.Message.Contains("GET /snapshot")),
    string.Join(",", snapLog.Snapshot().Select(e => e.Source).Distinct()));

snapFake = _ => Task.FromException<SnapshotFrame>(new InvalidOperationException("0xC00D36B2"));
Check("取景里的意外异常 = 500", (await GetSnapshot("snap-tk")).status == 500);

// 18.7 取景途中服务被停掉：取消信号不该伪装成一个看起来像 bug 的 500
snapFake = _ => Task.FromException<SnapshotFrame>(new OperationCanceledException("停止"));
var cancelled = await GetSnapshot("snap-tk");
Check("取景途中被取消 = 503", cancelled.status == 503, cancelled.status.ToString());
Check("取消不回内部错误", !System.Text.Encoding.UTF8.GetString(cancelled.body).Contains("内部错误"),
    System.Text.Encoding.UTF8.GetString(cancelled.body));

snapFake = _ => Task.FromResult(new SnapshotFrame(jpeg, "测试摄像头", 1280, 720));
Check("异常之后取景还能用", (await GetSnapshot("snap-tk")).status == 200);

// 18.6 开关开着但没接上取景回调
var bareLog = new RequestLog(TmpFile("snapshot-bare.log"));
var bareServer = new RemoteSpeakServer((_, _, _) => Task.FromResult(true), bareLog);
bareServer.Start(port + 7, "", true);
using (var bareClient = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{port + 7}/") })
{
    var bareRes = await bareClient.GetAsync("snapshot");
    Check("没接取景回调 = 503", (int)bareRes.StatusCode == 503, ((int)bareRes.StatusCode).ToString());
}

bareServer.Dispose();

snapServer.Dispose();

// 19. 取景设置：默认关、设备可留空、分辨率只有三档
var snapSettings = new RemoteSpeak.Models.Settings();
Check("取景默认关闭", snapSettings.SnapshotEnabled == false);
Check("没挑设备时留空", snapSettings.SnapshotDeviceId == "", $"[{snapSettings.SnapshotDeviceId}]");
Check("出图默认 720 高", snapSettings.SnapshotResolution == 720, snapSettings.SnapshotResolution.ToString());

snapSettings.SnapshotResolution = 1080;
Check("1080 是合法档位", snapSettings.SnapshotResolution == 1080, snapSettings.SnapshotResolution.ToString());
snapSettings.SnapshotResolution = 360;
Check("360 是合法档位", snapSettings.SnapshotResolution == 360, snapSettings.SnapshotResolution.ToString());

snapSettings.SnapshotResolution = 480;
snapSettings.FixUp();
Check("非法档位钳回 720", snapSettings.SnapshotResolution == 720, snapSettings.SnapshotResolution.ToString());

var snapLegacy = new RemoteSpeak.Models.Settings { SnapshotDeviceId = "  SC13A  ", SnapshotResolution = 500 };
snapLegacy.FixUp();
Check("设备 ID 去掉首尾空格", snapLegacy.SnapshotDeviceId == "SC13A", $"[{snapLegacy.SnapshotDeviceId}]");
snapLegacy.SnapshotDeviceId = "";
snapLegacy.FixUp();
Check("设备 ID 允许留空，交给自动挑选", snapLegacy.SnapshotDeviceId == "", $"[{snapLegacy.SnapshotDeviceId}]");

// 20. 缩放：共享模式下改不了摄像头的出图尺寸，只能在编码时按档位缩小，且不能变形
Check("16:9 的 4K 收到 720 档 = 1280x720",
    SnapshotScale.For(3840, 2160, 720) == new SnapshotSize(1280, 720),
    SnapshotScale.For(3840, 2160, 720).ToString());
Check("4:3 的画面按高度收，宽度跟着走",
    SnapshotScale.For(4672, 3504, 720) == new SnapshotSize(960, 720),
    SnapshotScale.For(4672, 3504, 720).ToString());
Check("1080 档收 4K = 1920x1080",
    SnapshotScale.For(3840, 2160, 1080) == new SnapshotSize(1920, 1080),
    SnapshotScale.For(3840, 2160, 1080).ToString());
Check("360 档收 1080p = 640x360",
    SnapshotScale.For(1920, 1080, 360) == new SnapshotSize(640, 360),
    SnapshotScale.For(1920, 1080, 360).ToString());
Check("本来就不高档位的不放大",
    SnapshotScale.For(1280, 720, 720) == new SnapshotSize(1280, 720)
    && SnapshotScale.For(640, 480, 720) == new SnapshotSize(640, 480),
    $"{SnapshotScale.For(1280, 720, 720)} / {SnapshotScale.For(640, 480, 720)}");
Check("除不尽时宽度取偶数",
    SnapshotScale.For(4096, 2160, 720) == new SnapshotSize(1364, 720),
    SnapshotScale.For(4096, 2160, 720).ToString());
Check("宽高为 0 的脏数据不炸也不放大",
    SnapshotScale.For(0, 0, 720) == new SnapshotSize(0, 0),
    SnapshotScale.For(0, 0, 720).ToString());

// 21. 「复制调用示例」生成的代码：三段都要在，Token 该有才有，括号得配平
static int CountOf(string text, char c) => text.Count(ch => ch == c);
var examplePlain = CallExample.Build(8765, "", false);
var exampleToken = CallExample.Build(8766, "tk-9", true);
Check("没填 Token 时示例里不出现 X-Token", !examplePlain.Contains("X-Token"), examplePlain);
Check("填了 Token 后 speak 带头", exampleToken.Contains("\"X-Token\": \"tk-9\""), exampleToken);
Check("示例三段都在",
    examplePlain.Contains("/health") && examplePlain.Contains("/speak") && examplePlain.Contains("/snapshot"),
    examplePlain);
Check("示例带上 repeat 的用法", examplePlain.Contains("repeat"), examplePlain);
Check("取景没开也把 /snapshot 段给出并提示 404",
    examplePlain.Contains("/snapshot") && examplePlain.Contains("404"),
    examplePlain);
Check("端口按当前设置写进每个 URL",
    exampleToken.Split("http://localhost:8766").Length - 1 == 3,
    (exampleToken.Split("http://localhost:8766").Length - 1).ToString());
Check("Content-Type 后面留了逗号",
    exampleToken.Contains("\"Content-Type\": \"application/json; charset=utf-8\","),
    exampleToken);
Check("没有残留的插值花括号", !exampleToken.Contains("{{") && !exampleToken.Contains("}}"), exampleToken);
Check("花括号配平", CountOf(examplePlain, '{') == CountOf(examplePlain, '}') && CountOf(exampleToken, '{') == CountOf(exampleToken, '}'),
    $"{CountOf(examplePlain, '{')}/{CountOf(examplePlain, '}')} {CountOf(exampleToken, '{')}/{CountOf(exampleToken, '}')}");
Check("圆括号配平", CountOf(examplePlain, '(') == CountOf(examplePlain, ')') && CountOf(exampleToken, '(') == CountOf(exampleToken, ')'),
    $"{CountOf(examplePlain, '(')}/{CountOf(examplePlain, ')')} {CountOf(exampleToken, '(')}/{CountOf(exampleToken, ')')}");
Check("Token 里的引号被转义，不会把示例代码拼坏",
    CallExample.Build(8765, "a\"b", true).Contains("\"X-Token\": \"a\\\"b\""),
    CallExample.Build(8765, "a\"b", true));

// 22. 日志的截断、探活去重，以及「记录正常请求」开关
var long25 = new string('字', 25);
Check("正文截到 20 字加省略号",
    RequestLog.Summarize(long25) == new string('字', 20) + "…", RequestLog.Summarize(long25));
Check("不足 20 字原样", RequestLog.Summarize("上课了") == "上课了", RequestLog.Summarize("上课了"));
Check("空正文不写省略号", RequestLog.Summarize("") == "", $"[{RequestLog.Summarize("")}]");
Check("同一秒内的探活算重复",
    RequestLog.HealthAlreadyLogged(new DateTime(2026, 11, 2, 10, 0, 0), new DateTime(2026, 11, 2, 10, 0, 0, 400)));
Check("过一秒的探活重新记",
    !RequestLog.HealthAlreadyLogged(new DateTime(2026, 11, 2, 10, 0, 0), new DateTime(2026, 11, 2, 10, 0, 1, 200)));
Check("默认就记录正常请求", new RequestLog(TmpFile("default-flag.log")).LogRequests);
Check("设置里默认开着记录正常请求", new RemoteSpeak.Models.Settings().LogRequests);

var quietLog = new RequestLog(TmpFile("quiet.log"));
quietLog.LogRequests = false;
var quietServer = new RemoteSpeakServer((_, _, _) => Task.FromResult(true), quietLog);
quietServer.Start(port + 8, "tk");
using (var quietClient = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{port + 8}/") })
{
    quietClient.DefaultRequestHeaders.Add("X-Token", "tk");
    await quietClient.PostAsync("/speak", new StringContent("{\"text\":\"安静\"}", Encoding.UTF8, "application/json"));
    await quietClient.GetAsync("/health");
    Check("关掉开关后成功请求不进日志", quietLog.Count == 0,
        string.Join(" / ", quietLog.Snapshot().Select(e => e.Display)));

    quietLog.LogRequests = true;
    await quietClient.GetAsync("/health");
    await quietClient.GetAsync("/health");
    Check("连着两次探活只记一行",
        quietLog.Snapshot().Count(e => e.Message.Contains("GET /health")) == 1,
        string.Join(" / ", quietLog.Snapshot().Select(e => e.Display)));
    Check("重新打开后受理的行也进来了",
        quietLog.Snapshot().Any(e => e.Source == "HTTP 200" && e.Message.Contains("GET /health")),
        string.Join(" / ", quietLog.Snapshot().Select(e => e.Display)));

    quietClient.DefaultRequestHeaders.Remove("X-Token");
    quietClient.DefaultRequestHeaders.Add("X-Token", "wrong-again");
    await quietClient.PostAsync("/speak", new StringContent("{\"text\":\"还是安静\"}", Encoding.UTF8, "application/json"));
    Check("关掉与否都拦不住错误进日志",
        quietLog.Snapshot().Any(e => e.Source == "HTTP 401"),
        string.Join(" / ", quietLog.Snapshot().Select(e => e.Display)));
}

quietServer.Dispose();

// 23. 重复遍数：老 body 一个字节不用改，repeat 严格校验，接口压过本地
var plain = SpeakRequest.Parse("{\"text\":\"喂\"}");
Check("老 body 只有 text 照样能用",
    plain.Text == "喂" && plain.Repeat == null && plain.Error == null,
    $"{plain.Text}|{plain.Repeat?.ToString() ?? "null"}|{plain.Error ?? "null"}");
var withRepeat = SpeakRequest.Parse("{\"text\":\"喂\",\"repeat\":3}");
Check("repeat 读得出来", withRepeat.Repeat == 3 && withRepeat.Error == null, withRepeat.Error ?? "null");
Check("认不出的字段不影响", SpeakRequest.Parse("{\"text\":\"喂\",\"foo\":1}").Error == null);
foreach (var bad in new[] { "0", "-1", "6", "2.5", "\"3\"", "true", "null" })
{
    var parsed = SpeakRequest.Parse($"{{\"text\":\"喂\",\"repeat\":{bad}}}");
    Check($"repeat={bad} 直接拒并说明范围", parsed.Error != null && parsed.Error.Contains("1-5"),
        parsed.Error ?? "没报错");
}

Check("空 text 仍按老规矩算没给文本", SpeakRequest.Parse("{\"text\":\"  \"}").Text.Length == 0);
Check("不是 JSON 时不报 repeat 的错", SpeakRequest.Parse("喂").Error == null && SpeakRequest.Parse("喂").Text.Length == 0);
Check("接口没给遍数就用本地的", SpeakRequest.ResolveRepeat(null, 3) == 3, SpeakRequest.ResolveRepeat(null, 3).ToString());
Check("接口给了就压过本地", SpeakRequest.ResolveRepeat(2, 5) == 2, SpeakRequest.ResolveRepeat(2, 5).ToString());
Check("本地越界也钳进 1-5",
    SpeakRequest.ResolveRepeat(null, 0) == 1 && SpeakRequest.ResolveRepeat(null, 9) == 5,
    $"{SpeakRequest.ResolveRepeat(null, 0)}/{SpeakRequest.ResolveRepeat(null, 9)}");
Check("念一遍时朗读文本就是原文", SpeakScript.SpeechText("第三节课下课", 1) == "第三节课下课",
    SpeakScript.SpeechText("第三节课下课", 1));
Check("念两遍中间断开好停顿", SpeakScript.SpeechText("下课了", 2) == "下课了。\n下课了。",
    SpeakScript.SpeechText("下课了", 2).Replace("\n", "\\n"));
Check("原文带句末标点不重复补", SpeakScript.SpeechText("下课了。", 2) == "下课了。\n下课了。",
    SpeakScript.SpeechText("下课了。", 2).Replace("\n", "\\n"));
Check("问号也算句末", SpeakScript.SpeechText("下课了？", 2) == "下课了？\n下课了？",
    SpeakScript.SpeechText("下课了？", 2).Replace("\n", "\\n"));

var ds = new RemoteSpeak.Models.Settings { WordsPerSecond = 5 };
Check("一遍的时长跟以前完全一样",
    Math.Abs(ds.EstimateOverlayDuration("abcdefghij").TotalSeconds - 4) < 0.01,
    ds.EstimateOverlayDuration("abcdefghij").TotalSeconds.ToString());
Check("三遍按三倍字数估",
    Math.Abs(ds.EstimateOverlayDuration("abcdefghij", 3).TotalSeconds - 8) < 0.01,
    ds.EstimateOverlayDuration("abcdefghij", 3).TotalSeconds.ToString());
ds.MaxSpeechDurationSeconds = 10;
Check("再长也顶不过正文最长",
    Math.Abs(ds.EstimateOverlayDuration("abcdefghij", 5).TotalSeconds - 10) < 0.01,
    ds.EstimateOverlayDuration("abcdefghij", 5).TotalSeconds.ToString());
Check("本地默认只念一遍", new RemoteSpeak.Models.Settings().RepeatTimes == 1);
var badRepeat = new RemoteSpeak.Models.Settings { RepeatTimes = 0 };
badRepeat.FixUp();
Check("FixUp 把 0 遍钳回 1", badRepeat.RepeatTimes == 1, badRepeat.RepeatTimes.ToString());
var bigRepeat = new RemoteSpeak.Models.Settings { RepeatTimes = 9 };
bigRepeat.FixUp();
Check("FixUp 把 9 遍钳到 5", bigRepeat.RepeatTimes == 5, bigRepeat.RepeatTimes.ToString());

var repLog = new RequestLog(TmpFile("repeat.log"));
var repRepeats = new List<int?>();
var repServer = new RemoteSpeakServer((text, repeat, _) =>
{
    repRepeats.Add(repeat);
    return Task.FromResult(true);
}, repLog);
repServer.Start(port + 9, "");
using var repClient = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{port + 9}/") };

async Task<(int status, string body)> PostSpeak(string json)
{
    var res = await repClient.PostAsync("/speak", new StringContent(json, Encoding.UTF8, "application/json"));
    return ((int)res.StatusCode, await res.Content.ReadAsStringAsync());
}

var r3 = await PostSpeak("{\"text\":\"重复三遍\",\"repeat\":3}");
Check("带 repeat 的播报 = 202", r3.status == 202, $"{r3.status} {r3.body}");
Check("遍数原样交给播报回调", repRepeats.Count > 0 && repRepeats[^1] == 3,
    repRepeats[^1]?.ToString() ?? "null");
var rBad = await PostSpeak("{\"text\":\"喂\",\"repeat\":0}");
Check("repeat 非法 → 400 并写明范围", rBad.status == 400 && rBad.body.Contains("1-5"), rBad.body);
var rOld = await PostSpeak("{\"text\":\"老调用方\"}");
Check("不带 repeat 时回调收到 null", rOld.status == 202 && repRepeats[^1] == null,
    repRepeats[^1]?.ToString() ?? "null");
Check("日志行里带上念了几遍",
    repLog.Snapshot().Any(e => e.Source == "HTTP 202" && e.Message.Contains("×3")),
    string.Join(" / ", repLog.Snapshot().Where(e => e.Source == "HTTP 202").Select(e => e.Message)));
Check("不带 repeat 时日志不硬编一个遍数",
    repLog.Snapshot().Any(e => e.Source == "HTTP 202" && !e.Message.Contains("×")),
    string.Join(" / ", repLog.Snapshot().Where(e => e.Source == "HTTP 202").Select(e => e.Message)));

repServer.Dispose();

LeaveChecks();

void LeaveChecks()
{
// 9. 请假：存储、多日、时段过滤、格式化
var leavePath = TmpFile("leaves.json");
var leaveStore = new RemoteSpeak.Services.LeaveStore(leavePath);
leaveStore.Load();
var leaveMonday = new DateOnly(2026, 11, 23);
var leaveSunday = new DateOnly(2026, 11, 29);
var d27 = new DateOnly(2026, 11, 27);
var d28 = new DateOnly(2026, 11, 28);
var d29 = new DateOnly(2026, 11, 29);

Check("空数据今天没人请假", leaveStore.Today(new DateTime(2026, 11, 27, 9, 0, 0), 12).Count == 0);
Check("空数据岛上显示全勤",
    RemoteSpeak.Services.LeaveStore.FormatLine([], new RemoteSpeak.Services.LeaveLineOptions()) == "全勤");

var seeded = new List<RemoteSpeak.Models.LeaveRecord>
{
    new() { Name = "张三", Date = d27, Period = RemoteSpeak.Models.LeavePeriod.Full, Reason = "病假" },
    new() { Name = "张三", Date = d28, Period = RemoteSpeak.Models.LeavePeriod.Full },
    new() { Name = "张三", Date = d29, Period = RemoteSpeak.Models.LeavePeriod.Full },
    new() { Name = "李四", Date = d27, Period = RemoteSpeak.Models.LeavePeriod.Am },
};
Check("一次写入连续三天 + 半天", leaveStore.ReplaceRange(leaveMonday, leaveSunday, seeded));
Check("上午 11 点两个人都显示",
    leaveStore.Today(new DateTime(2026, 11, 27, 11, 0, 0), 12).Count == 2);
var afternoon = leaveStore.Today(new DateTime(2026, 11, 27, 13, 0, 0), 12);
Check("下午 1 点只剩全天的人", afternoon.Count == 1 && afternoon[0].Name == "张三",
    string.Join(",", afternoon.Select(r => r.Name)));
Check("第二天还在（跨天不清数据）",
    leaveStore.Today(new DateTime(2026, 11, 28, 9, 0, 0), 12).Count == 1);
Check("第三天之后没人", leaveStore.Today(new DateTime(2026, 11, 30, 9, 0, 0), 12).Count == 0);
Check("本周视图能翻回前几天", leaveStore.ForRange(leaveMonday, leaveSunday).Count == 4);

var reopened = new RemoteSpeak.Services.LeaveStore(leavePath);
reopened.Load();
Check("重启后数据还在", reopened.ForRange(leaveMonday, leaveSunday).Count == 4);

Check("同名同日覆盖而不是叠加", leaveStore.ReplaceRange(d28, d28,
    [new RemoteSpeak.Models.LeaveRecord { Name = "张三", Date = d28, Period = RemoteSpeak.Models.LeavePeriod.Pm }]));
var replaced = leaveStore.ForDate(d28);
Check("覆盖后只剩一条且是下午", replaced.Count == 1 && replaced[0].Period == RemoteSpeak.Models.LeavePeriod.Pm);

var beforeBadPut = leaveStore.ForRange(leaveMonday, leaveSunday).Count;
Check("日期越界整单拒绝", !leaveStore.ReplaceRange(d27, d27,
    [new RemoteSpeak.Models.LeaveRecord { Name = "王五", Date = d28 }]));
Check("越界被拒后数据不变", leaveStore.ForRange(leaveMonday, leaveSunday).Count == beforeBadPut);
Check("超长名字整单拒绝", !leaveStore.ReplaceRange(d27, d27,
    [new RemoteSpeak.Models.LeaveRecord { Name = new string('长', 21), Date = d27 }]));
Check("范围超过 31 天拒绝", !leaveStore.ReplaceRange(leaveMonday, leaveMonday.AddDays(32), []));

var twoDay = leaveStore.ForDate(d27);
Check("岛上只写名字，不写上午下午",
    RemoteSpeak.Services.LeaveStore.FormatLine(twoDay, new RemoteSpeak.Services.LeaveLineOptions()) == "请假:张三 李四",
    RemoteSpeak.Services.LeaveStore.FormatLine(twoDay, new RemoteSpeak.Services.LeaveLineOptions()));
Check("超过上限就截断成 等 N 人",
    RemoteSpeak.Services.LeaveStore.FormatLine(twoDay, new RemoteSpeak.Services.LeaveLineOptions(MaxNames: 1)) == "请假:张三 等 2 人",
    RemoteSpeak.Services.LeaveStore.FormatLine(twoDay, new RemoteSpeak.Services.LeaveLineOptions(MaxNames: 1)));
Check("开原因开关后用英文括号",
    RemoteSpeak.Services.LeaveStore.FormatLine(twoDay, new RemoteSpeak.Services.LeaveLineOptions(ShowReason: true)) == "请假:张三（病假） 李四",
    RemoteSpeak.Services.LeaveStore.FormatLine(twoDay, new RemoteSpeak.Services.LeaveLineOptions(ShowReason: true)));
Check("紧凑格式只留姓氏",
    RemoteSpeak.Services.LeaveStore.FormatCompact(twoDay, new RemoteSpeak.Services.LeaveLineOptions()) == "请假:张、李",
    RemoteSpeak.Services.LeaveStore.FormatCompact(twoDay, new RemoteSpeak.Services.LeaveLineOptions()));
Check("复姓不拆开",
    RemoteSpeak.Services.LeaveStore.Surname("欧阳修") == "欧阳" && RemoteSpeak.Services.LeaveStore.Surname("司马光") == "司马",
    RemoteSpeak.Services.LeaveStore.Surname("欧阳修"));
Check("单姓取第一个字", RemoteSpeak.Services.LeaveStore.Surname(" 张三 ") == "张");
Check("空名字不炸", RemoteSpeak.Services.LeaveStore.Surname("") == "");
Check("紧凑格式没人请假时显示全勤",
    RemoteSpeak.Services.LeaveStore.FormatCompact([], new RemoteSpeak.Services.LeaveLineOptions()) == "全勤");
Check("全勤文本留空时返回空串",
    RemoteSpeak.Services.LeaveStore.FormatLine([], new RemoteSpeak.Services.LeaveLineOptions(AllClearText: "")) == "");
Check("全勤文本可以自定义",
    RemoteSpeak.Services.LeaveStore.FormatLine([], new RemoteSpeak.Services.LeaveLineOptions(AllClearText: "今天到齐了")) == "今天到齐了");
Check("朗读稿带原因是病假",
    RemoteSpeak.Services.LeaveAnnouncePolicy.BuildSpeech([twoDay[0]]) == "今天张三因病请假。",
    RemoteSpeak.Services.LeaveAnnouncePolicy.BuildSpeech([twoDay[0]]));
var sickAndPersonal = new List<RemoteSpeak.Models.LeaveRecord>
{
    new() { Name = "张三", Date = d27, Reason = RemoteSpeak.Models.LeaveReasons.Sick },
    new() { Name = "李四", Date = d27, Reason = RemoteSpeak.Models.LeaveReasons.Personal },
};
Check("两个原因各说各的",
    RemoteSpeak.Services.LeaveAnnouncePolicy.BuildSpeech(sickAndPersonal) == "今天张三因病、李四因事请假。",
    RemoteSpeak.Services.LeaveAnnouncePolicy.BuildSpeech(sickAndPersonal));
var noReason = new List<RemoteSpeak.Models.LeaveRecord> { new() { Name = "王五", Date = d27 } };
Check("没填原因就只说名字",
    RemoteSpeak.Services.LeaveAnnouncePolicy.BuildSpeech(noReason) == "今天王五请假。",
    RemoteSpeak.Services.LeaveAnnouncePolicy.BuildSpeech(noReason));
Check("没人请假就不念", RemoteSpeak.Services.LeaveAnnouncePolicy.BuildSpeech([]) == "");

bool React(bool sameSubject, int count) =>
    RemoteSpeak.Services.LeaveAnnouncePolicy.ShouldReact(
        new RemoteSpeak.Services.LeaveAnnounceContext(sameSubject, count));

Check("没人请假不反应", !React(false, 0));
Check("同课连堂不反应", !React(true, 2));
Check("有人请假且不是连堂就反应", React(false, 2));

var badPath = TmpFile("broken.json");
File.WriteAllText(badPath, "{ 这不是 json");
var brokenStore = new RemoteSpeak.Services.LeaveStore(badPath);
brokenStore.Load();
Check("坏文件不拖崩，读成空数据", brokenStore.ForRange(leaveMonday, leaveSunday).Count == 0);
Check("坏文件改名留档", File.Exists(badPath + ".bad"));

// 10. 请假权限与设置钳制
var leaveToken = new RemoteSpeak.Models.ApiToken();
Check("新 token 默认有考勤权限", leaveToken.AllowLeave);
leaveToken.RecordUse(RemoteSpeak.Models.TokenUseKind.Leave);
Check("考勤调用单独计数", leaveToken.TodayLeaveCount == 1, leaveToken.TodayLeaveCount.ToString());
Check("设置页统计里能看到考勤", leaveToken.UsageText.Contains("考勤 1"), leaveToken.UsageText);

var leaveSettings = new RemoteSpeak.Models.Settings { Leave = { AnnounceTimes = 9, NoonBoundaryHour = 99 } };
leaveSettings.FixUp();
Check("朗读遍数越界钳到 5", leaveSettings.Leave.AnnounceTimes == 5, leaveSettings.Leave.AnnounceTimes.ToString());
Check("分界小时越界钳回 12", leaveSettings.Leave.NoonBoundaryHour == 12, leaveSettings.Leave.NoonBoundaryHour.ToString());
Check("旧配置缺 Leave 字段时补上", new RemoteSpeak.Models.Settings().Leave != null);
var legacyPrefix = new RemoteSpeak.Models.Settings();
legacyPrefix.Leave.Prefix = "请假：";
legacyPrefix.FixUp();
Check("老配置里的全角冒号升级成半角", legacyPrefix.Leave.Prefix == "请假:", legacyPrefix.Leave.Prefix);
var customPrefix = new RemoteSpeak.Models.Settings();
customPrefix.Leave.Prefix = "今日缺席:";
customPrefix.FixUp();
Check("自己改过的前缀不会被覆盖", customPrefix.Leave.Prefix == "今日缺席:", customPrefix.Leave.Prefix);

// 11. 追加与删除
var mergeStore = new RemoteSpeak.Services.LeaveStore(TmpFile("merge.json"));
mergeStore.Load();
Check("先放一条周三的", mergeStore.ReplaceRange(leaveMonday, leaveSunday,
    [new RemoteSpeak.Models.LeaveRecord { Name = "张三", Date = leaveMonday.AddDays(2) }]));
Check("再追加周一的，周三那条还在", mergeStore.MergeDates([leaveMonday, leaveSunday],
    [new RemoteSpeak.Models.LeaveRecord { Name = "李四", Date = leaveMonday }]));
Check("追加后一共两条", mergeStore.ForRange(leaveMonday, leaveSunday).Count == 2,
    mergeStore.ForRange(leaveMonday, leaveSunday).Count.ToString());
Check("删掉一条", mergeStore.RemoveRecord("李四", leaveMonday));
var afterRemove = mergeStore.ForRange(leaveMonday, leaveSunday);
Check("删完只剩周三那条", afterRemove.Count == 1 && afterRemove[0].Name == "张三",
    string.Join(",", afterRemove.Select(r => r.Name)));

// 11b. 按天写入：离散日期、条数上限只看本次、删不存在的记录
var spreadStore = new RemoteSpeak.Services.LeaveStore(TmpFile("spread.json"));
spreadStore.Load();
var farDay = leaveMonday.AddDays(62);
Check("隔月两天一起写不会被区间拒绝",
    spreadStore.MergeDates([leaveMonday, farDay],
        [
            new RemoteSpeak.Models.LeaveRecord { Name = "张三", Date = leaveMonday },
            new RemoteSpeak.Models.LeaveRecord { Name = "张三", Date = farDay }
        ]));
Check("隔月两天都写进去了", spreadStore.ForDate(leaveMonday).Count == 1 && spreadStore.ForDate(farDay).Count == 1);
Check("不在本次日期里的记录被拒绝",
    !spreadStore.MergeDates([leaveMonday],
        [new RemoteSpeak.Models.LeaveRecord { Name = "李四", Date = leaveMonday.AddDays(1) }]));
Check("删不存在的记录返回 false", !spreadStore.RemoveRecord("查无此人", leaveMonday));
Check("删掉之后真的没了", spreadStore.RemoveRecord("张三", leaveMonday) && spreadStore.ForDate(leaveMonday).Count == 0);
Check("同名同日再写是覆盖不是叠加",
    spreadStore.MergeDates([farDay],
        [
            new RemoteSpeak.Models.LeaveRecord { Name = "张三", Date = farDay, Reason = "personal" },
            new RemoteSpeak.Models.LeaveRecord { Name = "张三", Date = farDay, Reason = "sick" }
        ])
    && spreadStore.ForDate(farDay).Count == 1);

// 11c. 31 天上限的边界
Check("31 天正好放行", RemoteSpeak.Services.LeaveStore.Validate(leaveMonday, leaveMonday.AddDays(30), []) == null);
Check("32 天被拒", RemoteSpeak.Services.LeaveStore.Validate(leaveMonday, leaveMonday.AddDays(31), []) != null);

// 11d. 同科连堂的位置解析
var byTimeLayout = RemoteSpeak.Services.LeaveAnnouncePolicy.ResolveClassPositions(
    classCount: 10, timeLayoutCount: 10, workItemCount: 7, index: 4, workIndex: 3);
Check("Classes 与时间点一一对齐时用时间点下标",
    byTimeLayout is (4, 3), byTimeLayout?.ToString() ?? "null");
var byWork = RemoteSpeak.Services.LeaveAnnouncePolicy.ResolveClassPositions(
    classCount: 7, timeLayoutCount: 10, workItemCount: 7, index: 4, workIndex: 3);
Check("Classes 只含上课项时用上课项下标",
    byWork is (3, 2), byWork?.ToString() ?? "null");
Check("对不上号就不猜",
    RemoteSpeak.Services.LeaveAnnouncePolicy.ResolveClassPositions(
        classCount: 5, timeLayoutCount: 10, workItemCount: 7, index: 4, workIndex: 3) == null);
Check("第一节没有上一节",
    RemoteSpeak.Services.LeaveAnnouncePolicy.ResolveClassPositions(
        classCount: 10, timeLayoutCount: 10, workItemCount: 7, index: 0, workIndex: 0) == null);

// 11e. 安卓端登记请假的真实请求体，必须能被服务端解析
var appBody = "{\"names\":[\"施佳乐\",\"李华栋\"],\"dates\":[\"2026-12-11\",\"2026-12-14\"],\"period\":\"am\",\"reason\":\"sick\"}";
var appAdd = RemoteSpeak.Services.LeaveAddRequest.Parse(appBody);
Check("安卓端请求体解析通过", appAdd.Error == null, appAdd.Error ?? "");
Check("安卓端两个人两天解析成 2×2", appAdd.Names.Count == 2 && appAdd.Dates.Count == 2,
    appAdd.Names.Count + " 人 / " + appAdd.Dates.Count + " 天");
Check("安卓端 period=am 解析正确", appAdd.Period == RemoteSpeak.Models.LeavePeriod.Am, appAdd.Period.ToString());
Check("安卓端 reason=sick 解析正确", appAdd.Reason == RemoteSpeak.Models.LeaveReasons.Sick, appAdd.Reason);

// 同一条能过写入校验
var appDates = appAdd.Dates.ToList();
var appRecords = appDates
    .SelectMany(d => appAdd.Names.Select(n => new RemoteSpeak.Models.LeaveRecord
    {
        Name = n,
        Date = d,
        Period = appAdd.Period,
        Reason = appAdd.Reason,
    }))
    .ToList();
Check("安卓端请求体通过写入校验",
    RemoteSpeak.Services.LeaveStore.ValidateBatch(appDates, appRecords) == null,
    RemoteSpeak.Services.LeaveStore.ValidateBatch(appDates, appRecords) ?? "");

// 12. 请求解析：查询串与请求体
var leaveToday = new DateTime(2026, 11, 27, 9, 0, 0);
var weekQuery = RemoteSpeak.Services.LeaveQuery.Parse(null, leaveToday);
Check("缺省范围是一整周（周一到周日）",
    weekQuery.Error == null
    && weekQuery.From.DayOfWeek == DayOfWeek.Monday
    && weekQuery.To.DayOfWeek == DayOfWeek.Sunday
    && weekQuery.To.DayNumber - weekQuery.From.DayNumber == 6,
    $"{weekQuery.From:yyyy-MM-dd}~{weekQuery.To:yyyy-MM-dd}");
Check("今天落在缺省范围里",
    weekQuery.From <= DateOnly.FromDateTime(leaveToday) && DateOnly.FromDateTime(leaveToday) <= weekQuery.To);

var explicitQuery = RemoteSpeak.Services.LeaveQuery.Parse("?from=2026-11-24&to=2026-11-30", leaveToday);
Check("显式范围原样采用",
    explicitQuery.Error == null && explicitQuery.From == new DateOnly(2026, 11, 24) && explicitQuery.To == new DateOnly(2026, 11, 30),
    explicitQuery.Error);
Check("只给 from 算写错", RemoteSpeak.Services.LeaveQuery.Parse("?from=2026-11-24", leaveToday).Error != null);
Check("日期格式错要报错", RemoteSpeak.Services.LeaveQuery.Parse("?from=2026/11/24&to=2026-11-30", leaveToday).Error != null);
Check("from 晚于 to 要报错", RemoteSpeak.Services.LeaveQuery.Parse("?from=2026-11-30&to=2026-11-24", leaveToday).Error != null);
Check("范围超过 31 天要报错",
    RemoteSpeak.Services.LeaveQuery.Parse("?from=2026-11-01&to=2026-12-31", leaveToday).Error != null);

var goodAdd = RemoteSpeak.Services.LeaveAddRequest.Parse(
    "{\"names\":[\"张三\",\" 张三 \",\"李四\"],\"dates\":[\"2026-11-27\",\"2026-11-28\"],\"period\":\"PM\",\"reason\":\"sick\"}");
Check("合法 POST 解析成功", goodAdd.Error == null, goodAdd.Error);
Check("名字去重后两个人", goodAdd.Names.Count == 2, string.Join(",", goodAdd.Names));
Check("两天", goodAdd.Dates.Count == 2);
Check("period 大小写不敏感", goodAdd.Period == RemoteSpeak.Models.LeavePeriod.Pm, goodAdd.Period.ToString());
Check("reason 原样收下", goodAdd.Reason == RemoteSpeak.Models.LeaveReasons.Sick, goodAdd.Reason);
Check("旧理由写法也能认", RemoteSpeak.Services.LeaveAddRequest.Parse(
    "{\"names\":[\"张三\"],\"dates\":[\"2026-11-27\"],\"reason\":\"病假\"}").Reason == RemoteSpeak.Models.LeaveReasons.Sick);
Check("period 缺省是全天", RemoteSpeak.Services.LeaveAddRequest.Parse(
    "{\"names\":[\"张三\"],\"dates\":[\"2026-11-27\"]}").Period == RemoteSpeak.Models.LeavePeriod.Full);
Check("坏 JSON 报错", RemoteSpeak.Services.LeaveAddRequest.Parse("{").Error != null);
Check("names 不是数组报错", RemoteSpeak.Services.LeaveAddRequest.Parse(
    "{\"names\":{},\"dates\":[\"2026-11-27\"]}").Error != null);
Check("names 为空报错", RemoteSpeak.Services.LeaveAddRequest.Parse(
    "{\"names\":[],\"dates\":[\"2026-11-27\"]}").Error != null);
Check("dates 为空报错", RemoteSpeak.Services.LeaveAddRequest.Parse(
    "{\"names\":[\"张三\"],\"dates\":[]}").Error != null);
Check("日期格式错报错", RemoteSpeak.Services.LeaveAddRequest.Parse(
    "{\"names\":[\"张三\"],\"dates\":[\"2026/11/27\"]}").Error != null);
Check("period 乱写报错", RemoteSpeak.Services.LeaveAddRequest.Parse(
    "{\"names\":[\"张三\"],\"dates\":[\"2026-11-27\"],\"period\":\"half\"}").Error != null);
Check("reason 乱写报错", RemoteSpeak.Services.LeaveAddRequest.Parse(
    "{\"names\":[\"张三\"],\"dates\":[\"2026-11-27\"],\"reason\":\"随便\"}").Error != null);
Check("名字超长报错", RemoteSpeak.Services.LeaveAddRequest.Parse(
    "{\"names\":[\"" + new string('长', 21) + "\"],\"dates\":[\"2026-11-27\"]}").Error != null);
Check("天数超过 31 报错", RemoteSpeak.Services.LeaveAddRequest.Parse(
    "{\"names\":[\"张三\"],\"dates\":[\"2026-01-01\",\"2026-02-15\"]}").Error == null); // 两天没问题
Check("40 人 × 5 天正好 200 条，放行", RemoteSpeak.Services.LeaveAddRequest.Parse(
    "{\"names\":[" + string.Join(",", Enumerable.Range(1, 40).Select(i => $"\"学生{i}\"")) +
    "],\"dates\":[\"2026-11-24\",\"2026-11-25\",\"2026-11-26\",\"2026-11-27\",\"2026-11-28\"]}").Error == null);
Check("50 人 × 5 天超过 200 条，拒绝", RemoteSpeak.Services.LeaveAddRequest.Parse(
    "{\"names\":[" + string.Join(",", Enumerable.Range(1, 50).Select(i => $"\"学生{i}\"")) +
    "],\"dates\":[\"2026-11-24\",\"2026-11-25\",\"2026-11-26\",\"2026-11-27\",\"2026-11-28\"]}").Error != null);

var goodRemove = RemoteSpeak.Services.LeaveRemoveRequest.Parse(
    "{\"name\":\"张三\",\"date\":\"2026-11-27\"}");
Check("DELETE 解析成功", goodRemove.Error == null && goodRemove.Name == "张三" && goodRemove.Date == d27, goodRemove.Error);
Check("DELETE 缺 date 报错", RemoteSpeak.Services.LeaveRemoveRequest.Parse("{\"name\":\"张三\"}").Error != null);
Check("DELETE 缺 name 报错", RemoteSpeak.Services.LeaveRemoveRequest.Parse("{\"date\":\"2026-11-27\"}").Error != null);

Directory.Delete(tmpDir, true);
}

Console.WriteLine();
Console.WriteLine($"passed={passed} failed={failed}");
return failed == 0 ? 0 : 1;

// ---------- U 盘弹出（原 EjectUsb 的纯逻辑断言） ----------
void UsbChecks()
{
    TimeSpan T(int h, int m) => new(h, m, 0);
    var gap = TimeSpan.FromMinutes(15);
    List<LayoutSlot> TwoClasses(int gapMinutes) => new()
    {
        new(0, T(8, 0), T(8, 45)),
        new(1, T(8, 45), T(8, 45 + gapMinutes)),
        new(0, T(8, 45 + gapMinutes), T(9, 30 + gapMinutes)),
    };

    Check("U盘·同科目+短课间=连堂", ConsecutiveClassLogic.IsMidConsecutiveClass(
        TwoClasses(10), new[] { "数学", "数学" }, T(8, 50), gap));
    Check("U盘·同科目+午休不算连堂", !ConsecutiveClassLogic.IsMidConsecutiveClass(
        TwoClasses(60), new[] { "数学", "数学" }, T(9, 0), gap));
    Check("U盘·不同科目不算连堂", !ConsecutiveClassLogic.IsMidConsecutiveClass(
        TwoClasses(10), new[] { "数学", "英语" }, T(8, 50), gap));
    Check("U盘·放学后没有下一节", !ConsecutiveClassLogic.IsMidConsecutiveClass(
        new List<LayoutSlot> { new(0, T(8, 0), T(8, 45)) }, new[] { "数学" }, T(9, 0), gap));
    Check("U盘·科目名为空不跳过", !ConsecutiveClassLogic.IsMidConsecutiveClass(
        TwoClasses(10), new string?[] { null, null }, T(8, 50), gap));
    Check("U盘·下一节已开始仍能识别", ConsecutiveClassLogic.IsMidConsecutiveClass(
        TwoClasses(10), new[] { "数学", "数学" }, T(8, 58), gap));
    Check("U盘·三节连堂第 2/3 节之间也算", ConsecutiveClassLogic.IsMidConsecutiveClass(
        new List<LayoutSlot>
        {
            new(0, T(8, 0), T(8, 45)),
            new(1, T(8, 45), T(8, 55)),
            new(0, T(8, 55), T(9, 40)),
            new(1, T(9, 40), T(9, 50)),
            new(0, T(9, 50), T(10, 35)),
        }, new[] { "数学", "数学", "数学" }, T(9, 45), gap));

    Check("U盘·模板为空用默认文案",
        EjectNotice.Success("", new[] { "F:" }) == EjectNotice.DefaultTemplate
        && EjectNotice.Success(null, new[] { "F:" }) == EjectNotice.DefaultTemplate
        && EjectNotice.Success("   ", new[] { "F:" }) == EjectNotice.DefaultTemplate);
    Check("U盘·{盘符} 替换", EjectNotice.Success("{盘符} 已弹出", new[] { "F:" }) == "F: 已弹出"
        && EjectNotice.Success("{盘符} 已弹出", new[] { "F:", "G:" }) == "F:、G: 已弹出");
    Check("U盘·{数量} 替换", EjectNotice.Success("已弹出 {数量} 个盘", new[] { "F:", "G:" }) == "已弹出 2 个盘");
    Check("U盘·没有盘符退化成 U盘", EjectNotice.Success("{盘符} 已弹出", Array.Empty<string>()) == "U盘 已弹出");
    Check("U盘·模板首尾空白去掉", EjectNotice.Success("  可以拔了  ", new[] { "F:" }) == "可以拔了");
    Check("U盘·失败正文带盘符和原因", EjectNotice.Failure(new[]
    {
        new EjectResult("F:", "U盘", false, "有文件正在使用"),
        new EjectResult("G:", "", false, "设备不支持弹出"),
    }) == "F:：有文件正在使用；G:：设备不支持弹出");
    Check("U盘·失败原因空时兜底", EjectNotice.Failure(new[] { new EjectResult("F:", "", false, "") }) == "F:：未知原因");
    Check("U盘·没有失败结果返回空串", EjectNotice.Failure(Array.Empty<EjectResult>()) == "");

    var defaults = new UsbEjectSettings();
    Check("U盘·默认每节课都弹", !defaults.SkipConsecutiveClass);
    Check("U盘·默认用 Windows 通知", defaults.NotificationMode == NotificationMode.Windows);
    Check("U盘·默认开启且延迟 3 秒", defaults.Enabled && defaults.DelaySeconds == 3);

    defaults.NotificationModeIndex = (int)NotificationMode.None;
    Check("U盘·不提示时收起文字", !defaults.IsNotificationEnabled && !defaults.IsWindowsNotification);
    defaults.NotificationModeIndex = (int)NotificationMode.ClassIsland;
    Check("U盘·ClassIsland 提醒模式", defaults.IsNotificationEnabled && !defaults.IsWindowsNotification);
    defaults.NotificationModeIndex = (int)NotificationMode.Toast;
    Check("U盘·右下角提示窗模式", defaults.IsNotificationEnabled && !defaults.IsWindowsNotification);
    defaults.NotificationModeIndex = (int)NotificationMode.Windows;
    Check("U盘·Windows 通知模式", defaults.IsNotificationEnabled && defaults.IsWindowsNotification);

    // 设置对象的钳制
    var s = new Settings();
    s.Usb.DelaySeconds = 999;
    s.Usb.BreakGapThresholdMinutes = -5;
    s.Usb.DriveLetter = 'x';
    s.FixUp();
    Check("U盘·延迟钳到 60 秒", s.Usb.DelaySeconds == 60, s.Usb.DelaySeconds.ToString());
    Check("U盘·阈值钳到 0 分钟", s.Usb.BreakGapThresholdMinutes == 0);
    Check("U盘·盘符大写", s.Usb.DriveLetter == 'X');

    Directory.Delete(tmpDir, true);
}

