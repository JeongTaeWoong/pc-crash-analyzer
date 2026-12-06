using System.Text.Json;
using CeExec;
using Xunit;

namespace CeExec.Tests;

/// <summary>
/// 실행기의 안전 규칙. PC 를 건드리지 않는다 — ISystemOps 를 가짜로 바꿔 끼워, 무엇을 끝내고 무엇을 다시 실행했는지만 센다.
/// </summary>
public class ExecutorTests
{
    internal sealed class FakeOps : ISystemOps
    {
        public readonly List<ProcInfo> Procs = new();
        public readonly List<int> Killed = new();
        public readonly List<(string Path, string? Args)> Started = new();
        /// <summary>끝낸 뒤 n번째 확인부터 창이 응답한다. null = 끝까지 응답 없음.</summary>
        public int? RecoverAfterPolls = 1;
        public bool VictimVanishes;
        /// <summary>조치 전에 창이 멈춰 있었는가. false = 지금은 응답한다.</summary>
        public bool HungBefore = true;
        public int VictimPid = 4242;
        private int _pollsAfterKill;
        private DateTimeOffset _now = new(2026, 12, 4, 3, 0, 0, TimeSpan.FromHours(9));

        public DateTimeOffset Now => _now;
        public int OwnPid => 999;
        public IReadOnlyList<ProcInfo> FindByName(string name) => Procs.Where(p => string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase)).ToList();
        public ProcInfo? Find(int pid) => Procs.FirstOrDefault(p => p.Pid == pid);
        public bool Kill(int pid, out string? error) { error = null; Killed.Add(pid); Remove(pid); return true; }
        // ---- 2026-12-06: 여러 프로세스로 도는 프로그램 · 제품 이름 · 부하 ----
        public IReadOnlyList<ProcInfo> FindByProduct(string product) => Procs.Where(p => string.Equals(p.Product, product, StringComparison.OrdinalIgnoreCase)).ToList();
        /// <summary>뿌리가 끝나면 딸린 프로세스도 스스로 끝나는가(브라우저는 그렇다). false = 남는다.</summary>
        public bool ChildrenFollow = true;
        private void Remove(int pid)
        {
            Procs.RemoveAll(p => p.Pid == pid);
            if (!ChildrenFollow) return;
            foreach (var child in Procs.Where(p => p.ParentPid == pid).Select(p => p.Pid).ToList()) Remove(child);
        }
        /// <summary>끝내기 전 · 끝낸 뒤의 PC 부하. null 이면 잴 수 없는 PC.</summary>
        public LoadSample? LoadBefore, LoadAfter;
        public int LoadMeasured;
        public LoadSample? MeasureLoad(IReadOnlyCollection<int> pids, int ms) { LoadMeasured++; Sleep(ms); return Killed.Count == 0 ? LoadBefore : LoadAfter; }
        /// <summary>정상 종료 요청에 대상이 어떻게 하나 (pid 별, 없으면 NoWindow — 보이는 창 없음: 예전 시험은 그대로 강제 종료로 간다).</summary>
        public readonly Dictionary<int, CloseResult> CloseAs = new();
        public readonly List<int> CloseRequested = new();
        public CloseResult RequestClose(int pid, int waitMs)
        {
            CloseRequested.Add(pid);
            var cr = CloseAs.TryGetValue(pid, out var v) ? v : CloseResult.NoWindow;
            if (cr == CloseResult.Closed) { Killed.Add(pid); Remove(pid); }   // 끝났다(확인 시뮬레이션은 Killed 를 본다)
            return cr;
        }
        public int? Start(string path, string? arguments, out string? error) { error = null; Started.Add((path, arguments)); return 7000 + Started.Count; }
        public void Sleep(int ms) => _now = _now.AddMilliseconds(ms);
        public bool? WindowHung(int pid)
        {
            if (pid != VictimPid) return null;
            if (Killed.Count == 0) return HungBefore;
            _pollsAfterKill++;
            if (VictimVanishes) return null;
            return RecoverAfterPolls is { } n ? _pollsAfterKill < n : true;
        }
    }

    private static readonly ActionRequest EndPartner = new("a_wait_partner_end", "stop_process:PrintQueueHelper", "auto", "멈춘 프로그램이 기다리던 상대 프로그램 끝내기", "wait_partner_release@wait_other:printqueuehelper");
    private static readonly ExecContext Ctx = new("ThumbCacheBuilder.exe", 4242, "ThumbCacheBuilder", 5151);

    internal static FakeOps Pc()
    {
        var ops = new FakeOps();
        ops.Procs.Add(new ProcInfo(5151, "PrintQueueHelper", @"C:\Program Files\Seorin Systems\PrintTools\PrintQueueHelper.exe", "\"C:\\Program Files\\Seorin Systems\\PrintTools\\PrintQueueHelper.exe\" /tray", null));
        ops.Procs.Add(new ProcInfo(4242, "ThumbCacheBuilder", @"C:\Program Files\Narae Works\Viewer\ThumbCacheBuilder.exe", null, null));
        return ops;
    }

    private static (ExecResult R, List<string> Log, List<RestoreEntry>? Saved) Run(FakeOps ops, ActionRequest a, ExecContext ctx, int level, bool yes = false, bool restoreWritable = true, bool weak = false, ExecOptions? options = null)
    {
        var log = new List<string>();
        List<RestoreEntry>? saved = null;
        var exec = new Executor(ops, (what, _) => log.Add(what), p => { if (restoreWritable) saved = p.ToList(); return restoreWritable; }) { VerifySeconds = 10 };
        return (exec.Run(a, ctx, level, yes, weak, options), log, saved);
    }

    // ---- 2026-12-06: 프로그램 끝내기는 정상 종료 먼저 (정태웅: "경고 넣고, 정상종료 시도 동의") ----

    [Fact]
    public void A_target_with_a_window_is_asked_to_close_first_and_is_not_killed_when_it_closes()
    {
        var ops = Pc();
        ops.CloseAs[5151] = CloseResult.Closed;
        var (r, log, saved) = Run(ops, EndPartner, Ctx, level: 1);
        Assert.Equal("executed", r.Outcome);
        Assert.Equal(new[] { 5151 }, ops.CloseRequested);
        Assert.Contains("close_requested", log);
        Assert.DoesNotContain("stopped", log);                   // 강제 종료(Kill)는 부르지 않았다
        Assert.Contains(r.Stopped, s => s.Contains("정상 종료"));
        Assert.NotNull(saved);                                   // 원복 지점은 요청 전에 적는다
        Assert.Equal("recovered", r.Verification);
    }

    [Fact]
    public void A_target_that_does_not_close_is_not_forced_and_the_user_is_asked_again()
    {
        var ops = Pc();
        ops.CloseAs[5151] = CloseResult.NotClosed;               // 저장 확인 창이 떠 있다
        var (r, log, saved) = Run(ops, EndPartner, Ctx, level: 1);
        Assert.Equal("needs_force", r.Outcome);
        Assert.Empty(ops.Killed);
        Assert.Contains("저장하지 않은 작업은 사라집니다", r.Reason);
        Assert.Empty(ops.Started);                               // 끝낸 것이 없으니 되살릴 것도 없다
        Assert.Equal("skipped", r.EngineResult);
        Assert.NotNull(saved);
    }

    [Fact]
    public void Force_kill_is_used_only_when_the_user_chose_it()
    {
        var ops = Pc();
        ops.CloseAs[5151] = CloseResult.NotClosed;
        var (r, log, _) = Run(ops, EndPartner, Ctx, level: 1, options: new ExecOptions { ForceKill = true });
        Assert.Equal("executed", r.Outcome);
        Assert.Empty(ops.CloseRequested);                        // 다시 묻지 않고 바로
        Assert.Equal(new[] { 5151 }, ops.Killed);
        Assert.Contains("force_kill_chosen_by_user", log);
        Assert.Contains(r.Stopped, s => s.Contains("강제 종료"));
    }

    [Fact]
    public void A_target_without_a_visible_window_is_ended_as_before()
    {
        var ops = Pc();                                          // CloseAs 비어 있음 = 보이는 창 없음(시연 사건 6 의 상대 FaultLab hold 와 같은 모양)
        var (r, log, _) = Run(ops, EndPartner, Ctx, level: 1);
        Assert.Equal("executed", r.Outcome);
        Assert.Equal(new[] { 5151 }, ops.CloseRequested);
        Assert.Equal(new[] { 5151 }, ops.Killed);
        Assert.Contains("stopped", log);
    }

    [Fact]
    public void The_plan_says_that_the_program_is_asked_to_close_first()
    {
        var ops = Pc();
        var (r, _, _) = Run(ops, EndPartner, Ctx, level: 1, options: new ExecOptions { PlanOnly = true });
        Assert.Contains(r.Changes, c => c.Contains("정상 종료") && c.Contains("강제로 끝낼지 다시 묻습니다"));
    }

    [Fact]
    public void A_weak_diagnosis_is_not_executed_even_inside_the_chosen_level()
    {
        // 엔진이 "근거가 약하다"고 한 진단의 첫 단계(예: 의심 프로그램 끝내기)는 수준 1 을 골랐어도 스스로 실행하지 않는다
        var ops = Pc();
        var (r, log, saved) = Run(ops, EndPartner, Ctx, level: 1, weak: true);
        Assert.Equal("weak_evidence", r.Outcome);
        Assert.Empty(ops.Killed);
        Assert.Null(saved);                       // 원복 지점도 만들지 않는다 — 아무것도 하지 않았다
        Assert.Equal("skipped", r.EngineResult);
        Assert.Contains("weak_evidence", log);
    }

    [Fact]
    public void A_weak_diagnosis_runs_only_when_the_user_confirms_it()
    {
        var ops = Pc();
        var (r, _, saved) = Run(ops, EndPartner, Ctx, level: 1, yes: true, weak: true);
        Assert.Equal("executed", r.Outcome);
        Assert.Equal(new[] { 5151 }, ops.Killed);
        Assert.NotNull(saved);
    }

    [Fact]
    public void A_weak_diagnosis_still_reports_the_level_first()
    {
        // 수준이 모자라면 그 사실을 먼저 말한다(약한 진단이라는 말보다 앞)
        var ops = Pc();
        var (r, _, _) = Run(ops, EndPartner, Ctx, level: 0, weak: true);
        Assert.Equal("level_too_low", r.Outcome);
        Assert.Empty(ops.Killed);
    }

    [Fact]
    public void Nothing_runs_at_level_0()
    {
        var ops = Pc();
        var (r, log, saved) = Run(ops, EndPartner, Ctx, level: 0);
        Assert.Equal("level_too_low", r.Outcome);
        Assert.Equal(1, r.RequiredLevel);
        Assert.Empty(ops.Killed);
        Assert.Null(saved);
        Assert.Contains("level_too_low", log);   // 하지 않은 일도 로그에 남는다
    }

    [Fact]
    public void Ending_the_partner_at_level_1_records_a_restore_point_first_and_verifies_the_window()
    {
        var ops = Pc();
        var (r, log, saved) = Run(ops, EndPartner, Ctx, level: 1);
        Assert.Equal("executed", r.Outcome);
        Assert.Equal(new[] { 5151 }, ops.Killed);
        Assert.NotNull(saved);
        Assert.Equal(@"C:\Program Files\Seorin Systems\PrintTools\PrintQueueHelper.exe", saved![0].Path);
        Assert.Equal("/tray", saved[0].Arguments);
        Assert.True(log.IndexOf("restore_point") < log.IndexOf("stopped"), "원복 지점이 종료보다 먼저 기록돼야 한다");
        Assert.Equal("recovered", r.Verification);
        Assert.Equal("solved", r.EngineResult);
        Assert.False(r.Restored);
        Assert.Empty(ops.Started);   // 풀렸으면 끝낸 프로그램을 다시 켜지 않는다(사용자가 원하면 restore)
    }

    [Fact]
    public void No_effect_means_the_partner_is_started_again()
    {
        var ops = Pc();
        ops.RecoverAfterPolls = null;
        var (r, _, _) = Run(ops, EndPartner, Ctx, level: 1);
        Assert.Equal("executed", r.Outcome);
        Assert.Equal("still_hung", r.Verification);
        Assert.Equal("not_solved", r.EngineResult);
        Assert.True(r.Restored);
        Assert.Single(ops.Started);
        Assert.Equal(@"C:\Program Files\Seorin Systems\PrintTools\PrintQueueHelper.exe", ops.Started[0].Path);
        Assert.Equal("/tray", ops.Started[0].Args);
    }

    [Fact]
    public void A_window_that_answers_again_means_the_partner_is_left_alone()
    {
        // 진단과 실행 사이에 창이 풀렸다: 끝낼 이유가 없다 — 원복 지점도 만들지 않는다
        var ops = Pc();
        ops.HungBefore = false;
        var (r, log, saved) = Run(ops, EndPartner, Ctx, level: 1);
        Assert.Equal("nothing_to_fix", r.Outcome);
        Assert.Empty(ops.Killed);
        Assert.Null(saved);
        Assert.DoesNotContain("stopped", log);
    }

    [Fact]
    public void Without_a_hung_window_to_watch_the_partner_is_not_ended()
    {
        // 응답 없음 보고서만으로 내린 진단: 멈췄던 창은 이미 닫혔다(스냅샷에 그 창의 PID 가 없다) — 효과를 확인할 수 없으면 실행하지 않는다
        var ops = Pc();
        var (r, _, saved) = Run(ops, EndPartner, Ctx with { VictimPid = null }, level: 1);
        Assert.Equal("nothing_to_fix", r.Outcome);
        Assert.Empty(ops.Killed);
        Assert.Null(saved);

        // 창이 사라진 경우(PID 는 알지만 창이 없다)도 같다
        var ops2 = Pc();
        ops2.VictimPid = 1;   // 4242 에는 창이 없다
        var (r2, _, _) = Run(ops2, EndPartner, Ctx, level: 1);
        Assert.Equal("nothing_to_fix", r2.Outcome);
        Assert.Empty(ops2.Killed);
    }

    [Fact]
    public void A_victim_that_disappears_is_not_counted_as_solved()
    {
        var ops = Pc();
        ops.VictimVanishes = true;
        var (r, _, _) = Run(ops, EndPartner, Ctx, level: 1);
        Assert.Equal("victim_gone", r.Verification);
        Assert.Equal("skipped", r.EngineResult);
        Assert.True(r.Restored);
    }

    [Theory]
    [InlineData("csrss")]
    [InlineData("svchost.exe")]
    [InlineData("explorer")]
    [InlineData("BlackBox")]
    public void Protected_processes_are_never_ended(string name)
    {
        var ops = Pc();
        ops.Procs.Add(new ProcInfo(700, FakeName(name), @"C:\Windows\System32\x.exe", null, null));
        var (r, _, saved) = Run(ops, EndPartner with { Automation = "stop_process:" + name }, Ctx with { PartnerPid = 700 }, level: 2, yes: true);
        Assert.Equal("refused", r.Outcome);
        Assert.Empty(ops.Killed);
        Assert.Null(saved);
    }

    private static string FakeName(string n) => n.EndsWith(".exe") ? n[..^4] : n;

    [Fact]
    public void The_hung_program_itself_is_not_a_target_of_this_action()
    {
        var ops = Pc();
        var (r, _, _) = Run(ops, EndPartner with { Automation = "stop_process:ThumbCacheBuilder.exe" }, Ctx with { PartnerPid = null }, level: 1);
        Assert.Equal("refused", r.Outcome);
        Assert.Empty(ops.Killed);
    }

    [Fact]
    public void Without_a_path_there_is_no_restore_point_and_nothing_runs()
    {
        var ops = Pc();
        ops.Procs[0] = ops.Procs[0] with { Path = null };
        var (r, _, _) = Run(ops, EndPartner, Ctx, level: 1);
        Assert.Equal("refused", r.Outcome);
        Assert.Empty(ops.Killed);
    }

    [Fact]
    public void If_the_restore_point_cannot_be_written_nothing_runs()
    {
        var ops = Pc();
        var (r, _, _) = Run(ops, EndPartner, Ctx, level: 1, restoreWritable: false);
        Assert.Equal("refused", r.Outcome);
        Assert.Empty(ops.Killed);
    }

    [Fact]
    public void A_reused_pid_with_another_name_is_not_ended()
    {
        var ops = Pc();
        ops.Procs[0] = ops.Procs[0] with { Name = "notepad" };   // 그 PID 를 다른 프로그램이 쓰고 있다
        var (r, _, _) = Run(ops, EndPartner, Ctx, level: 1);
        Assert.Equal("target_not_found", r.Outcome);
        Assert.Empty(ops.Killed);
    }

    [Theory]
    [InlineData("guide", "stop_process:PrintQueueHelper", 2, false, "guide")]
    [InlineData("manual", "", 2, false, "guide")]
    [InlineData("confirm", "stop_process:PrintQueueHelper", 1, false, "needs_confirmation")]
    [InlineData("auto", "av_realtime:Microsoft Defender:pause:600", 1, false, "level_too_low")]
    [InlineData("confirm", "av_realtime:Microsoft Defender:pause:600", 2, true, "refused")]          // 보안 끄기는 하지 않는다(12/5)
    [InlineData("auto", "clean_boot:on", 2, true, "level_too_low")]
    [InlineData("auto", "clean_boot:on", 3, true, "needs_approval")]                               // 수준 3 은 건마다 승인(12/5)
    [InlineData("auto", "format_disk:C", 3, true, "refused")]
    [InlineData("auto", "stop_process:", 1, true, "refused")]
    public void The_contract_decides_before_anything_runs(string execution, string automation, int level, bool yes, string expected)
    {
        var ops = Pc();
        var (r, _, _) = Run(ops, EndPartner with { Execution = execution, Automation = automation }, Ctx, level, yes);
        Assert.Equal(expected, r.Outcome);
        Assert.Empty(ops.Killed);
    }

    [Fact]
    public void Too_many_processes_of_one_name_is_not_a_targeted_action()
    {
        var ops = Pc();
        for (int i = 0; i < 12; i++) ops.Procs.Add(new ProcInfo(8000 + i, "chrome", @"C:\Program Files\Google\Chrome\Application\chrome.exe", null, null));
        var (r, _, _) = Run(ops, EndPartner with { Automation = "stop_process:chrome" }, Ctx with { PartnerPid = null }, level: 1);
        Assert.Equal("refused", r.Outcome);
        Assert.Empty(ops.Killed);
    }

    [Theory]
    [InlineData("\"C:\\Program Files\\A B\\app.exe\" --tray -x 1", @"C:\Program Files\A B\app.exe", "--tray -x 1")]
    [InlineData("C:\\Tools\\app.exe --tray", @"C:\Tools\app.exe", "--tray")]
    [InlineData("\"C:\\Tools\\app.exe\"", @"C:\Tools\app.exe", null)]
    [InlineData(null, @"C:\Tools\app.exe", null)]
    public void Arguments_are_taken_from_the_command_line(string? cmd, string path, string? expected)
    {
        Assert.Equal(expected, Executor.ArgumentsOf(new ProcInfo(1, "app", path, cmd, null)));
    }

    [Fact]
    public void The_request_and_context_are_read_from_the_engine_output_and_the_snapshot()
    {
        const string diagnosis = """
        {"plan":{"steps":[{"check_id":"wait_partner_release@wait_other:printqueuehelper",
          "action":{"action_id":"a_wait_partner_end","automation":"stop_process:PrintQueueHelper","execution":"auto","label":"상대 끝내기"}}]}}
        """;
        const string snapshot = """
        {"symptom":{"type":"freeze","target_process":"ThumbCacheBuilder.exe"},
         "hang_waits":{"windows":[{"process":"ThumbCacheBuilder","pid":4242,"chain":[
           {"kind":"thread","status":"blocked","pid":4242,"process":"ThumbCacheBuilder"},{"kind":"send-message","status":"owned"},
           {"kind":"thread","status":"blocked","pid":5151,"process":"PrintQueueHelper"}]}]}}
        """;
        using var d = JsonDocument.Parse(diagnosis);
        using var s = JsonDocument.Parse(snapshot);
        Assert.True(Requests.TryRead(d.RootElement, 0, out var req, out _));
        Assert.Equal("stop_process:PrintQueueHelper", req!.Automation);
        Assert.Equal("auto", req.Execution);
        var ctx = Requests.ContextFor(s.RootElement, req);
        Assert.Equal(4242, ctx.VictimPid);
        Assert.Equal(5151, ctx.PartnerPid);
        Assert.Equal("ThumbCacheBuilder.exe", ctx.TargetProcess);
        Assert.False(Requests.TryRead(d.RootElement, 3, out _, out _));
    }

    // ---- 추가 관찰 (follow_up.observe) ----------------------------------------------------------------------------------

    private const string WeakDiagnosis = """
        {"weak_evidence":true,"follow_up":{"checked":[],"observe":[{"id":"hung_window_waits","automation":"observe:hung_windows","level":0,"label":"읽기","why":""}]}}
        """;
    private const string BareSnapshot = """
        {"marked_at":"2026-12-04T03:00:49.5463671+09:00","symptom":{"type":"freeze","target_process":"ThumbCacheBuilder.exe"}}
        """;
    private const string Watched = """
        {"observed_at":"2026-12-04T03:01:40+09:00","seconds":13,"source":{"status":"ok"},"hang_waits":{"windows":[
          {"process":"ThumbCacheBuilder","pid":4242,"tid":77,"first_seen_sec_before_mark":-38,"last_seen_sec_before_mark":-50,"hung_sec":12,"observations":2,"state":"hung",
           "chain":[{"kind":"thread","status":"blocked","pid":4242,"process":"ThumbCacheBuilder","tid":77},{"kind":"send-message","status":"owned"},
                    {"kind":"thread","status":"blocked","pid":5151,"process":"PrintQueueHelper","tid":9}],"cycle":false}]}}
        """;

    private static (ObserveResult R, string? Merged, List<string> Args, List<string> Log) Observe(string diagnosis, string snapshot, string stdout, string? error = null)
    {
        var args = new List<string>(); var log = new List<string>();
        var o = new Observer((a, _) => { args.Add(a); return (0, stdout, error); }, (what, _) => log.Add(what));
        using var d = JsonDocument.Parse(diagnosis);
        var r = o.Run(d.RootElement, snapshot, out var merged);
        return (r, merged, args, log);
    }

    [Fact]
    public void A_requested_observation_is_read_by_the_collector_and_added_to_a_copy_of_the_snapshot()
    {
        var (r, merged, args, log) = Observe(WeakDiagnosis, BareSnapshot, "some line\n" + Watched.Replace("\n", " ").Replace("\r", " ") + "\n");
        Assert.Equal("observed", r.Outcome);
        Assert.Equal(1, r.Observations[0].Rows);
        Assert.Single(args);
        Assert.StartsWith("--watch-hung-windows 13 --json --mark-time 2026-12-04T03:00:49", args[0]);   // 인자는 실행기가 정한 것뿐
        Assert.Contains("observe_started", log);
        using var m = JsonDocument.Parse(merged!);
        var row = m.RootElement.GetProperty("hang_waits").GetProperty("windows")[0];
        Assert.Equal(4242, row.GetProperty("pid").GetInt32());
        Assert.Equal(13, m.RootElement.GetProperty("hang_waits").GetProperty("observed_after_mark").GetProperty("seconds").GetInt32());
        // 관찰은 표시 37.5초 뒤에 시작했고 그 창을 38초 뒤에 처음 봤다: 시작할 때 이미 멈춰 있던 창이다(hung_sec 12 는 관찰한 동안만 센 값)
        Assert.True(row.GetProperty("hung_when_observation_began").GetBoolean());
        // 더한 스냅샷에서 실행기의 맥락(멈춘 쪽·상대)이 읽힌다
        var ctx = Requests.ContextFor(m.RootElement, new ActionRequest("a_wait_partner_end", "stop_process:PrintQueueHelper", "auto", "", null));
        Assert.Equal(4242, ctx.VictimPid);
        Assert.Equal(5151, ctx.PartnerPid);
    }

    [Fact]
    public void A_window_that_stopped_answering_during_the_observation_is_marked_as_such()
    {
        // 같은 관찰인데 그 창을 표시 46초 뒤(관찰 시작 8.5초 뒤)에 처음 봤다: 관찰하는 동안 멈춘 창이다
        var (_, merged, _, _) = Observe(WeakDiagnosis, BareSnapshot, Watched.Replace("\"first_seen_sec_before_mark\":-38", "\"first_seen_sec_before_mark\":-46").Replace("\n", " ").Replace("\r", " "));
        using var m = JsonDocument.Parse(merged!);
        Assert.False(m.RootElement.GetProperty("hang_waits").GetProperty("windows")[0].GetProperty("hung_when_observation_began").GetBoolean());
    }

    [Fact]
    public void Nothing_is_run_when_the_diagnosis_asks_for_nothing()
    {
        var (r, merged, args, _) = Observe("""{"weak_evidence":false}""", BareSnapshot, Watched);
        Assert.Equal("nothing_to_observe", r.Outcome);
        Assert.Null(merged);
        Assert.Empty(args);
    }

    [Theory]
    [InlineData("stop_process:PrintQueueHelper", 0, "refused")]     // 관찰이 아닌 것은 이 길로 실행되지 않는다
    [InlineData("observe:hung_windows", 1, "refused")]              // 수준 0 이 아닌 '관찰'도 받지 않는다
    [InlineData("observe:thread_stacks", 0, "not_implemented")]
    public void Only_known_read_only_observations_run(string automation, int level, string expected)
    {
        string diagnosis = "{\"follow_up\":{\"observe\":[{\"id\":\"x\",\"automation\":\"" + automation + "\",\"level\":" + level + "}]}}";
        var (r, merged, args, _) = Observe(diagnosis, BareSnapshot, Watched);
        Assert.Equal(expected, r.Observations[0].Outcome);
        Assert.Equal("failed", r.Outcome);
        Assert.Null(merged);
        Assert.Empty(args);
    }

    // ---- 브라우저 확장 목록: 허락을 받고 읽는다 (2026-12-04, docs/handoff.md 7절 13번) ----

    private const string ExtensionDiagnosis = """
        {"weak_evidence":false,"follow_up":{"checked":[],"observe":[{"id":"observe_browser_extensions","automation":"observe:browser_extensions:edge","level":0,"needs_permission":true,"label":"확장 목록","why":""}]}}
        """;
    private const string SlowSnapshot = """
        {"marked_at":"2026-12-04T06:40:59+09:00","symptom":{"type":"slow","target_process":""}}
        """;
    private const string ExtensionList = """
        {"observed_at":"2026-12-04T06:42:00+09:00","browser_extensions":{"browsers":[{"browser":"edge","profiles":[{"profile":"Default","extensions":[
          {"id":"abc","name":"CPU Hog Lab","version":"0.1","enabled":true,"location":"command_line","installed_at":"2026-12-04T06:39:00+09:00","days_before_mark":0.0},
          {"id":"def","name":"Dark Mode","version":"5","enabled":true,"location":"store","installed_at":"2026-10-01T09:00:00+09:00","days_before_mark":64.0}],"skipped_builtin":3}],"status":"ok","reason":""}]}}
        """;

    private static (ObserveResult R, string? Merged, List<string> Args, List<string> Log) ObserveWith(IReadOnlySet<string> allowed, string diagnosis, string stdout)
    {
        var args = new List<string>(); var log = new List<string>();
        var o = new Observer((a, _) => { args.Add(a); return (0, stdout, null); }, (what, _) => log.Add(what)) { Allowed = allowed };
        using var d = JsonDocument.Parse(diagnosis);
        var r = o.Run(d.RootElement, SlowSnapshot, out var merged);
        return (r, merged, args, log);
    }

    [Fact]
    public void The_extension_list_is_not_read_without_the_users_permission()
    {
        var (r, merged, args, log) = ObserveWith(new HashSet<string>(), ExtensionDiagnosis, ExtensionList.Replace("\n", " ").Replace("\r", " "));
        Assert.Equal("not_allowed", r.Observations[0].Outcome);
        Assert.Equal(Observer.NotAllowedReason, r.Observations[0].Reason);
        Assert.Equal("not_allowed", r.Outcome);
        Assert.Empty(args);                 // 수집기를 부르지 않았다 — 읽는 일 자체가 없다
        Assert.Null(merged);
        Assert.Contains("not_allowed", log);
    }

    [Fact]
    public void The_permission_is_needed_even_when_the_diagnosis_does_not_say_so()
    {
        // 엔진이 needs_permission 을 빠뜨려도 실행기의 목록이 막는다
        var (r, _, args, _) = ObserveWith(new HashSet<string>(), ExtensionDiagnosis.Replace("\"needs_permission\":true,", ""), ExtensionList);
        Assert.Equal("not_allowed", r.Observations[0].Outcome);
        Assert.Empty(args);
        // 허락한 것이 다른 관찰이면 여전히 막힌다
        var (r2, _, args2, _) = ObserveWith(new HashSet<string> { "hung_windows" }, ExtensionDiagnosis, ExtensionList);
        Assert.Equal("not_allowed", r2.Observations[0].Outcome);
        Assert.Empty(args2);
    }

    [Fact]
    public void With_permission_the_list_is_read_and_added_to_a_copy_of_the_snapshot()
    {
        var (r, merged, args, log) = ObserveWith(new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "browser_extensions" }, ExtensionDiagnosis,
            "note\n" + ExtensionList.Replace("\n", " ").Replace("\r", " ") + "\n");
        Assert.Equal("observed", r.Outcome);
        Assert.Equal(2, r.Observations[0].Rows);
        var a = Assert.Single(args);
        Assert.Equal("--list-browser-extensions edge --json --mark-time 2026-12-04T06:40:59+09:00", a);   // 인자는 실행기가 정한 것뿐
        using var m = JsonDocument.Parse(merged!);
        var be = m.RootElement.GetProperty("browser_extensions");
        Assert.Equal("CPU Hog Lab", be.GetProperty("browsers")[0].GetProperty("profiles")[0].GetProperty("extensions")[0].GetProperty("name").GetString());
        var after = be.GetProperty("observed_after_mark");
        Assert.Equal("edge", after.GetProperty("browser").GetString());
        Assert.True(after.GetProperty("allowed_by_user").GetBoolean());
        Assert.Equal("slow", m.RootElement.GetProperty("symptom").GetProperty("type").GetString());       // 원래 내용은 그대로
        Assert.Contains("observed", log);
    }

    [Theory]
    [InlineData("observe:browser_extensions")]               // 브라우저가 없다
    [InlineData("observe:browser_extensions:netscape")]      // 정해진 다섯이 아니다
    [InlineData("observe:browser_extensions:edge --x")]      // 인자를 끼워 넣으려는 것
    public void The_browser_must_be_one_of_the_known_names(string automation)
    {
        string diagnosis = ExtensionDiagnosis.Replace("observe:browser_extensions:edge", automation);
        var (r, merged, args, _) = ObserveWith(new HashSet<string> { "browser_extensions" }, diagnosis, ExtensionList);
        Assert.Equal("refused", r.Observations[0].Outcome);
        Assert.Empty(args);
        Assert.Null(merged);
    }

    [Fact]
    public void A_browser_that_is_not_on_this_pc_adds_nothing()
    {
        const string none = """{"observed_at":"2026-12-04T06:42:00+09:00","browser_extensions":{"browsers":[{"browser":"edge","profiles":[],"status":"unavailable","reason":"이 PC 에 이 브라우저의 사용자 데이터 폴더가 없습니다."}]}}""";
        var (r, merged, _, _) = ObserveWith(new HashSet<string> { "browser_extensions" }, ExtensionDiagnosis, none);
        Assert.Equal("nothing_seen", r.Outcome);
        Assert.Contains("사용자 데이터 폴더가 없습니다", r.Observations[0].Reason);
        Assert.Null(merged);
    }

    [Fact]
    public void A_window_that_already_answers_adds_nothing()
    {
        var (r, merged, _, _) = Observe(WeakDiagnosis, BareSnapshot, """{"observed_at":"2026-12-04T03:01:40+09:00","seconds":13,"hang_waits":null}""");
        Assert.Equal("nothing_seen", r.Outcome);
        Assert.Null(merged);
    }

    [Fact]
    public void A_collector_that_fails_is_reported_not_thrown()
    {
        var (r, merged, _, log) = Observe(WeakDiagnosis, BareSnapshot, "", error: "실행하지 못했습니다");
        Assert.Equal("failed", r.Outcome);
        Assert.Equal("failed", r.Observations[0].Outcome);
        Assert.Null(merged);
        Assert.Contains("observe_failed", log);
    }

    [Fact]
    public void Rows_read_now_come_first_and_replace_the_same_window_in_the_record()
    {
        var snapshot = System.Text.Json.Nodes.JsonNode.Parse("""
            {"hang_waits":{"windows":[{"process":"ThumbCacheBuilder","pid":4242,"tid":77,"hung_sec":20,"chain":[{"kind":"thread","status":"blocked","pid":4242,"process":"ThumbCacheBuilder"}]},
                                      {"process":"Other","pid":1,"tid":2,"hung_sec":8}]}}
            """)!.AsObject();
        var rows = System.Text.Json.Nodes.JsonNode.Parse(Watched)!["hang_waits"]!["windows"]!.AsArray();
        Observer.MergeHungWindows(snapshot, rows, "2026-12-04T03:01:40+09:00", 13);
        var all = snapshot["hang_waits"]!["windows"]!.AsArray();
        Assert.Equal(2, all.Count);
        Assert.Equal(12, (int)all[0]!["hung_sec"]!);        // 방금 읽은 것(사슬 3칸)이 앞
        Assert.Equal(3, all[0]!["chain"]!.AsArray().Count);
        Assert.Equal("Other", (string)all[1]!["process"]!);
    }
}
