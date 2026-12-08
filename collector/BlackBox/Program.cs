// BlackBox 수집기 콘솔판 — 수집·버퍼·덤프만 한다. 분석 없음, 자동 조치 없음, 마킹 전 디스크 쓰기 없음.
// v0.2: 자동 감지 마킹 (Application 1000/1001, System 41/4101/WHEA 수신 → 즉시 자동 덤프)
// v0.7: 조립은 Hosting/CollectorHost 로 옮김 — 참여자판(participant/BlackBox.Participant)과 같은 조립을 쓴다.
using BlackBox.Bench;
using BlackBox.Core;
using BlackBox.Hosting;
using BlackBox.Marking;
using BlackBox.Sources;

try { Console.OutputEncoding = System.Text.Encoding.UTF8; } catch { }

if (args.Contains("--bench-snapshot"))
{
    SnapshotBench.Run();
    return;
}
if (args.Contains("--bench-sensors"))
{
    SnapshotBench.RunSensors();
    return;
}
if (Array.IndexOf(args, "--verify-eventlog") is var vi && vi >= 0)
{
    // 과거 이벤트 로그를 실시간 구독과 같은 파서·분류기로 다시 읽는다 (읽기 전용, 덤프 없음). 인자: 일수(생략·0 = 로그 전체)
    int days = vi + 1 < args.Length && int.TryParse(args[vi + 1], out var d) ? d : 0;
    Console.WriteLine(Json.Serialize(EventLogSource.VerifyHistory(days), indented: true));
    return;
}

