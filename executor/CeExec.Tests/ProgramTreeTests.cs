using System.Text.Json;
using CeExec;
using Xunit;

namespace CeExec.Tests;

/// <summary>
/// 2026-12-06 (정태웅: "상용프로그램으로 가능해야함 · 크롬 및 기타 프로그램도 고려"): 브라우저처럼 한 프로그램이 여러 프로세스로 도는 것,
/// 엔진이 제품 이름으로 말한 대상, 그리고 느려짐에서 끝낸 뒤의 PC 부하 확인. PC 를 건드리지 않는다(가짜 ISystemOps).
/// </summary>
public class ProgramTreeTests
{
    private const string ChromeExe = @"C:\Program Files\Google\Chrome\Application\chrome.exe";
    private static readonly ActionRequest EndSuspect = new("a_stop_process", "stop_process:Google Chrome", "auto", "의심 프로그램 종료", "pause_other_sw@other_sw:google_chrome");
    private static readonly ExecContext Slow = new("", null, null, null) { SymptomType = "slow" };
    private static readonly DateTimeOffset T0 = new(2026, 12, 6, 19, 0, 0, TimeSpan.FromHours(9));

    /// <summary>브라우저 하나: 뿌리(창 있음)와 딸린 프로세스 n개. 뿌리의 부모는 탐색기(이름이 다르다).</summary>
    private static void AddBrowser(ExecutorTests.FakeOps ops, int rootPid, int children, string args = "--profile-directory=Default", string name = "chrome", string product = "Google Chrome", string exe = ChromeExe)
    {
        ops.Procs.Add(new ProcInfo(rootPid, name, exe, $"\"{exe}\" {args}", T0, ParentPid: 50, Product: product));
        for (int i = 1; i <= children; i++)
            ops.Procs.Add(new ProcInfo(rootPid + i, name, exe, $"\"{exe}\" --type=renderer --field-trial-handle={i}", T0.AddSeconds(i), ParentPid: rootPid, Product: product));
        ops.CloseAs[rootPid] = CloseResult.Closed;
    }

    private static (ExecResult R, List<string> Log, List<RestoreEntry>? Saved) Run(ExecutorTests.FakeOps ops, ActionRequest a, ExecContext ctx, int level = 1, ExecOptions? options = null)
    {
        var log = new List<string>();
        List<RestoreEntry>? saved = null;
        var exec = new Executor(ops, (what, _) => log.Add(what), p => { saved = p.ToList(); return true; }) { VerifySeconds = 10 };
        return (exec.Run(a, ctx, level, confirmed: false, weakEvidence: false, options), log, saved);
    }

    [Fact]
    public void A_product_name_from_the_engine_finds_the_program_and_only_its_root_is_closed_and_recorded()
    {
        var ops = ExecutorTests.Pc();
        AddBrowser(ops, 100, children: 31);                      // 이 PC 의 Chrome 이 그랬다: 프로세스 32개, 뿌리 1개
        var (r, log, saved) = Run(ops, EndSuspect, Slow);
        Assert.Equal("executed", r.Outcome);
        Assert.Equal(new[] { 100 }, ops.CloseRequested);          // 닫기를 요청한 것은 뿌리 하나
        Assert.Equal(new[] { 100 }, ops.Killed);                  // 딸린 프로세스는 스스로 끝났다 — 따로 끝내지 않는다
        Assert.Single(saved!);                                    // 원복 지점도 뿌리 하나: 딸린 프로세스를 다시 켜면 깨진 프로세스만 생긴다
        Assert.Equal(ChromeExe, saved![0].Path);
        Assert.Equal("--profile-directory=Default", saved[0].Arguments);
        Assert.Contains("target_resolved_by_product", log);
        Assert.True(log.IndexOf("restore_point") < log.IndexOf("close_requested"));
        Assert.DoesNotContain(ops.Procs, p => p.Name == "chrome");
    }

    [Fact]
    public void Many_processes_of_one_program_are_one_target_but_many_programs_are_not()
    {
        var one = ExecutorTests.Pc();
        AddBrowser(one, 100, children: 40);
        Assert.Equal("executed", Run(one, EndSuspect with { Automation = "stop_process:chrome" }, Slow).R.Outcome);

        var many = ExecutorTests.Pc();
        for (int i = 0; i < 9; i++) AddBrowser(many, 1000 + i * 100, children: 2);     // 뿌리가 9개 — 한 프로그램을 겨눈 조치가 아니다
        var (r, _, saved) = Run(many, EndSuspect, Slow);
        Assert.Equal("refused", r.Outcome);
        Assert.Empty(many.Killed);
        Assert.Null(saved);
    }

