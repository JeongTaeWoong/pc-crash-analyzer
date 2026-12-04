using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Media;
using CrashAnalyzer.UI.Models;
using CrashAnalyzer.UI.Services;

namespace CrashAnalyzer.UI;

/// <summary>
/// 원인 추적 · 조치 창 (2026-12-04, 정태웅 결정 — docs/handoff.md 7절 16번 "실행기를 화면에 붙인다").
///
/// 이 창은 실행기(executor/CeExec, ce-exec.exe)를 부르고 결과를 보여 주기만 한다. 판단(무엇이 원인인지 · 무엇을 더 읽을지 · 무엇을 할지)은
/// 엔진의 진단에 있고, 실행 규칙(수준 · 허용 목록 · 약한 진단이면 실행하지 않음 · 원복 지점 · 확인 · 원복)은 실행기에 있다.
///  - "먼저 살펴보기" = 수준 0 으로 한 바퀴: 진단 → (청하면) 관찰 → 다시 진단 → 할 일과 그 수준만 말한다. 아무것도 바꾸지 않는다.
///  - "이 수준으로 실행" = 사용자가 고른 수준으로 한 번 더. 실행 전에 무엇을 할지 다시 묻는다.
///  - 엔진이 확장 목록을 읽자고 하면 사용자에게 묻는다(7절 13번): 체크하지 않으면 실행기는 읽지 않는다(--allow-observe 를 넘기지 않음).
/// 기록 폴더: %LOCALAPPDATA%\PcCrashAnalyzer\ce-exec\&lt;시각&gt;-&lt;preview|run&gt; — 진단 · 관찰 · 원복 지점 · 조치 로그가 남는다.
/// </summary>
public partial class TraceFixWindow : Window
{
    private readonly string _snapshotPath;
    private string? _lastOut;
    private bool _busy;

    public sealed record StepRow(string Mark, Brush MarkBrush, string Title, string Detail);

    public TraceFixWindow(string snapshotPath)
    {
        InitializeComponent();
        _snapshotPath = snapshotPath;
        if (Tools(out string why) is null)
        {
            btnPreview.IsEnabled = false;
            txtState.Text = "실행기를 찾지 못했습니다: " + why;
        }
    }

    private int Level => rbLv2.IsChecked == true ? 2 : rbLv1.IsChecked == true ? 1 : 0;

    /// <summary>엔진 · 수집기 · 실행기의 위치. 하나라도 없으면 null 과 까닭.</summary>
    private static (string Engine, string Collector, string CeExec)? Tools(out string why)
    {
        why = "";
        string? root = RepoPaths.FindRepoRoot();
        if (root is null) { why = "엔진 · 수집기 폴더를 찾지 못함"; return null; }
        string engine;
        try { engine = RepoPaths.ResolveEnginePath(root); } catch (Exception ex) { why = ex.Message; return null; }
        string? collector = RepoPaths.BlackBoxExePath(root);
        if (collector is null) { why = "수집기(BlackBox.exe)가 없음"; return null; }
        string ce = RepoPaths.CeExecPath(root);
        if (!File.Exists(ce)) { why = "ce-exec.exe 가 없음 — " + ce; return null; }
        return (engine, collector, ce);
    }

    private async void OnPreview(object sender, RoutedEventArgs e) => await RunLoop(preview: true);

