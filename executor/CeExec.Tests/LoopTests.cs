using System.Text.Encodings.Web;
using System.Text.Json;
using CeExec;
using Xunit;

namespace CeExec.Tests;

/// <summary>
/// 한 바퀴(ce-exec loop)의 순서 규칙. 엔진 · 수집기 · PC 를 전부 가짜로 바꿔 끼운다 — 무엇을 어떤 순서로 불렀고 무엇을 끝냈는지만 본다.
/// 파일은 시험용 임시 폴더에만 쓴다.
/// </summary>
public sealed class LoopTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "ceexec-loop-" + Guid.NewGuid().ToString("N"));
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping, PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower };

    public LoopTests() => Directory.CreateDirectory(_dir);
    public void Dispose() { try { Directory.Delete(_dir, true); } catch { } }

    // 첫 진단: 가리키는 기록이 없다(약한 진단). 첫 단계는 넓은 점검("의심 프로그램 끝내기")이고, 관찰을 청한다 — 12/4 게스트 기록의 모양 그대로
    private const string WeakFirst = """
        {"weak_evidence":true,
         "candidates":[{"label":"Microsoft Defender (Windows Defender)","category":"antivirus","probability":0.4344}],
         "plan":{"steps":[{"check_id":"pause_other_sw@other_sw:notepad","action":{"action_id":"a_stop_suspect","automation":"stop_process:Notepad","execution":"auto","label":"의심 프로그램 끝내기"}}]},
         "follow_up":{"checked":["CPU: 평균 24.6%"],"observe":[{"id":"hung_window_waits","automation":"observe:hung_windows","level":0,"label":"읽기","why":""}]}}
        """;
    // 관찰 뒤의 진단: 멈춘 프로그램이 기다리던 상대
    private const string AfterObservation = """
        {"weak_evidence":false,
         "candidates":[{"label":"PrintQueueHelper (멈춘 프로그램이 기다리던 상대)","category":"wait_other","probability":0.4947}],
         "plan":{"steps":[{"check_id":"wait_partner_release@wait_other:printqueuehelper","action":{"action_id":"a_wait_partner_end","automation":"stop_process:PrintQueueHelper","execution":"auto","label":"상대 끝내기"}}]}}
        """;
    private const string BareSnapshot = """
        {"marked_at":"2026-12-04T03:00:49.5463671+09:00","symptom":{"type":"freeze","target_process":""}}
        """;
    private const string SnapshotWithChain = """
        {"marked_at":"2026-12-04T03:00:49.5463671+09:00","symptom":{"type":"freeze","target_process":""},
         "hang_waits":{"windows":[{"process":"ThumbCacheBuilder","pid":4242,"chain":[
           {"kind":"thread","status":"blocked","pid":4242,"process":"ThumbCacheBuilder"},{"kind":"send-message","status":"owned"},
           {"kind":"thread","status":"blocked","pid":5151,"process":"PrintQueueHelper"}]}]}}
        """;
    private const string Watched = """{"observed_at":"2026-12-04T03:01:40+09:00","seconds":13,"source":{"status":"ok"},"hang_waits":{"windows":[{"process":"ThumbCacheBuilder","pid":4242,"tid":77,"first_seen_sec_before_mark":-38,"last_seen_sec_before_mark":-50,"hung_sec":12,"observations":2,"state":"hung","chain":[{"kind":"thread","status":"blocked","pid":4242,"process":"ThumbCacheBuilder","tid":77},{"kind":"send-message","status":"owned"},{"kind":"thread","status":"blocked","pid":5151,"process":"PrintQueueHelper","tid":9}],"cycle":false}]}}""";
    private const string WatchedNothing = """{"observed_at":"2026-12-04T03:01:40+09:00","seconds":13,"hang_waits":null}""";

    private sealed class Rig
    {
        public readonly ExecutorTests.FakeOps Ops = ExecutorTests.Pc();
        public readonly List<string> Log = new();
        public readonly List<string> Diagnosed = new();     // 엔진에 넘긴 스냅샷 파일 이름, 부른 순서대로
        public int CollectorRuns;
        public LoopResult Result = new();
    }

    private Rig Run(string snapshot, Func<string, string?> engineAnswer, string collectorStdout, int level, bool yes = false)
    {
        var rig = new Rig();
        rig.Ops.Procs.Add(new ProcInfo(6161, "Notepad", @"C:\Windows\notepad.exe", null, null));   // 첫 진단의 넓은 점검이 가리키는 것 — 끝나면 안 된다
        string snapPath = Path.Combine(_dir, "engine-snapshot.json");
        File.WriteAllText(snapPath, snapshot);
        void Log(string what, object? _) => rig.Log.Add(what);
        var observer = new Observer((_, _) => { rig.CollectorRuns++; return (0, collectorStdout, null); }, Log);
        var executor = new Executor(rig.Ops, Log, _ => true) { VerifySeconds = 10 };
        var loop = new Loop((snap, outPath) =>
        {
            rig.Diagnosed.Add(Path.GetFileName(snap));
            string? answer = engineAnswer(Path.GetFileName(snap));
            if (answer == null) return "엔진이 진단을 쓰지 않았습니다(종료 코드 3).";
            File.WriteAllText(outPath, answer);
            return null;
        }, observer, executor, Log, Json);
        rig.Result = loop.Run(snapPath, _dir, level, yes);
        return rig;
    }

    [Fact]
    public void A_weak_diagnosis_is_followed_by_the_observation_and_the_second_diagnosis_is_what_gets_executed()
    {
        var rig = Run(BareSnapshot, snap => snap == "snapshot-observed.json" ? AfterObservation : WeakFirst, Watched, level: 1);
        var r = rig.Result;
        Assert.Equal("done", r.Outcome);
        Assert.Equal(new[] { "engine-snapshot.json", "snapshot-observed.json" }, rig.Diagnosed);
        Assert.True(r.First!.WeakEvidence);
        Assert.Equal(new[] { "observe:hung_windows" }, r.First.Asked);
        Assert.Equal("observed", r.Observe!.Outcome);
        Assert.False(r.Second!.WeakEvidence);
        Assert.Equal("wait_other", r.Second.Category);
        Assert.Equal("executed", r.Executor!.Outcome);
        Assert.Equal("recovered", r.Executor.Verification);
        Assert.Equal(new[] { 5151 }, rig.Ops.Killed);                       // 끝낸 것은 둘째 진단의 상대뿐 — 첫 진단의 "의심 프로그램"은 그대로다
        // 읽기가 조치보다 먼저다
        Assert.True(rig.Log.IndexOf("observe_started") < rig.Log.IndexOf("restore_point"));
        Assert.True(rig.Log.IndexOf("diagnosis_2") < rig.Log.IndexOf("restore_point"));
        foreach (var f in new[] { "diagnosis.json", "observe.json", "snapshot-observed.json", "diagnosis-2.json", "result.json", "loop.json" })
            Assert.True(File.Exists(Path.Combine(_dir, f)), f);
        using var saved = JsonDocument.Parse(File.ReadAllText(Path.Combine(_dir, "loop.json")));
        Assert.Equal("done", saved.RootElement.GetProperty("outcome").GetString());
        Assert.True(saved.RootElement.GetProperty("first").GetProperty("weak_evidence").GetBoolean());
    }

    [Fact]
    public void When_the_observation_sees_nothing_the_weak_diagnosis_ends_nothing()
    {
        // 창이 이미 풀렸다: 관찰이 더한 것이 없으니 다시 진단하지 않고, 남은 것은 약한 진단이다 — 수준 1 을 골랐어도 실행하지 않는다
        var rig = Run(BareSnapshot, _ => WeakFirst, WatchedNothing, level: 1);
        var r = rig.Result;
        Assert.Equal("done", r.Outcome);
        Assert.Single(rig.Diagnosed);
        Assert.Equal(1, rig.CollectorRuns);
        Assert.Equal("nothing_seen", r.Observe!.Outcome);
        Assert.Null(r.Second);
        Assert.Equal("weak_evidence", r.Executor!.Outcome);
        Assert.Empty(rig.Ops.Killed);
        Assert.Empty(rig.Ops.Started);
    }

    [Fact]
    public void A_diagnosis_that_asks_for_nothing_goes_straight_to_the_step()
    {
        var rig = Run(SnapshotWithChain, _ => AfterObservation, Watched, level: 1);
        Assert.Equal("done", rig.Result.Outcome);
        Assert.Equal(0, rig.CollectorRuns);                                  // 청하지 않은 관찰은 하지 않는다
        Assert.Null(rig.Result.Observe);
        Assert.Null(rig.Result.Second);
        Assert.Equal("executed", rig.Result.Executor!.Outcome);
        Assert.Equal(new[] { 5151 }, rig.Ops.Killed);
    }

    [Fact]
    public void At_level_0_the_loop_reads_and_diagnoses_but_ends_nothing()
    {
        var rig = Run(BareSnapshot, snap => snap == "snapshot-observed.json" ? AfterObservation : WeakFirst, Watched, level: 0);
        Assert.Equal(1, rig.CollectorRuns);                                  // 관찰은 읽기 전용이라 수준 0 에서 된다
        Assert.Equal("wait_other", rig.Result.Second!.Category);             // 누구인지는 말한다
        Assert.Equal("level_too_low", rig.Result.Executor!.Outcome);         // 끝내지는 않는다
        Assert.Empty(rig.Ops.Killed);
    }

    [Fact]
    public void Nothing_is_done_when_the_engine_gives_no_diagnosis()
    {
        var rig = Run(BareSnapshot, _ => null, Watched, level: 1);
        Assert.Equal("engine_failed", rig.Result.Outcome);
        Assert.Contains("종료 코드 3", rig.Result.Reason);
        Assert.Equal(0, rig.CollectorRuns);
        Assert.Null(rig.Result.Executor);
        Assert.Empty(rig.Ops.Killed);
        Assert.True(File.Exists(Path.Combine(_dir, "loop.json")));          // 하지 못한 것도 남긴다
    }

    [Fact]
    public void A_second_diagnosis_that_fails_stops_the_loop_before_any_action()
    {
        var rig = Run(BareSnapshot, snap => snap == "snapshot-observed.json" ? null : WeakFirst, Watched, level: 1);
        Assert.Equal("engine_failed", rig.Result.Outcome);
        Assert.StartsWith("관찰 뒤의 진단", rig.Result.Reason);
        Assert.Null(rig.Result.Executor);
        Assert.Empty(rig.Ops.Killed);
    }

    [Fact]
    public void A_diagnosis_without_an_action_is_a_guide()
    {
        var rig = Run(SnapshotWithChain, _ => """{"weak_evidence":false,"candidates":[{"label":"x","category":"thermal","probability":0.3}],"plan":{"steps":[{"check_id":"thermal_check"}]}}""", Watched, level: 2);
        Assert.Equal("done", rig.Result.Outcome);
        Assert.Equal("guide", rig.Result.Executor!.Outcome);
        Assert.Empty(rig.Ops.Killed);
    }
}