    [Fact]
    public void With_two_copies_running_only_the_one_the_snapshot_pointed_at_is_closed()
    {
        var ops = ExecutorTests.Pc();
        AddBrowser(ops, 100, children: 5, args: "--profile-directory=Default");           // 사용자가 쓰던 브라우저
        AddBrowser(ops, 300, children: 5, args: "--user-data-dir=C:\\Work\\p2 C:\\Work\\web\\news.html");   // CPU 를 쓰는 탭이 든 쪽
        var ctx = Slow with { Heavy = new[] { new HeavyProc(303, "chrome"), new HeavyProc(4, "system") } };
        var (r, log, saved) = Run(ops, EndSuspect, ctx);
        Assert.Equal("executed", r.Outcome);
        Assert.Equal(new[] { 300 }, ops.CloseRequested);
        Assert.Single(saved!);
        Assert.Contains("--user-data-dir", saved![0].Arguments);
        Assert.Contains("narrowed_by_snapshot", log);
        Assert.Equal(6, ops.Procs.Count(p => p.Name == "chrome"));      // 다른 쪽은 그대로
    }

    [Fact]
    public void When_the_pc_was_busy_with_cpu_the_copy_that_only_sits_in_the_memory_list_is_left_alone()
    {
        // 발표 PC: 발표자가 쓰던 Chrome(메모리 목록에 든다 · CPU 는 조금) + 시연이 켠 Chrome(탭이 CPU 를 쓴다)
        var ops = ExecutorTests.Pc();
        AddBrowser(ops, 100, children: 5, args: "--profile-directory=Default");
        AddBrowser(ops, 300, children: 5, args: "--user-data-dir=C:\\Demo\\p C:\\Demo\\news.html");
        var heavy = new[] { new HeavyProc(303, "chrome", CpuAvg: 71.5), new HeavyProc(102, "chrome", CpuAvg: 2.1), new HeavyProc(104, "chrome") /* 메모리 목록 */ };
        var busy = Slow with { Heavy = heavy, CpuAvgPct = 82 };
        var (r, log, saved) = Run(ops, EndSuspect, busy);
        Assert.Equal("executed", r.Outcome);
        Assert.Equal(new[] { 300 }, ops.CloseRequested);
        Assert.Single(saved!);
        Assert.Contains("narrowed_by_snapshot", log);
        Assert.Equal(6, ops.Procs.Count(p => p.Name == "chrome"));      // 쓰던 쪽은 그대로

        // PC 가 CPU 로 바쁘지 않았던 기록이면 CPU 목록만으로 가르지 않는다 — 어느 목록이든 든 쪽이 모두 대상이다
        var ops2 = ExecutorTests.Pc();
        AddBrowser(ops2, 100, children: 5);
        AddBrowser(ops2, 300, children: 5);
        var (r2, _, saved2) = Run(ops2, EndSuspect, Slow with { Heavy = heavy, CpuAvgPct = 21 });
        Assert.Equal("executed", r2.Outcome);
        Assert.Equal(2, saved2!.Count);

        // 수집기를 오래 켜 둔 PC: 구간 평균은 묽지만(25%) 마지막 측정에서는 바빴다 — 마지막 측정으로 가린다
        var ops4 = ExecutorTests.Pc();
        AddBrowser(ops4, 100, children: 5);
        AddBrowser(ops4, 300, children: 5);
        var late = new[] { new HeavyProc(303, "chrome", CpuAvg: 21, CpuLast: 86.7), new HeavyProc(102, "chrome", CpuAvg: 6, CpuLast: 1.2), new HeavyProc(104, "chrome") };
        var (r4, log4, saved4) = Run(ops4, EndSuspect, Slow with { Heavy = late, CpuAvgPct = 25 });
        Assert.Equal("executed", r4.Outcome);
        Assert.Equal(new[] { 300 }, ops4.CloseRequested);
        Assert.Single(saved4!);
        Assert.Contains("narrowed_by_snapshot", log4);

        // 두 쪽이 비슷하게 CPU 를 썼으면 둘 다 대상이다
        var ops3 = ExecutorTests.Pc();
        AddBrowser(ops3, 100, children: 5);
        AddBrowser(ops3, 300, children: 5);
        var both = new[] { new HeavyProc(303, "chrome", CpuAvg: 40), new HeavyProc(102, "chrome", CpuAvg: 30) };
        Assert.Equal(2, Run(ops3, EndSuspect, Slow with { Heavy = both, CpuAvgPct = 82 }).Saved!.Count);
    }