if (Array.IndexOf(args, "--resource-recent") is var ri && ri >= 0)
{
    // 이미 만든 덤프의 events.json 에서 엔진용 최근 자원 요약(resource_recent)을 다시 계산해 출력한다 (읽기 전용, 수집 없음).
    // 요약 규칙을 바꿨을 때 예전 덤프로 확인하는 용도.
    if (ri + 1 >= args.Length || !File.Exists(args[ri + 1])) { Console.Error.WriteLine("usage: BlackBox --resource-recent <events.json>"); Environment.ExitCode = 2; return; }
    // 마킹 시각을 함께 준다(12/4): 프로세스 행의 started_sec_before_mark 가 원래 덤프와 같게 나온다. 살아 있는 프로세스는 묻지 않는다(재생).
    var (replay, replayMark) = ReadDumpEvents(args[ri + 1]);
    Console.WriteLine(Json.Serialize(RecentResources.Summarize(replay, replayMark), indented: true));
    return;
}
if (Array.IndexOf(args, "--hang-waits") is var hi && hi >= 0)
{
    // 같은 용도: events.json 에서 hang_waits(응답 없던 창과 그 대기 사슬)를 다시 계산해 출력한다.
    if (hi + 1 >= args.Length || !File.Exists(args[hi + 1])) { Console.Error.WriteLine("usage: BlackBox --hang-waits <events.json>"); Environment.ExitCode = 2; return; }
    var (replay, markedAt) = ReadDumpEvents(args[hi + 1]);
    Console.WriteLine(Json.Serialize(HangWaits.Summarize(replay, markedAt), indented: true));
    return;
}
if (Array.IndexOf(args, "--minidump") is var mdi && mdi >= 0)
{
    // 2026-12-09: 블루스크린 미니덤프 하나에서 코드 · 인자 · 원인 드라이버를 읽어 출력한다(KernelMinidump — 기록에 넣는 것과 같은 코드)
    if (mdi + 1 >= args.Length || !File.Exists(args[mdi + 1])) { Console.Error.WriteLine("usage: BlackBox --minidump <file.dmp>"); Environment.ExitCode = 2; return; }
    var md = KernelMinidump.Read(args[mdi + 1]);
    Console.WriteLine(Json.Serialize(new { md.Status, bugcheck = $"0x{md.BugCheck:X}", @params = md.Params.Select(x => $"0x{x:X}").ToArray(), md.DriverCount, md.Culprit, md.Why }, indented: true));
    return;
}
if (Array.IndexOf(args, "--watch-hung-windows") is var wi && wi >= 0)
{
    // 응답 없는 창 소스만 켜서 N초 동안 무엇을 적는지 본다 (읽기 전용, 덤프 없음, 다른 소스 없음). 새 PC 에서 이 신호가 나오는지 확인하는 용도.
    int watchSec = wi + 1 < args.Length && int.TryParse(args[wi + 1], out var ws) ? ws : 30;
    // --json (12/4): 사람이 읽는 줄 없이 요약 한 줄만 낸다. 마킹 뒤에도 창이 멈춰 있을 때 실행기(ce-exec observe)가 이 모드로
    // 지금의 대기 사슬을 읽어 간다 — 읽기만 하고, 파일은 쓰지 않는다. --mark-time <ISO 시각>: "마킹 몇 초 전"을 그 시각 기준으로 센다(음수 = 마킹 뒤).
    bool watchJson = args.Contains("--json");
    DateTimeOffset? watchMark = Array.IndexOf(args, "--mark-time") is var mti && mti >= 0 && mti + 1 < args.Length
        && DateTimeOffset.TryParse(args[mti + 1], System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.RoundtripKind, out var mt) ? mt : null;
    var seen = new List<SignalEvent>();
    using var hung = new HungWindowSource();
    hung.OnSignal += e => { lock (seen) seen.Add(e); if (!watchJson) Console.WriteLine($"{e.Timestamp:HH:mm:ss.fff} {e.PayloadJson}"); };
    var watchStart = hung.Start();
    if (!watchJson) Console.WriteLine($"[source] {Json.Serialize(watchStart)}");
    Thread.Sleep(watchSec * 1000);
    hung.Stop();
    lock (seen)
    {
        var summary = HangWaits.Summarize(seen, watchMark ?? DateTimeOffset.Now);
        if (watchJson) Console.WriteLine(Json.Serialize(new { observed_at = DateTimeOffset.Now, seconds = watchSec, source = watchStart, hang_waits = summary }));
        else Console.WriteLine("hang_waits = " + Json.Serialize(summary, indented: true));
    }
    return;
}
if (Array.IndexOf(args, "--list-browser-extensions") is var bi && bi >= 0)
{
    // 브라우저 확장 목록을 한 번 읽어 출력한다 (2026-12-04, 읽기 전용, 덤프 없음, 파일 쓰기 없음). 상시 수집하지 않는다 —
    // 사용자가 허락했을 때 실행기(ce-exec --allow-observe browser_extensions)가 부른다(docs/handoff.md 7절 13번).
    // 인자: chrome | edge | brave | vivaldi | whale | all. --json: 한 줄. --mark-time <ISO 시각>: "표시 며칠 전에 설치·갱신"의 기준.
    string which = bi + 1 < args.Length && !args[bi + 1].StartsWith("--") ? args[bi + 1] : "all";
    bool extJson = args.Contains("--json");
    DateTimeOffset extMark = Array.IndexOf(args, "--mark-time") is var emi && emi >= 0 && emi + 1 < args.Length
        && DateTimeOffset.TryParse(args[emi + 1], System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.RoundtripKind, out var em) ? em : DateTimeOffset.Now;
    object extResult;
    try { extResult = BrowserExtensions.ReadAll(which, Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), extMark); }
    catch (Exception ex) { extResult = new { browsers = new[] { new { browser = which, profiles = Array.Empty<object>(), status = "unavailable", reason = $"{ex.GetType().Name}: {ex.Message}" } } }; }
    // 결과에 경로는 없지만, 확장 이름 · 메시지에 사용자 폴더가 섞여 들어오는 경우를 막는다(CLAUDE.md 6)
    string extText = Sanitizer.SanitizeJson(Json.Serialize(new { observed_at = DateTimeOffset.Now, browser_extensions = extResult }, indented: !extJson));
    Console.WriteLine(extText);
    return;
}
if (Array.IndexOf(args, "--process-exits") is var pi && pi >= 0)
{
    // 같은 용도: events.json 에서 process_exits(창 안에서 끝난 프로세스의 종료 코드)를 다시 계산해 출력한다. 둘째 인자 = 마킹 대상 프로그램(없어도 된다).
    if (pi + 1 >= args.Length || !File.Exists(args[pi + 1])) { Console.Error.WriteLine("usage: BlackBox --process-exits <events.json> [target process]"); Environment.ExitCode = 2; return; }
    var (replay, markedAt) = ReadDumpEvents(args[pi + 1]);
    string? target = pi + 2 < args.Length && !args[pi + 2].StartsWith("--") ? args[pi + 2] : null;
    Console.WriteLine(Json.Serialize(ProcessExits.Summarize(replay, markedAt, target), indented: true));
    return;
}

// 덤프의 events.json → 버퍼 이벤트와 마킹 시각. 마킹 시각이 파일에 없으면(배열만 있는 옛 형식) 마지막 이벤트 시각을 쓴다.
static (List<SignalEvent> Events, DateTimeOffset MarkTime) ReadDumpEvents(string path)
{
    using var doc = System.Text.Json.JsonDocument.Parse(File.ReadAllText(path));
    bool isArray = doc.RootElement.ValueKind == System.Text.Json.JsonValueKind.Array;
    var arr = isArray ? doc.RootElement : doc.RootElement.GetProperty("events");
    var list = new List<SignalEvent>();
    foreach (var e in arr.EnumerateArray())
        list.Add(new SignalEvent(e.GetProperty("t").GetDateTimeOffset(), e.GetProperty("source").GetString() ?? "", e.GetProperty("payload").GetRawText()));
    DateTimeOffset mark = !isArray && doc.RootElement.TryGetProperty("markTime", out var mt) && mt.TryGetDateTimeOffset(out var m)
        ? m
        : list.Count > 0 ? list[^1].Timestamp : DateTimeOffset.Now;
    return (list, mark);
}