    private async void OnRun(object sender, RoutedEventArgs e)
    {
        int level = Level;
        if (level == 0)
        {
            MessageBox.Show(this, "Lv0 은 관찰만 합니다 — 먼저 살펴보기와 같습니다. 조치를 하려면 Lv1 이상을 고르세요.", "원인 추적 · 조치");
            return;
        }
        string what = _plannedStep ?? "엔진의 진단이 정한 첫 단계";
        if (MessageBox.Show(this,
                $"{RiskName(level)} 로 실행할까요?\n\n할 일: {what}\n\n실행 전에 원복 지점을 남기고, 실행 뒤 나아졌는지 확인합니다. 나아지지 않으면 다시 켭니다(되돌림).\n" +
                "엔진이 약한 진단이라고 한 것 · Windows 핵심 프로세스 · 수집기 자신 · 멈춘 프로그램 자신은 실행기가 끝내지 않습니다.",
                "실행 확인", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
        await RunLoop(preview: false);
    }

    private string? _plannedStep;

    private async Task RunLoop(bool preview)
    {
        if (_busy) return;
        var tools = Tools(out string why);
        if (tools is null) { txtState.Text = "실행기를 찾지 못했습니다: " + why; return; }
        _busy = true;
        btnPreview.IsEnabled = btnRun.IsEnabled = btnRestore.IsEnabled = false;
        int level = preview ? 0 : Level;
        string outDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PcCrashAnalyzer", "ce-exec",
            $"{DateTime.Now:yyyyMMdd-HHmmss}-{(preview ? "preview" : "run")}");
        var args = new List<string> { "loop", "--snapshot", Path.GetFullPath(_snapshotPath), "--engine", tools.Value.Engine, "--collector", tools.Value.Collector,
                                      "--level", level.ToString(), "--out", outDir };
        if (!preview) args.Add("--yes");                                   // 사용자가 방금 확인 창에서 "예"를 눌렀다
        if (chkAllowExt.IsChecked == true) { args.Add("--allow-observe"); args.Add("browser_extensions"); }
        txtState.Text = preview ? "살펴보는 중… (진단 · 필요하면 13초 관찰 — 아무것도 바꾸지 않습니다)" : $"{RiskName(level)} 로 실행하는 중… (확인까지 20초쯤)";
        try
        {
            var (exit, err) = await Task.Run(() => Exec(tools.Value.CeExec, args, 180));
            _lastOut = outDir;
            txtFolder.Text = outDir;
            btnFolder.IsEnabled = Directory.Exists(outDir);
            Show(outDir, preview, exit, err);
        }
        catch (Exception ex) { txtState.Text = "실행기를 부르지 못했습니다: " + ex.Message; }
        finally
        {
            _busy = false;
            btnPreview.IsEnabled = true;
        }
    }

    /// <summary>--shot-trace 용 (2026-12-04): 이미 돈 한 바퀴(loop.json 이 든 폴더)를 실행기를 부르지 않고 그대로 그린다.</summary>
    public void ShowSaved(string outDir, bool preview, bool allowExt)
    {
        chkAllowExt.IsChecked = allowExt;
        if (allowExt) pnlAsk.Visibility = Visibility.Visible;
        _lastOut = outDir;
        txtFolder.Text = outDir;
        btnFolder.IsEnabled = Directory.Exists(outDir);
        // 실행한 한 바퀴면 사용자가 그때 고른 수준을 먼저 맞춘다(상태 글이 그 수준으로 나오게)
        using (var saved = JsonDocument.Parse(File.ReadAllText(Path.Combine(outDir, "loop.json"))))
        {
            int chosen = Int(saved.RootElement, "level");
            if (!preview && chosen > 0) { rbLv1.IsChecked = chosen == 1; rbLv2.IsChecked = chosen == 2; }
        }
        Show(outDir, preview, 0, "");
        if (allowExt && string.IsNullOrEmpty(txtAsk.Text))
            txtAsk.Text = "엔진이 '어느 확장 프로그램인지'를 가리려면 브라우저의 확장 목록을 읽어야 한다고 합니다. 확장 목록은 허락을 받고 읽습니다.";
    }

    /// <summary>--shot-trace 용: 창 내용을 PNG 로 (사용자 화면을 캡처하지 않는다).</summary>
    public void SavePng(string outPath)
    {
        var rtb = new System.Windows.Media.Imaging.RenderTargetBitmap((int)ActualWidth, (int)ActualHeight, 96, 96, PixelFormats.Pbgra32);
        rtb.Render(this);
        var enc = new System.Windows.Media.Imaging.PngBitmapEncoder();
        enc.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(rtb));
        using var fs = File.Create(outPath);
        enc.Save(fs);
    }