    [Fact]
    public void A_caller_can_limit_the_targets_and_anything_outside_the_limit_stops_everything()
    {
        // 반복 시연: "시연이 켠 창(뿌리 300)만". 기록이 그 창만 짚으면 그대로 실행한다
        var heavy = new[] { new HeavyProc(303, "chrome", CpuAvg: 71.5, CpuLast: 80), new HeavyProc(102, "chrome", CpuAvg: 2.1, CpuLast: 1) };
        var ops = ExecutorTests.Pc();
        AddBrowser(ops, 100, children: 5);
        AddBrowser(ops, 300, children: 5);
        var (r, _, saved) = Run(ops, EndSuspect, Slow with { Heavy = heavy, CpuAvgPct = 82 }, options: new ExecOptions { OnlyRoots = new[] { 300 } });
        Assert.Equal("executed", r.Outcome);
        Assert.Equal(new[] { 300 }, ops.CloseRequested);
        Assert.Single(saved!);

        // 발표자의 창도 CPU 를 쓰고 있어 둘 다 대상이 되면 — 아무것도 끝내지 않는다(시연이 켠 쪽만 끝내지도 않는다)
        var ops2 = ExecutorTests.Pc();
        AddBrowser(ops2, 100, children: 5);
        AddBrowser(ops2, 300, children: 5);
        var both = new[] { new HeavyProc(303, "chrome", CpuAvg: 40, CpuLast: 45), new HeavyProc(102, "chrome", CpuAvg: 30, CpuLast: 35) };
        var (r2, log2, saved2) = Run(ops2, EndSuspect, Slow with { Heavy = both, CpuAvgPct = 82 }, options: new ExecOptions { OnlyRoots = new[] { 300 } });
        Assert.Equal("refused", r2.Outcome);
        Assert.Contains("100", r2.Reason);
        Assert.Empty(ops2.CloseRequested);
        Assert.Null(saved2);
        Assert.Contains("outside_only_roots", log2);
        Assert.Equal(12, ops2.Procs.Count(p => p.Name == "chrome"));

        // 계획만 받을 때도 같은 답이다 · 한계가 없으면 예전대로 둘 다 대상
        var (r3, _, _) = Run(ops2, EndSuspect, Slow with { Heavy = both, CpuAvgPct = 82 }, options: new ExecOptions { PlanOnly = true, OnlyRoots = new[] { 300 } });
        Assert.Equal("refused", r3.Outcome);
        Assert.Equal(2, Run(ops2, EndSuspect, Slow with { Heavy = both, CpuAvgPct = 82 }, options: new ExecOptions { PlanOnly = true }).R.RestorePoint.Count);

        // 한계에 든 프로그램이 대상이 아니면(기록이 다른 쪽만 짚음) 그것을 대신 끝내지 않는다
        var ops4 = ExecutorTests.Pc();
        AddBrowser(ops4, 100, children: 5);
        AddBrowser(ops4, 300, children: 5);
        var other = new[] { new HeavyProc(102, "chrome", CpuAvg: 70, CpuLast: 80), new HeavyProc(303, "chrome", CpuAvg: 2, CpuLast: 1) };
        var (r4, _, _) = Run(ops4, EndSuspect, Slow with { Heavy = other, CpuAvgPct = 82 }, options: new ExecOptions { OnlyRoots = new[] { 300 } });
        Assert.Equal("refused", r4.Outcome);
        Assert.Empty(ops4.CloseRequested);
    }

    [Fact]
    public void Without_a_pointed_pid_every_copy_is_a_target()
    {
        var ops = ExecutorTests.Pc();
        AddBrowser(ops, 100, children: 3);
        AddBrowser(ops, 300, children: 3);
        var ctx = Slow with { Heavy = new[] { new HeavyProc(9999, "chrome"), new HeavyProc(101, "notchrome") } };   // 이미 끝난 PID · 이름이 다른 PID
        var (r, _, saved) = Run(ops, EndSuspect, ctx);
        Assert.Equal("executed", r.Outcome);
        Assert.Equal(new[] { 100, 300 }, ops.CloseRequested.OrderBy(x => x));
        Assert.Equal(2, saved!.Count);
    }

