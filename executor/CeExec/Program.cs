// ce-exec — 엔진이 정한 점검·조치를 사용자가 고른 수준 안에서 실행하고, 실행 전 원복 지점·실행 후 확인·로그를 남기는 실행기 (2026-12-04).
// 수집기(collector/)와 별개의 프로그램이다: 수집기는 읽기만 하고, PC 를 바꾸는 일은 여기서만 한다(CLAUDE.md 원칙 3).
//
//   ce-exec plan    --diagnosis d.json --snapshot s.json [--level N] [--step 0]          무엇을 할지(또는 왜 안 할지)만 말한다. 실행 없음
//   ce-exec run     --diagnosis d.json --snapshot s.json --level N [--yes] [--step 0] --out <폴더> [--verify-sec 20]
//   ce-exec restore --out <폴더>                                                          그 폴더의 원복 지점대로 되돌린다
//   ce-exec observe --diagnosis d.json --snapshot s.json --collector <BlackBox.exe> --out <폴더> [--seconds 13] [--allow-observe browser_extensions]
//                   진단이 청한 추가 관찰(follow_up.observe)을 한다. 읽기 전용이라 수준 0 에서 된다. 얻은 것을 더한 스냅샷을
//                   <폴더>\snapshot-observed.json 으로 낸다 — 엔진에 그것으로 다시 진단을 청한다. 원래 스냅샷은 고치지 않는다.
//   ce-exec loop    --snapshot s.json --engine <crash_engine.exe> --collector <BlackBox.exe> --level N [--yes] --out <폴더> [--allow-observe browser_extensions]
//                   한 바퀴: 엔진의 진단 → (진단이 청하면) 추가 관찰 → 다시 진단 → 고른 수준 안의 조치 → 확인(Loop.cs).
//                   <폴더>에 diagnosis.json · observe.json · snapshot-observed.json · diagnosis-2.json · result.json · loop.json 이 남는다.
//
// 2026-12-06: 수준 1 의 프로그램 끝내기는 보이는 창이 있으면 먼저 정상 종료를 요청한다(--close-wait-sec 8). 끝나지 않으면 needs_force 로 멈추고,
//   화면이 사용자에게 다시 물은 뒤 --force-kill 로 부른다(저장하지 않은 작업이 사라질 수 있음을 알린 뒤).
// --level 은 사용자가 고른 조치 수준이다(0 관찰 · 1 일시 조치 · 2 설정 변경 · 3 시스템 변경). 주지 않으면 0 이고 아무것도 실행하지 않는다.
// 2026-12-05: 수준 2 · 3 (Changes.cs, docs/evaluation-design-v3.md 6.1절). 수준 3 은 건마다 --approval <파일>(화면이 사용자의 동의를 받아 만든 것)이 있어야 하고,
//   그 승인은 조치 · 점검 단계 · 진단 파일의 해시가 같고 30분 안의 것이어야 한다. 수준 2 이상은 관리자 권한이 없으면 needs_admin 으로 끝난다.
//   run 의 확인: --watch-sec N(새 오류를 지켜보는 시간, 기본 20) · --verify-command <exe> [--verify-args "..."](재현 확인 — 0 이 아니면 나빠진 것).
//   나빠지면 스스로 원복한다. 원복 지점: 수준 1 은 restore-point.json(끝낸 프로그램), 수준 2 · 3 은 restore-change.json(바꾸기 전 상태 · 드라이버 꾸러미 사본 · MSI 사본 · 시스템 복원 지점).
//   plan 은 수준 2 · 3 의 위험 판정까지 한다(바꾸지 않는다) — 화면이 승인 창에 그 판정과 "실행하면 / 되돌리기" 를 보인다.
// --allow-observe 는 사용자가 이번에 허락한 관찰(쉼표로 여럿). 허락이 있어야 하는 관찰(지금은 browser_extensions — 브라우저 확장 목록)은
// 이것이 없으면 not_allowed 로 끝나고 수집기를 부르지 않는다(2026-12-04, docs/handoff.md 7절 13번). 응답 없는 창의 관찰은 허락 없이 된다.
// d.json = crash_engine diagnose --mode auto --json 의 결과, s.json = 수집기의 engine-snapshot.json.
// 결과는 표준 출력과 <폴더>\result.json 에 JSON 으로 나온다. engine_result 는 crash_engine session report 의 --result 값이다.
using System.Text.Encodings.Web;
using System.Text.Json;
using CeExec;