    private static (int Exit, string Err) Exec(string exe, List<string> args, int timeoutSec)
    {
        var psi = new ProcessStartInfo(exe) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true,
                                              StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8 };
        foreach (var a in args) psi.ArgumentList.Add(a);
        using var p = Process.Start(psi) ?? throw new InvalidOperationException("ce-exec 를 시작하지 못함");
        var o = p.StandardOutput.ReadToEndAsync();
        var e = p.StandardError.ReadToEndAsync();
        if (!p.WaitForExit(timeoutSec * 1000)) { try { p.Kill(true); } catch { } return (-1, "시간 초과"); }
        return (p.ExitCode, e.Result);
    }

    /// <summary>loop.json 을 단계별 줄로 옮긴다. 화면은 판단하지 않는다 — 진단 · 실행기가 적은 말을 그대로 보인다.</summary>
    private void Show(string outDir, bool preview, int exit, string err)
    {
        string loopPath = Path.Combine(outDir, "loop.json");
        if (!File.Exists(loopPath)) { txtState.Text = $"실행기가 결과를 남기지 않았습니다(종료 코드 {exit}). {err}".Trim(); return; }
        using var doc = JsonDocument.Parse(File.ReadAllText(loopPath));
        var r = doc.RootElement;
        var rows = new List<StepRow>();
        Brush ok = Ui.Hex("#2F9E63"), warn = Ui.Hex("#B7791F"), dim = Ui.Hex("#8A94A6");

        if (Obj(r, "first") is { } first) rows.Add(DiagRow("1", "첫 진단", first, ok, warn));
        else rows.Add(new StepRow("1", warn, "첫 진단", Str(r, "reason") ?? "엔진이 진단을 내지 못했습니다"));

        bool askedExt = false;
        if (Obj(r, "observe") is { } obs)
        {
            var lines = new List<string>();
            foreach (var o in Arr(obs, "observations"))
            {
                string auto = Str(o, "automation") ?? "";
                string outcome = Str(o, "outcome") ?? "";
                if (auto.Contains("browser_extensions") && outcome == "not_allowed") askedExt = true;
                lines.Add($"{ObsName(auto)}: {OutcomeName(outcome)} — {Str(o, "reason")}".TrimEnd(' ', '—'));
            }
            lines.AddRange(ObservedExtensions(outDir));                    // 무엇을 읽었는지 (2026-12-04)
            string oc = Str(obs, "outcome") ?? "";
            rows.Add(new StepRow("2", oc == "observed" ? ok : dim, "추가 관찰 (읽기만)",
                lines.Count > 0 ? string.Join("\n", lines) : (Str(obs, "reason") ?? OutcomeName(oc))));
        }
        else rows.Add(new StepRow("2", dim, "추가 관찰 (읽기만)", "엔진이 더 읽자고 한 것이 없습니다."));

        if (Obj(r, "second") is { } second)
        {
            var row = DiagRow("3", "다시 진단 (관찰을 더한 기록으로)", second, ok, warn);
            // 관찰로 엔진이 새로 적은 말(2026-12-04): 첫 진단의 notes 에 없던 줄만 — 화면은 고르지 않고 엔진의 글을 옮긴다
            var added = NewNotes(outDir, first: Obj(r, "first") is { } f1 ? Str(f1, "file") : null, second: Str(second, "file"));
            if (added.Count > 0) row = row with { Detail = row.Detail + "\n엔진이 관찰로 새로 적은 것: " + string.Join("\n", added) };
            rows.Add(row);
        }
        else rows.Add(new StepRow("3", dim, "다시 진단", "관찰로 더한 것이 없어 첫 진단 그대로입니다."));

        _plannedStep = null;
        if (Obj(r, "executor") is { } ex)
        {
            string outcome = Str(ex, "outcome") ?? "";
            // 할 일의 이름은 엔진의 점검 계획에 적힌 글 그대로(2026-12-04) — 없으면 자동화 문자열 · 점검 id
            string automation = Str(ex, "automation") ?? "";
            var (label, target, advice) = PlanStep(outDir, Obj(r, "second") is { } s2 ? Str(s2, "file") : Obj(r, "first") is { } f2 ? Str(f2, "file") : null,
                                                   Str(ex, "check_id"));
            string step = label is not null ? label + (target is not null ? $" — {target}" : "") : automation.Length > 0 ? automation : Str(ex, "check_id") ?? "(없음)";
            int need = Int(ex, "required_level");
            _plannedStep = step + (need > 0 ? $" — 필요한 수준 Lv{need}" : "");
            var stopped = Arr(ex, "stopped").Select(x => x.GetString()).Where(x => x != null).ToList();
            string detail = $"할 일: {step}" + (need > 0 ? $" (Lv{need} 필요)" : "") + (label is not null && automation.Length > 0 ? $"\n실행기가 하는 일: {automation}" : "")
                            + (outcome == "guide" && advice is not null ? $"\n방법: {advice}" : "")
                            + $"\n결과: {ExecName(outcome)} — {Str(ex, "reason")}";
            if (stopped.Count > 0) detail += "\n끝낸 것: " + string.Join(", ", stopped);
            if (Str(ex, "verification") is { } v) detail += $"\n확인: {VerifyName(v)}" + (Num(ex, "verified_after_sec") is { } s ? $" ({s:0.#}초 뒤)" : "");
            if (Bool(ex, "restored")) detail += "\n나아지지 않아 원래대로 되돌렸습니다.";
            rows.Add(new StepRow("4", outcome == "executed" ? ok : outcome is "level_too_low" or "guide" ? dim : warn,
                preview ? "할 일 (살펴보기 — 실행하지 않음)" : "조치와 확인", detail));
            btnRestore.IsEnabled = !preview && outcome == "executed" && !Bool(ex, "restored") && File.Exists(Path.Combine(outDir, "restore-point.json"));
            btnRun.IsEnabled = need is 1 or 2 && !(outcome is "refused" or "weak_evidence" or "nothing_to_fix" or "not_implemented");
            if (need > 0 && Level < need) txtState.Text = $"할 일에는 Lv{need} 이 필요합니다. 수준을 고른 뒤 [이 수준으로 실행]을 누르세요.";
            else txtState.Text = preview ? "살펴봤습니다. 아무것도 바꾸지 않았습니다." : $"끝났습니다 ({Num(r, "seconds"):0.#}초).";
            if (outcome is "weak_evidence" or "nothing_to_fix" or "refused") txtState.Text = "실행기는 이 진단으로는 실행하지 않습니다 — " + Str(ex, "reason");
        }
        else txtState.Text = Str(r, "reason") ?? "실행 단계 없음";

        if (askedExt)
        {
            pnlAsk.Visibility = Visibility.Visible;
            txtAsk.Text = "엔진이 '어느 확장 프로그램인지'를 가리려면 브라우저의 확장 목록을 읽어야 한다고 합니다. 확장 목록은 허락을 받고 읽습니다 — 아래를 체크하고 다시 살펴보세요.";
        }

        icSteps.ItemsSource = rows;
        txtNone.Visibility = rows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>실행기가 허락을 받고 읽어 온 확장 목록(snapshot-observed.json 의 browser_extensions) — 이름 · 켜짐 · 어디서 왔나. 없으면 빈 목록.</summary>
    private static List<string> ObservedExtensions(string outDir)
    {
        var lines = new List<string>();
        string p = Path.Combine(outDir, "snapshot-observed.json");
        if (!File.Exists(p)) return lines;
        try
        {
            using var d = JsonDocument.Parse(File.ReadAllText(p));
            if (!d.RootElement.TryGetProperty("browser_extensions", out var be)) return lines;
            foreach (var b in Arr(be, "browsers"))
                foreach (var prof in Arr(b, "profiles"))
                {
                    var items = Arr(prof, "extensions").Select(x =>
                        $"{Str(x, "name") ?? Str(x, "id")} — {(Bool(x, "enabled") ? "켜짐" : "꺼짐")} · {Origin(Str(x, "location") ?? "")}"
                        + (Num(x, "days_before_mark") is { } days ? $" · {days:0}일 전 설치·갱신" : "")).ToList();
                    int builtin = Int(prof, "skipped_builtin");
                    lines.Add($"읽은 확장({Str(b, "browser")} · {Str(prof, "profile")}): " + (items.Count > 0 ? string.Join(" / ", items) : "없음")
                              + (builtin > 0 ? $"  (브라우저 내장 {builtin}개는 셈만)" : ""));
                }
        }
        catch (Exception) { }
        return lines;
    }

    private static string Origin(string location) => location switch
    {
        "store" => "스토어", "command_line" => "명령줄로 올림", "unpacked" => "압축 풀린 폴더에서(개발자 모드)", "external" => "다른 프로그램이 설치",
        "policy" => "정책(관리자)", "other" => "기타", _ => location,
    };

    /// <summary>진단 파일의 점검 계획에서 그 점검(check_id)의 조치 이름 · 대상 · 안내. 없으면 셋 다 null.</summary>
    private static (string? Label, string? Target, string? Advice) PlanStep(string outDir, string? diagFile, string? checkId)
    {
        if (diagFile is null || checkId is null) return (null, null, null);
        string p = Path.Combine(outDir, diagFile);
        if (!File.Exists(p)) return (null, null, null);
        try
        {
            using var d = JsonDocument.Parse(File.ReadAllText(p));
            if (Obj(d.RootElement, "plan") is not { } plan) return (null, null, null);
            foreach (var st in Arr(plan, "steps"))
                if (Str(st, "check_id") == checkId)
                    return (Obj(st, "action") is { } a ? Str(a, "label") ?? Str(st, "label") : Str(st, "label"), Str(st, "target"), Str(st, "advice"));
        }
        catch (Exception) { }
        return (null, null, null);
    }

    /// <summary>두 번째 진단의 notes 가운데 첫 진단에 없던 줄.</summary>
    private static List<string> NewNotes(string outDir, string? first, string? second)
    {
        var added = new List<string>();
        if (first is null || second is null) return added;
        try
        {
            static List<string> Notes(string path)
            {
                using var d = JsonDocument.Parse(File.ReadAllText(path));
                return Arr(d.RootElement, "notes").Select(x => x.GetString() ?? "").Where(x => x.Length > 0).ToList();
            }
            string p1 = Path.Combine(outDir, first), p2 = Path.Combine(outDir, second);
            if (!File.Exists(p1) || !File.Exists(p2)) return added;
            var n1 = Notes(p1);
            added.AddRange(Notes(p2).Where(x => !n1.Contains(x)));
        }
        catch (Exception) { }
        return added;
    }

    private static StepRow DiagRow(string mark, string title, JsonElement d, Brush ok, Brush warn)
    {
        bool weak = Bool(d, "weak_evidence");
        string text = $"1순위: {Str(d, "candidate") ?? "(없음)"}" + (Num(d, "probability") is { } p ? $" {p * 100:0.0}%" : "") + (weak ? " — 약한 진단(근거가 모자람)" : "");
        var asked = Arr(d, "asked").Select(x => ObsName(x.GetString() ?? "")).ToList();
        if (asked.Count > 0) text += "\n엔진이 더 읽자고 한 것: " + string.Join(", ", asked);
        var chk = Arr(d, "checked").Select(x => x.GetString()).Where(x => x != null).Take(3).ToList();
        if (chk.Count > 0) text += "\n이번 기록에서 확인한 것: " + string.Join(" / ", chk);
        return new StepRow(mark, weak ? warn : ok, title, text);
    }

    private static string RiskName(int level) => level switch { 1 => "Lv1 일시 조치", 2 => "Lv2 설정 변경", _ => "Lv0 관찰" };
    private static string ObsName(string auto) => auto.Contains("hung_windows") ? "응답 없는 창이 지금 무엇을 기다리는지" : auto.Contains("browser_extensions") ? "브라우저의 확장 목록(허락 필요)" : auto;
    private static string OutcomeName(string o) => o switch
    {
        "observed" => "읽어 옴", "nothing_seen" => "읽을 것이 없었음", "not_allowed" => "허락하지 않아 읽지 않음", "not_implemented" => "실행기에 아직 없음",
        "refused" => "관찰이 아니라 하지 않음", "failed" => "실패", "nothing_to_observe" => "더 읽을 것 없음", _ => o,
    };
    private static string ExecName(string o) => o switch
    {
        "executed" => "실행함", "level_too_low" => "고른 수준이 낮아 실행하지 않음", "weak_evidence" => "약한 진단이라 실행하지 않음",
        "needs_confirmation" => "동의가 필요함", "not_implemented" => "실행기에 아직 없는 조치", "refused" => "실행기가 하지 않는 조치",
        "target_not_found" => "대상이 이미 없음", "nothing_to_fix" => "이미 나아져 할 일이 없음", "guide" => "안내만", _ => o,
    };
    private static string VerifyName(string v) => v switch
    {
        "recovered" => "멈췄던 프로그램이 다시 응답함", "still_hung" => "여전히 응답 없음", "victim_gone" => "멈췄던 프로그램이 꺼져 있음", "not_verified" => "확인하지 못함", _ => v,
    };

    private void OnOpenFolder(object sender, RoutedEventArgs e)
    {
        if (_lastOut != null && Directory.Exists(_lastOut)) Process.Start(new ProcessStartInfo("explorer.exe", _lastOut) { UseShellExecute = true });
    }

    private async void OnRestore(object sender, RoutedEventArgs e)
    {
        if (_lastOut is null || Tools(out _) is not { } tools) return;
        if (MessageBox.Show(this, "실행 전에 남긴 원복 지점대로 되돌릴까요? (끝낸 프로그램을 다시 켭니다)", "되돌리기", MessageBoxButton.YesNo) != MessageBoxResult.Yes) return;
        btnRestore.IsEnabled = false;
        var (exit, err) = await Task.Run(() => Exec(tools.CeExec, new List<string> { "restore", "--out", _lastOut }, 60));
        txtState.Text = exit == 0 ? "되돌렸습니다. 기록 폴더의 actions.log.jsonl 에 남았습니다." : $"되돌리지 못한 것이 있습니다(종료 코드 {exit}). {err}".Trim();
    }

    private static JsonElement? Obj(JsonElement e, string n) => e.ValueKind == JsonValueKind.Object && e.TryGetProperty(n, out var v) && v.ValueKind == JsonValueKind.Object ? v : null;
    private static IEnumerable<JsonElement> Arr(JsonElement e, string n) => e.ValueKind == JsonValueKind.Object && e.TryGetProperty(n, out var v) && v.ValueKind == JsonValueKind.Array ? v.EnumerateArray() : Enumerable.Empty<JsonElement>();
    private static string? Str(JsonElement e, string n) => e.ValueKind == JsonValueKind.Object && e.TryGetProperty(n, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
    private static double? Num(JsonElement e, string n) => e.ValueKind == JsonValueKind.Object && e.TryGetProperty(n, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetDouble() : null;
    private static int Int(JsonElement e, string n) => Num(e, n) is { } d ? (int)d : 0;
    private static bool Bool(JsonElement e, string n) => e.ValueKind == JsonValueKind.Object && e.TryGetProperty(n, out var v) && v.ValueKind == JsonValueKind.True;
}