    [Fact]
    public void A_product_name_shared_by_two_programs_is_not_guessed()
    {
        var ops = ExecutorTests.Pc();
        AddBrowser(ops, 100, children: 1);
        AddBrowser(ops, 300, children: 1, name: "chrome_proxy", exe: @"C:\Program Files\Google\Chrome\Application\chrome_proxy.exe");
        var (r, _, saved) = Run(ops, EndSuspect, Slow);
        Assert.Equal("refused", r.Outcome);
        Assert.Empty(ops.CloseRequested);
        Assert.Null(saved);
    }

    [Fact]
    public void A_protected_process_is_not_ended_even_when_named_by_its_product()
    {
        var ops = ExecutorTests.Pc();
        ops.Procs.Add(new ProcInfo(700, "explorer", @"C:\Windows\explorer.exe", null, T0, ParentPid: 1, Product: "Windows 탐색기"));
        var (r, _, _) = Run(ops, EndSuspect with { Automation = "stop_process:Windows 탐색기" }, Slow);
        Assert.Equal("refused", r.Outcome);
        Assert.Empty(ops.Killed);
    }

    [Fact]
    public void A_missing_program_is_still_target_not_found()
    {
        var ops = ExecutorTests.Pc();
        Assert.Equal("target_not_found", Run(ops, EndSuspect, Slow).R.Outcome);
    }

    [Fact]
    public void Followers_that_stay_behind_are_ended_after_the_root()
    {
        var ops = ExecutorTests.Pc();
        ops.ChildrenFollow = false;
        AddBrowser(ops, 100, children: 3);
        var (r, _, saved) = Run(ops, EndSuspect, Slow);
        Assert.Equal("executed", r.Outcome);
        Assert.Equal(new[] { 100, 101, 102, 103 }, ops.Killed);
        Assert.Single(saved!);
    }

    [Fact]
    public void A_window_that_closed_while_the_process_stayed_in_the_background_is_ended()
    {
        var ops = ExecutorTests.Pc();
        AddBrowser(ops, 100, children: 2);
        ops.CloseAs[100] = CloseResult.WindowClosed;
        var (r, log, _) = Run(ops, EndSuspect, Slow);
        Assert.Equal("executed", r.Outcome);
        Assert.Contains(100, ops.Killed);
        Assert.Contains("창을 닫은 뒤", string.Join(" ", r.Stopped));
        Assert.DoesNotContain("needs_force", log);
    }

    [Fact]
    public void A_root_that_does_not_close_still_asks_the_user_and_nothing_is_forced()
    {
        var ops = ExecutorTests.Pc();
        AddBrowser(ops, 100, children: 4);
        ops.CloseAs[100] = CloseResult.NotClosed;
        var (r, _, _) = Run(ops, EndSuspect, Slow);
        Assert.Equal("needs_force", r.Outcome);
        Assert.Empty(ops.Killed);
        Assert.Equal(5, ops.Procs.Count(p => p.Name == "chrome"));
    }

    // ---- 느려짐: 끝낸 뒤의 PC 부하 ----

    [Fact]
    public void When_the_load_falls_after_the_program_ends_it_counts_as_solved_and_the_program_stays_closed()
    {
        var ops = ExecutorTests.Pc();
        AddBrowser(ops, 100, children: 6);
        ops.LoadBefore = new LoadSample(96, 61, 6200, 88, 900);
        ops.LoadAfter = new LoadSample(7, 55, 7100, null, null);
        var (r, log, _) = Run(ops, EndSuspect, Slow);
        Assert.Equal("load_relieved", r.Verification);
        Assert.Equal("solved", r.EngineResult);
        Assert.False(r.Restored);
        Assert.Empty(ops.Started);
        Assert.Equal(2, r.VerifyDetails.Count);
        Assert.Contains("96%", r.VerifyDetails[0]);
        Assert.Contains("7%", r.VerifyDetails[1]);
        Assert.Equal(96, r.LoadBefore!.CpuPct);                  // 화면이 숫자로 쓰는 값
        Assert.Equal(88, r.LoadBefore.TargetCpuPct);
        Assert.Equal(7, r.LoadAfter!.CpuPct);
        Assert.True(log.IndexOf("load_before") < log.IndexOf("close_requested"));
    }

    [Fact]
    public void When_the_load_stays_the_program_was_not_the_cause_and_is_started_again()
    {
        var ops = ExecutorTests.Pc();
        AddBrowser(ops, 100, children: 6, args: "--user-data-dir=C:\\Work\\p2");
        ops.LoadBefore = new LoadSample(95, 60, 6000, 3, 400);
        ops.LoadAfter = new LoadSample(93, 58, 6300, null, null);
        var (r, _, _) = Run(ops, EndSuspect, Slow);
        Assert.Equal("load_same", r.Verification);
        Assert.Equal("not_solved", r.EngineResult);
        Assert.True(r.Restored);
        Assert.Equal(new[] { (ChromeExe, (string?)"--user-data-dir=C:\\Work\\p2") }, ops.Started);   // 뿌리 하나만, 같은 인자로
    }