try { Console.OutputEncoding = new System.Text.UTF8Encoding(false); } catch { }
var jsonOut = new JsonSerializerOptions { WriteIndented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping, PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower };

string mode = args.Length > 0 ? args[0] : "help";
string? Opt(string name) { int i = Array.IndexOf(args, name); return i >= 0 && i + 1 < args.Length ? args[i + 1] : null; }
int OptInt(string name, int def) => int.TryParse(Opt(name), out var v) ? v : def;
var allowedObservations = new HashSet<string>((Opt("--allow-observe") ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries), StringComparer.OrdinalIgnoreCase);

if (mode is not ("plan" or "run" or "restore" or "observe" or "loop"))
{
    Console.Error.WriteLine("usage: ce-exec plan|run --diagnosis d.json --snapshot s.json [--level N] [--yes] [--step 0] [--out dir] [--verify-sec 20]\n       ce-exec restore --out dir\n       ce-exec observe --diagnosis d.json --snapshot s.json --collector BlackBox.exe --out dir [--seconds 13] [--allow-observe browser_extensions]\n       ce-exec loop --snapshot s.json --engine crash_engine.exe --collector BlackBox.exe --level N [--yes] --out dir [--allow-observe browser_extensions]");
    return 2;
}

string? outDir = Opt("--out");
if (mode != "plan" && string.IsNullOrEmpty(outDir)) { Console.Error.WriteLine("--out <폴더> 가 필요합니다(원복 지점과 로그를 적을 곳)."); return 2; }
if (outDir != null) Directory.CreateDirectory(outDir);
string? logPath = outDir == null ? null : Path.Combine(outDir, "actions.log.jsonl");
string? restorePath = outDir == null ? null : Path.Combine(outDir, "restore-point.json");
string? changePath = outDir == null ? null : Path.Combine(outDir, "restore-change.json");
bool SaveChange(ChangeRestore point)
{
    try { File.WriteAllText(changePath!, JsonSerializer.Serialize(point, jsonOut)); return true; }
    catch { return false; }
}
ExecOptions Options(bool planOnly, string? diagnosisFile)
{
    Approval? approval = null;
    if (Opt("--approval") is { } ap && File.Exists(ap))
    {
        try { approval = JsonSerializer.Deserialize<Approval>(File.ReadAllText(ap), jsonOut); }
        catch (Exception e) { Log("approval_unreadable", new { file = ap, error = e.Message }); }
    }
    return new ExecOptions
    {
        PlanOnly = planOnly, Approval = approval, OutDir = outDir,
        DiagnosisSha256 = diagnosisFile is not null && File.Exists(diagnosisFile) ? Approval.Sha256OfFile(diagnosisFile) : null,
        VerifyCommand = Opt("--verify-command"), VerifyArgs = Opt("--verify-args"), WatchSeconds = Math.Clamp(OptInt("--watch-sec", 20), 0, 300),
        CloseWaitMs = Math.Clamp(OptInt("--close-wait-sec", 8), 1, 60) * 1000, ForceKill = args.Contains("--force-kill"),
        OnlyRoots = (Opt("--only-roots") ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                    .Select(x => int.TryParse(x, out int v) ? v : 0).Where(v => v > 0).ToArray() is { Length: > 0 } roots ? roots : null,
    };
}
var changes = new WindowsChangeOps();

void Log(string what, object? detail)
{
    if (logPath == null) return;
    var line = JsonSerializer.Serialize(new { at = DateTimeOffset.Now, what, detail }, new JsonSerializerOptions { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping });
    // 2026-12-09 점검 4.4: 로그를 못 쓰면 예외로 죽어 원복 전에 멈출 수 있었다 — 표준 오류로 돌리고 계속한다
    try { File.AppendAllText(logPath, line + Environment.NewLine); }
    catch (Exception e) { try { Console.Error.WriteLine($"[log-unavailable] {e.Message}: {line}"); } catch { } }
}

var ops = new WindowsOps();

if (mode == "restore")
{
    if (File.Exists(changePath))
    {
        // 수준 2 · 3 의 원복 지점 — 바꾸기 전 상태로. 이미 그 상태면 아무것도 하지 않는다(여러 번 불러도 같다).
        var cp = JsonSerializer.Deserialize<ChangeRestore>(File.ReadAllText(changePath!), jsonOut);
        var cr = new ExecResult { Outcome = "restore" };
        if (cp is null) { Console.Error.WriteLine("원복 지점을 읽지 못했습니다."); return 2; }
        if (ChangeRestore.RestoreProblem(cp, outDir!) is { } bad)
        {
            cr.Outcome = "refused"; cr.Reason = bad;
            Log("restore_refused", new { cp.Kind, cp.Target, reason = bad });
            File.WriteAllText(Path.Combine(outDir!, "restore-result.json"), JsonSerializer.Serialize(cr, jsonOut));
            Console.WriteLine(JsonSerializer.Serialize(cr, jsonOut));
            return 1;
        }
        if (!changes.IsElevated) { cr.Outcome = "needs_admin"; cr.Reason = "되돌리려면 관리자 권한이 필요합니다."; Console.WriteLine(JsonSerializer.Serialize(cr, jsonOut)); File.WriteAllText(Path.Combine(outDir!, "restore-result.json"), JsonSerializer.Serialize(cr, jsonOut)); return 1; }
        Log("restore_requested", new { cp.Kind, cp.Target });
        new ChangeRunner(changes, ops, Log, _ => true, new ExecOptions { OutDir = outDir }).Restore(cp, cr);
        cr.Reason = cr.Restored ? "바꾸기 전 상태로 되돌렸습니다." : string.Join("; ", cr.RestoreErrors) + (cr.RestoreHint is null ? "" : " " + cr.RestoreHint);
        File.WriteAllText(Path.Combine(outDir!, "restore-result.json"), JsonSerializer.Serialize(cr, jsonOut));
        Console.WriteLine(JsonSerializer.Serialize(cr, jsonOut));
        return cr.Restored ? 0 : 1;
    }
    if (!File.Exists(restorePath)) { Console.Error.WriteLine($"원복 지점이 없습니다: {restorePath}"); return 2; }
    var point = JsonSerializer.Deserialize<List<RestoreEntry>>(File.ReadAllText(restorePath!), jsonOut) ?? new();
    var rr = new ExecResult { Outcome = "restore" };
    Log("restore_requested", new { entries = point.Count });
    new Executor(ops, Log, _ => true).Restore(point, rr);
    Console.WriteLine(JsonSerializer.Serialize(rr, jsonOut));
    return rr.Restored ? 0 : 1;
}

if (mode == "loop")
{
    string? snapshot = Opt("--snapshot"), engine = Opt("--engine"), collectorExe = Opt("--collector");
    if (snapshot == null || !File.Exists(snapshot)) { Console.Error.WriteLine("--snapshot <engine-snapshot.json> 이 필요합니다."); return 2; }
    if (engine == null || !File.Exists(engine)) { Console.Error.WriteLine("--engine <crash_engine.exe> 가 필요합니다(진단은 엔진이 합니다)."); return 2; }
    if (collectorExe == null || !File.Exists(collectorExe)) { Console.Error.WriteLine("--collector <수집기 실행 파일> 이 필요합니다(추가 관찰은 수집기의 읽기 전용 모드가 합니다)."); return 2; }
    var loopObserver = new Observer((arguments, timeoutSec) => RunCollector(collectorExe, arguments, timeoutSec), Log) { WatchSeconds = Math.Clamp(OptInt("--seconds", 13), 3, 60), Allowed = allowedObservations };
    if (allowedObservations.Count > 0) Log("observe_allowed_by_user", new { allowed = allowedObservations });
    var loopExecutor = new Executor(ops, Log, point =>
    {
        try { File.WriteAllText(restorePath!, JsonSerializer.Serialize(point, jsonOut)); return true; }
        catch { return false; }
    }, changes, SaveChange) { VerifySeconds = OptInt("--verify-sec", 20) };
    // 한 바퀴 안에서 만든 진단에는 미리 승인할 수 없다 — 수준 3 의 단계는 needs_approval 로 끝나고, 화면이 그 진단으로 승인을 받아 run 을 부른다
    var loop = new Loop((snapshotFile, diagnosisFile) => RunEngine(engine, snapshotFile, diagnosisFile), loopObserver, loopExecutor, Log, jsonOut)
    { Options = Options(planOnly: false, diagnosisFile: null) };
    var loopResult = loop.Run(snapshot, outDir!, OptInt("--level", 0), args.Contains("--yes"));
    Console.WriteLine(JsonSerializer.Serialize(loopResult, jsonOut));
    return loopResult.Outcome == "done" ? 0 : 1;
}

string? diagPath = Opt("--diagnosis"), snapPath = Opt("--snapshot");
if (diagPath == null || !File.Exists(diagPath) || snapPath == null || !File.Exists(snapPath))
{
    Console.Error.WriteLine("--diagnosis 와 --snapshot 파일이 필요합니다.");
    return 2;
}
int level = OptInt("--level", 0), step = OptInt("--step", 0);
bool yes = args.Contains("--yes");

if (mode == "observe")
{
    string? collector = Opt("--collector");
    if (collector == null || !File.Exists(collector)) { Console.Error.WriteLine("--collector <수집기 실행 파일> 이 필요합니다(관찰은 수집기의 읽기 전용 모드가 합니다)."); return 2; }
    using var od = JsonDocument.Parse(File.ReadAllText(diagPath));
    var observer = new Observer((arguments, timeoutSec) => RunCollector(collector, arguments, timeoutSec), Log) { WatchSeconds = Math.Clamp(OptInt("--seconds", 13), 3, 60), Allowed = allowedObservations };
    if (allowedObservations.Count > 0) Log("observe_allowed_by_user", new { allowed = allowedObservations });
    Log("observe_requested", new { requested = Observer.Requested(od.RootElement).Select(r => r.Automation) });
    var obs = observer.Run(od.RootElement, File.ReadAllText(snapPath), out var mergedSnapshot);
    if (mergedSnapshot != null)
    {
        obs.Snapshot = Path.Combine(outDir!, "snapshot-observed.json");
        File.WriteAllText(obs.Snapshot, mergedSnapshot);
    }
    File.WriteAllText(Path.Combine(outDir!, "observe.json"), JsonSerializer.Serialize(obs, jsonOut));
    Console.WriteLine(JsonSerializer.Serialize(obs, jsonOut));
    return 0;
}

using var diag = JsonDocument.Parse(File.ReadAllText(diagPath));
using var snap = JsonDocument.Parse(File.ReadAllText(snapPath));
if (!Requests.TryRead(diag.RootElement, step, out var request, out var why))
{
    var none = new ExecResult { Outcome = "guide", Reason = why, ChosenLevel = level };
    Log("guide", new { step, why });
    if (mode == "run") File.WriteAllText(Path.Combine(outDir!, "result.json"), JsonSerializer.Serialize(none, jsonOut));
    Console.WriteLine(JsonSerializer.Serialize(none, jsonOut));
    return 0;
}
var ctx = Requests.ContextFor(snap.RootElement, request!);
// 엔진이 이 진단을 "근거가 약하다"고 했는가 — 그러면 수준이 맞아도 스스로 실행하지 않는다(Executor 6)
bool weak = diag.RootElement.TryGetProperty("weak_evidence", out var weakEl) && weakEl.ValueKind == JsonValueKind.True;

ExecResult result;
if (mode == "plan")
{
    // 실행하지 않고 판정만: 프로세스는 아무것도 하지 않는 가짜를 끼우고, 수준 2 · 3 은 위험 판정까지만 한다(PlanOnly — 바꾸지 않는다)
    result = new Executor(new DryOps(ops), (_, _) => { }, _ => true, changes, _ => true) { VerifySeconds = 0 }
        .Run(request!, ctx, level, yes, weak, Options(planOnly: true, diagnosisFile: diagPath));
    if (result.Outcome == "executed") { result.Outcome = "would_execute"; result.Reason = "이 수준에서 실행할 수 있는 조치입니다(지금은 실행하지 않았습니다)."; result.Verification = null; result.EngineResult = "skipped"; }
    if (weak && result.Outcome is "would_execute" or "needs_approval") result.Reason += " (엔진이 근거가 약한 진단이라고 했습니다 — 사용자가 확인해야 실행됩니다.)";
    if (outDir != null) File.WriteAllText(Path.Combine(outDir, "plan.json"), JsonSerializer.Serialize(result, jsonOut));
}
else
{
    var options = Options(planOnly: false, diagnosisFile: diagPath);
    Log("requested", new { request, level, yes, weak_evidence = weak, context = ctx, approval = options.Approval is not null, options.VerifyCommand, options.WatchSeconds });
    var exec = new Executor(ops, Log, point =>
    {
        try { File.WriteAllText(restorePath!, JsonSerializer.Serialize(point, jsonOut)); return true; }
        catch { return false; }
    }, changes, SaveChange) { VerifySeconds = OptInt("--verify-sec", 20) };
    result = exec.Run(request!, ctx, level, yes, weak, options);
    File.WriteAllText(Path.Combine(outDir!, "result.json"), JsonSerializer.Serialize(result, jsonOut));
}
Console.WriteLine(JsonSerializer.Serialize(result, jsonOut));
return 0;

/// <summary>수집기의 읽기 전용 관찰 모드를 실행하고 표준 출력을 받는다. 제한 시간을 넘기면 그 프로세스(우리가 띄운 것)를 닫는다.</summary>
static (int, string, string?) RunCollector(string exe, string arguments, int timeoutSec)
{
    try
    {
        var psi = new System.Diagnostics.ProcessStartInfo(exe, arguments)
        {
            UseShellExecute = false, RedirectStandardOutput = true, CreateNoWindow = true,
            StandardOutputEncoding = System.Text.Encoding.UTF8, WorkingDirectory = Path.GetDirectoryName(Path.GetFullPath(exe))!,
        };
        using var p = System.Diagnostics.Process.Start(psi)!;
        var read = p.StandardOutput.ReadToEndAsync();
        if (!p.WaitForExit(timeoutSec * 1000)) { try { p.Kill(); } catch { } return (-1, "", $"수집기의 관찰 모드가 {timeoutSec}초 안에 끝나지 않았습니다."); }
        return (p.ExitCode, read.Result, null);
    }
    catch (Exception e) { return (-1, "", "수집기의 관찰 모드를 실행하지 못했습니다: " + e.Message); }
}

/// <summary>엔진에 진단을 청한다(crash_engine diagnose &lt;스냅샷&gt; --mode auto --json &lt;파일&gt;). 실패하면 까닭, 성공하면 null.</summary>
static string? RunEngine(string exe, string snapshotFile, string diagnosisFile)
{
    try
    {
        var psi = new System.Diagnostics.ProcessStartInfo(exe)
        {
            UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true, CreateNoWindow = true,
            WorkingDirectory = Path.GetDirectoryName(Path.GetFullPath(exe))!,
        };
        foreach (var a in new[] { "diagnose", snapshotFile, "--mode", "auto", "--json", diagnosisFile }) psi.ArgumentList.Add(a);
        using var p = System.Diagnostics.Process.Start(psi)!;
        var stdout = p.StandardOutput.ReadToEndAsync();
        var stderr = p.StandardError.ReadToEndAsync();
        if (!p.WaitForExit(60_000)) { try { p.Kill(); } catch { } return "엔진이 60초 안에 끝나지 않았습니다."; }
        _ = stdout.Result; _ = stderr.Result;
        return File.Exists(diagnosisFile) ? null : $"엔진이 진단을 쓰지 않았습니다(종료 코드 {p.ExitCode}).";
    }
    catch (Exception e) { return "엔진을 실행하지 못했습니다: " + e.Message; }
}

/// <summary>plan 모드용: 조회는 진짜로, 바꾸는 일은 하지 않는다.</summary>
internal sealed class DryOps(ISystemOps real) : ISystemOps
{
    public DateTimeOffset Now => real.Now;
    public int OwnPid => real.OwnPid;
    public IReadOnlyList<ProcInfo> FindByName(string name) => real.FindByName(name);
    public IReadOnlyList<ProcInfo> FindByProduct(string product) => real.FindByProduct(product);   // 조회는 진짜로 (2026-12-06)
    public ProcInfo? Find(int pid) => real.Find(pid);
    public bool? WindowHung(int pid) => real.WindowHung(pid);   // 조회는 진짜로 — 계획도 "멈춘 창이 지금 있는가"를 보고 말한다 (2026-12-06 밤)
    public bool Kill(int pid, out string? error) { error = null; return true; }
    public CloseResult RequestClose(int pid, int waitMs) => CloseResult.Closed;   // 계획: 아무것도 닫지 않는다
    public int? Start(string path, string? arguments, out string? error) { error = null; return 0; }
    public void Sleep(int ms) { }
}