var host = new CollectorHost(new CollectorHostOptions
{
    DumpRoot = Path.Combine(Environment.CurrentDirectory, "dumps"),
    Edition = "console",
    // PC 가 굳었을 때도 표시·덤프가 처리되도록 자기 우선순위만 올린다. 끄려면 --normal-priority (2026-12-03)
    RaiseOwnPriority = !args.Contains("--normal-priority"),
    WatchHungWindows = !args.Contains("--no-hung-windows"),
    WatchBrowserCrashReports = !args.Contains("--no-browser-crash-reports"),
    MarkOnCrashExitCodes = !args.Contains("--no-crash-exit-codes"),
    // 12/5 저녁: WHEA 전부 · 저장장치 오류(버퍼만) · NVML 클럭 사유 · 표시 순간의 드라이버 변경 · 디스크 건강 · PCIe · 메모리. 끄려면 --no-hardware-signals
    HardwareSignals = !args.Contains("--no-hardware-signals"),
});
host.Start();
var markService = host.Marks;

using var hotkey = new HotkeyListener();
var hotkeyStatus = hotkey.Start(() => markService.MarkManual("hotkey"));
host.Statuses.Add(hotkeyStatus);
Console.WriteLine($"[source] {Json.Serialize(hotkeyStatus)}");

var pre = host.Options.Pre;
var post = host.Options.Post;
Console.WriteLine($"[ready] 버퍼 {pre.TotalMinutes:0}분 유지, 마킹 윈도 -{pre.TotalMinutes:0}분~+{post.TotalSeconds:0}초, 모듈 스냅샷 전략={host.Strategy}");
Console.WriteLine("[ready] 수동 마킹: Ctrl+Shift+F12 또는 m+Enter (증상·대상 지정: m slow blender) | 버퍼 통계: s+Enter | 종료: q+Enter");

while (true)
{
    var line = Console.ReadLine();
    if (line == null) break; // stdin EOF
    // 표준 입력을 UTF-8 로 넘기는 호출자는 첫 줄 앞에 BOM 을 붙이기도 한다. 이쪽도 UTF-8 로 읽었다면 U+FEFF 로 남으므로 떼어 낸다.
    // (이쪽 입력 코드 페이지가 다르면 깨진 글자로 읽혀 여기서 못 고친다 — 호출자가 ASCII 로 보내야 한다. 11/12 lab/vm/guest-case.ps1)
    var cmd = line.Trim().TrimStart('﻿').Trim();
    if (cmd.StartsWith("m ", StringComparison.OrdinalIgnoreCase))
    {
        // m [증상] [대상]  예: m slow blender / m freeze / m Unity.exe
        var manual = ManualMark.Parse(cmd[2..]);
        markService.MarkManual("console", manual);
        continue;
    }
    if (cmd.StartsWith("repeat-ok ", StringComparison.OrdinalIgnoreCase))
    {
        // repeat-ok <프로그램>: 그 프로그램의 자동 덤프를 1시간 6건 상한에서 뺀다(반복 시연의 스테이션이 보낸다 — 2026-12-06). 다시 켜면 풀린다.
        markService.AllowRepeats(cmd[10..]);
        continue;
    }
    switch (cmd.ToLowerInvariant())
    {
        case "m":
            markService.MarkManual("console");
            break;
        case "s":
            var (count, bytes) = host.Buffer.Stats;
            var bySource = host.Buffer.StatsBySource()
                .ToDictionary(kv => kv.Key, kv => new { count = kv.Value.Count, bytes = kv.Value.Bytes });
            var etw = host.Etw.Counters;
            Console.WriteLine($"[stats] {Json.Serialize(new
            {
                at = DateTimeOffset.Now,
                bufferEvents = count,
                approxBytes = bytes,
                approxKB = Math.Round(bytes / 1024.0, 1),
                bySource,
                etwCounters = new { imageLoadTotal = etw.ImageLoadTotal, imageLoadKept = etw.ImageLoadKept, processEvents = etw.ProcessEvents },
                rollup = new { minutes = host.Rollup.Count, approxKB = Math.Round(host.Rollup.ApproxBytes / 1024.0, 1) },
                gcTotalMB = Math.Round(GC.GetTotalMemory(false) / 1048576.0, 1),
            })}");
            break;
        case "q":
            goto shutdown;
        case "":
            break;
        default:
            Console.WriteLine("[help] m=마킹, m <증상> <대상>=지정 마킹(증상: slow freeze app_crash fps_drop …), s=통계, repeat-ok <프로그램>=그 프로그램의 자동 덤프 1시간 상한 풀기(반복 시연), q=종료");
            break;
    }
}

shutdown:
Console.WriteLine("[shutdown] 진행 중인 덤프 대기...");
host.Stop(TimeSpan.FromSeconds(60));
var finalStats = host.Buffer.Stats;
Console.WriteLine($"[exit] {Json.Serialize(new { bufferEvents = finalStats.Count, approxBytes = finalStats.ApproxBytes })}");