    [Fact]
    public void A_busy_gpu_is_compared_the_same_way()
    {
        // 12/9: WebGL 같은 실제 웹 페이지는 CPU 가 아니라 GPU 를 쓴다 — GPU 50% 이상이면 끝낸 뒤 GPU 로 견준다
        var ops = ExecutorTests.Pc();
        AddBrowser(ops, 100, children: 6);
        ops.LoadBefore = new LoadSample(18, 40, 9000, 12, 700, GpuPct: 97);
        ops.LoadAfter = new LoadSample(9, 38, 9200, null, null, GpuPct: 4);
        var (r, _, _) = Run(ops, EndSuspect, Slow);
        Assert.Equal("load_relieved", r.Verification);
        Assert.Contains("GPU 97%", r.VerifyDetails[0]);

        var still = ExecutorTests.Pc();
        AddBrowser(still, 100, children: 6);
        still.LoadBefore = new LoadSample(18, 40, 9000, 12, 700, GpuPct: 97);
        still.LoadAfter = new LoadSample(9, 38, 9200, null, null, GpuPct: 95);
        Assert.Equal("load_same", Run(still, EndSuspect, Slow).R.Verification);

        var idle = ExecutorTests.Pc();        // GPU 를 읽지 못한 PC(null)는 예전과 같다 — CPU · 메모리만
        AddBrowser(idle, 100, children: 6);
        idle.LoadBefore = new LoadSample(18, 40, 9000, 12, 700);
        idle.LoadAfter = new LoadSample(9, 38, 9200, null, null);
        Assert.Equal("not_verified", Run(idle, EndSuspect, Slow).R.Verification);
    }

    [Fact]
    public void Memory_pressure_is_compared_the_same_way()
    {
        var ops = ExecutorTests.Pc();
        AddBrowser(ops, 100, children: 6);
        ops.LoadBefore = new LoadSample(22, 94, 480, 5, 5200);
        ops.LoadAfter = new LoadSample(15, 58, 6700, null, null);
        Assert.Equal("load_relieved", Run(ops, EndSuspect, Slow).R.Verification);

        var still = ExecutorTests.Pc();
        AddBrowser(still, 100, children: 6);
        still.LoadBefore = new LoadSample(22, 94, 480, 5, 300);
        still.LoadAfter = new LoadSample(20, 92, 640, null, null);
        var (r, _, _) = Run(still, EndSuspect, Slow);
        Assert.Equal("load_same", r.Verification);
        Assert.True(r.Restored);
    }

    [Fact]
    public void A_pc_that_was_not_busy_gives_nothing_to_compare_and_the_person_decides()
    {
        var ops = ExecutorTests.Pc();
        AddBrowser(ops, 100, children: 6);
        ops.LoadBefore = new LoadSample(12, 55, 7000, 2, 800);
        ops.LoadAfter = new LoadSample(8, 50, 7600, null, null);
        var (r, _, _) = Run(ops, EndSuspect, Slow);
        Assert.Equal("executed", r.Outcome);
        Assert.Equal("not_verified", r.Verification);
        Assert.Equal("skipped", r.EngineResult);
        Assert.False(r.Restored);
        Assert.Equal(1, ops.LoadMeasured);                         // 끝낸 뒤는 재지 않았다
        Assert.Contains("바쁘지 않았습니다", string.Join(" ", r.VerifyDetails));
    }

    [Theory]
    [InlineData("app_crash")]
    [InlineData("freeze")]
    [InlineData(null)]
    public void The_load_is_compared_only_for_a_slow_pc(string? symptom)
    {
        var ops = ExecutorTests.Pc();
        AddBrowser(ops, 100, children: 2);
        ops.LoadBefore = new LoadSample(96, 61, 6200, 88, 900);
        ops.LoadAfter = new LoadSample(95, 61, 6200, null, null);
        var (r, _, _) = Run(ops, EndSuspect, Slow with { SymptomType = symptom });
        Assert.Equal(0, ops.LoadMeasured);
        Assert.Equal("not_verified", r.Verification);
        Assert.False(r.Restored);                                  // 꺼짐 · 멈춤의 점검은 부하로 판정하지 않는다
    }

    [Fact]
    public void A_pc_that_cannot_be_measured_is_not_verified()
    {
        var ops = ExecutorTests.Pc();
        AddBrowser(ops, 100, children: 2);                          // LoadBefore = null
        var (r, _, _) = Run(ops, EndSuspect, Slow);
        Assert.Equal("executed", r.Outcome);
        Assert.Equal("not_verified", r.Verification);
    }

    [Fact]
    public void The_plan_names_the_program_and_its_followers_and_changes_nothing()
    {
        var ops = ExecutorTests.Pc();
        AddBrowser(ops, 100, children: 31);
        var (r, _, _) = Run(ops, EndSuspect, Slow, options: new ExecOptions { PlanOnly = true });
        Assert.Contains("Google Chrome(chrome)", r.Changes[0]);
        Assert.Contains("딸린 프로세스 31개", r.Changes[1]);
        Assert.Equal(0, ops.LoadMeasured);
        Assert.NotNull(r.RestoreHint);
    }

    // ---- 덩어리로 묶기 ----

    [Fact]
    public void A_parent_that_started_later_is_a_reused_pid_not_a_parent()
    {
        var set = new List<ProcInfo>
        {
            new(10, "app", "a.exe", null, T0.AddMinutes(5), ParentPid: 1),
            new(11, "app", "a.exe", null, T0, ParentPid: 10),            // 10 번보다 먼저 시작했다 — 10 번은 부모가 아니다
            new(12, "app", "a.exe", null, T0.AddMinutes(6), ParentPid: 10),
            new(13, "app", "a.exe", null, T0.AddMinutes(7), ParentPid: 12),
            new(14, "app", "a.exe", null, null, ParentPid: null),
        };
        var trees = Executor.Trees(set);
        Assert.Equal(new[] { 10, 11, 14 }, trees.Select(t => t.Root.Pid).OrderBy(x => x));
        Assert.Equal(new[] { 10, 12, 13 }, trees.Single(t => t.Root.Pid == 10).Members.Select(m => m.Pid).OrderBy(x => x));
    }

    [Fact]
    public void The_symptom_and_the_heavy_processes_are_read_from_the_snapshot()
    {
        const string snapshot = """
        {"symptom":{"type":"slow","target_process":""},
         "resource_recent":{"cpu_total_pct_avg":55.9,"cpu_total_pct_max":100,
           "top_cpu":[{"pid":4608,"name":"chrome","cpu_avg":33.3,"cpu_last":91.2},{"pid":3668,"name":"msmpeng"}],
           "top_memory":[{"pid":3668,"name":"MsMpEng"},{"pid":8272,"name":"chrome"}],"top_io":[{"pid":3412,"name":"svchost"}]}}
        """;
        using var s = JsonDocument.Parse(snapshot);
        var ctx = Requests.ContextFor(s.RootElement, EndSuspect);
        Assert.Equal("slow", ctx.SymptomType);
        Assert.Equal(new[] { 4608, 3668, 8272, 3412 }, ctx.Heavy.Select(h => h.Pid));
        Assert.Equal(33.3, ctx.Heavy[0].CpuAvg);
        Assert.Equal(91.2, ctx.Heavy[0].CpuLast);
        Assert.Null(ctx.Heavy[2].CpuAvg);          // 메모리 목록에서만 본 프로세스
        Assert.Equal(55.9, ctx.CpuAvgPct);
        Assert.Null(ctx.VictimPid);
        using var none = JsonDocument.Parse("""{"symptom":{"type":"app_crash"}}""");
        Assert.Empty(Requests.ContextFor(none.RootElement, EndSuspect).Heavy);
    }

    // ---- 진짜 PC 에서 읽기만 (바꾸지 않는다) ----

    [Fact]
    public void The_real_pc_can_be_measured_and_listed_without_changing_anything()
    {
        var ops = new WindowsOps();
        var me = ops.Find(Environment.ProcessId);
        Assert.NotNull(me);
        var load = ops.MeasureLoad(new[] { Environment.ProcessId }, 300);
        Assert.NotNull(load);
        Assert.InRange(load!.CpuPct, 0, 100);
        Assert.InRange(load.MemoryPct, 1, 100);
        Assert.True(load.AvailMb > 0);
        Assert.NotNull(load.TargetCpuPct);
        var same = ops.FindByName(me!.Name);
        Assert.Contains(same, p => p.Pid == Environment.ProcessId && p.ParentPid is > 0);
    }
}
