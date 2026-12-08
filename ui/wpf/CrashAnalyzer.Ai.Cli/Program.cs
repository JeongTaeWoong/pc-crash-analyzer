// ce-ai — AI 진단 라이브러리의 명령 줄 창구.
//   ce-ai bundle  <engine-snapshot.json>                       보낼 글(증거 묶음)만 출력한다. 아무것도 보내지 않는다.
//   ce-ai count   <engine-snapshot.json> [--model ID]          입력 토큰 수와 예상 요금(무료 호출). 키 확인용이기도 하다.
//   ce-ai ask     <engine-snapshot.json> [--model ID] [--json 파일]   한 번 묻는다(요금 발생). 답과 실제 사용량을 출력한다.
//   ce-ai key set | key show | key delete                      자기 API 키 등록(입력은 화면에 보이지 않는다) · 끝 네 글자 확인 · 삭제
//   bundle · count · ask 에 --raw: 원본 기록도 값을 빼지 않고 짧게 적어 붙인다(RawCompact). count 는 모델의 한도를 넘으면 종료 코드 3.
//   ask 는 원본 파일이 있으면 AI 가 원본의 조각을 도구로 골라 읽게 한다(방법 P3, 2026-12-05 기본). --no-agent 면 한 번만 묻는다.
// 키는 등록한 것(KeyStore)을 쓰고, 없으면 환경 변수 ANTHROPIC_API_KEY 를 쓴다(개발용). 키는 어디에도 출력하지 않는다.
using System.Text;
using System.Text.Json;
using CrashAnalyzer.Ai;

try { Console.OutputEncoding = Encoding.UTF8; } catch { }
if (args.Length == 0) { Console.Error.WriteLine("usage: ce-ai bundle|count|ask <engine-snapshot.json> [--model ID] [--json FILE]   |   ce-ai key set|show|delete"); return 2; }

string Arg(string name, string fallback) { int i = Array.IndexOf(args, name); return i >= 0 && i + 1 < args.Length ? args[i + 1] : fallback; }
string? Key() => KeyStore.Load() ?? Environment.GetEnvironmentVariable("ANTHROPIC_API_KEY") ?? Environment.GetEnvironmentVariable("ANTHROPIC_API_KEY", EnvironmentVariableTarget.User);

if (args[0] == "key")
{
    string sub = args.Length > 1 ? args[1] : "show";
    if (sub == "set")
    {
        Console.Write("API 키(입력은 보이지 않습니다): ");
        var sb = new StringBuilder();
        while (true)
        {
            var k = Console.ReadKey(intercept: true);
            if (k.Key == ConsoleKey.Enter) break;
            if (k.Key == ConsoleKey.Backspace) { if (sb.Length > 0) sb.Length--; continue; }
            if (!char.IsControl(k.KeyChar)) sb.Append(k.KeyChar);
        }
        Console.WriteLine();
        if (sb.Length < 20) { Console.Error.WriteLine("키가 너무 짧습니다. 저장하지 않았습니다."); return 1; }
        KeyStore.Save(sb.ToString());
        Console.WriteLine($"저장했습니다: {KeyStore.Masked(sb.ToString())}  ({KeyStore.DefaultPath})");
        return 0;
    }
    if (sub == "delete") { KeyStore.Delete(); Console.WriteLine("등록된 키를 지웠습니다."); return 0; }
    Console.WriteLine(KeyStore.Exists() ? $"등록된 키: {KeyStore.Masked(KeyStore.Load())}" : "등록된 키가 없습니다.");
    return 0;
}

// ce-ai explain-action <진단 d.json> <ce-exec plan 의 plan.json> [--model ID] [--json 파일] (2026-12-05): 승인 창의 AI 설명과 같은 글 · 같은 호출(ActionExplanation).
if (args[0] == "explain-action")
{
    if (args.Length < 3 || !File.Exists(args[1]) || !File.Exists(args[2])) { Console.Error.WriteLine("usage: ce-ai explain-action <diagnosis.json> <plan.json> [--model ID]"); return 2; }
    using var dd = JsonDocument.Parse(File.ReadAllText(args[1]));
    using var pd = JsonDocument.Parse(File.ReadAllText(args[2]));
    var pr = pd.RootElement;
    static string? S(JsonElement o, string n) => o.TryGetProperty(n, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
    string checkId = S(pr, "check_id") ?? "";
    string label = S(pr, "automation") ?? "";
    if (dd.RootElement.TryGetProperty("plan", out var pl) && pl.TryGetProperty("steps", out var sts))
        foreach (var st in sts.EnumerateArray())
            if (S(st, "check_id") == checkId && st.TryGetProperty("action", out var ac)) { label = S(ac, "label") ?? label; break; }
    var changes = pr.TryGetProperty("changes", out var ch) && ch.ValueKind == JsonValueKind.Array ? ch.EnumerateArray().Select(x => x.GetString() ?? "").ToList() : new List<string>();
    int level = pr.TryGetProperty("required_level", out var lv) && lv.ValueKind == JsonValueKind.Number ? lv.GetInt32() : 0;
    string text = ActionExplanation.UserText(dd.RootElement, label, S(pr, "automation") ?? "", level, changes, S(pr, "restore_hint"), S(pr, "risk_verdict"), S(pr, "risk_note"));
    string m = Arg("--model", "claude-haiku-5-5");
    if (Array.IndexOf(args, "--dry") >= 0) { Console.WriteLine(text); return 0; }
    var x = await ActionExplanation.ExplainAsync(Key(), m, text);
    Console.WriteLine($"상태 {x.Status} · 모델 {x.Model} · 입력 {x.InputTokens:N0} 출력 {x.OutputTokens:N0} 토큰 · {x.CostUsd:0.0000} 달러 {x.Detail}");
    if (x.Text is not null) Console.WriteLine(x.Text);
    if (Arg("--json", "") is { Length: > 0 } jp)
        File.WriteAllText(jp, JsonSerializer.Serialize(new { x.Status, x.Model, x.InputTokens, x.OutputTokens, x.CostUsd, x.Text, version = ActionExplanation.Version, sent = text },
            new JsonSerializerOptions { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }));
    return x.Status is "ok" or "truncated" ? 0 : 1;
}

// ce-ai known-fix <스냅샷> [--engine-json 파일] [--note "무엇을 하던 중이었는지"] [--model ID] [--json 파일] [--dry] (2026-12-06):
// AI 창의 [알려진 해결책 찾기]와 같은 글 · 같은 호출(KnownFixLookup — eval/web_fix.py W2). 웹 검색을 쓴다(검색 1번 0.01달러 + 토큰).
if (args[0] == "known-fix")
{
    if (args.Length < 2 || !File.Exists(args[1])) { Console.Error.WriteLine("usage: ce-ai known-fix <engine-snapshot.json> [--engine-json f] [--note \"...\"] [--model ID] [--json f] [--dry]"); return 2; }
    using var kd = JsonDocument.Parse(File.ReadAllText(args[1]));
    string kej = Arg("--engine-json", "");
    using var kdiag = kej.Length > 0 && File.Exists(kej) ? JsonDocument.Parse(File.ReadAllText(kej)) : null;
    if (AiPrompt.Input == "A4" && kdiag is null) Console.Error.WriteLine("참고: --engine-json 이 없어 엔진의 진단 없이 묶습니다(화면은 엔진의 진단을 같이 보냅니다).");
    string kbase = EvidenceBundle.UserMessage(EvidenceBundle.ForProduct(kd.RootElement, kdiag?.RootElement).Text);
    string ktext = KnownFixLookup.UserText(kbase, kd.RootElement, Arg("--note", ""));
    string km = Arg("--model", "claude-haiku-5-5");
    if (Array.IndexOf(args, "--dry") >= 0) { Console.WriteLine(ktext[kbase.Length..]); Console.WriteLine($"(앞의 진단용 글 {kbase.Length:N0}자는 줄였습니다 · 판 {KnownFixLookup.Version})"); return 0; }
    var k = await KnownFixLookup.LookupAsync(Key(), km, ktext);
    Console.WriteLine($"상태 {k.Status} · 모델 {k.Model} · 검색 {k.Searches}번 · 입력 {k.InputTokens:N0} 출력 {k.OutputTokens:N0} 토큰 · {k.CostUsd:0.0000} 달러 {k.Detail}");
    if (k.Status != "ok") { Console.WriteLine(KnownFixLookup.StatusText(k.Status)); return 1; }
    Console.WriteLine(k.Found ? $"고친 판: {k.FixedIn} ({k.Program}, 설치된 판 {k.InstalledVersion ?? "모름"}, 확신 {k.Confidence})" : $"고친 판을 확인하지 못했습니다 ({k.Program}, 설치된 판 {k.InstalledVersion ?? "모름"}, 확신 {k.Confidence})");
    Console.WriteLine(k.HowToFix);
    foreach (var q in k.Queries) Console.WriteLine("검색어: " + q);
    foreach (var f in k.Fetched ?? []) Console.WriteLine("읽은 페이지: " + f);
    foreach (var s in k.Sources) Console.WriteLine("출처: " + s);
    if (Arg("--json", "") is { Length: > 0 } kjp)
        File.WriteAllText(kjp, JsonSerializer.Serialize(new { result = k, version = KnownFixLookup.Version, sent_tail = ktext[kbase.Length..] },
            new JsonSerializerOptions { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }));
    return 0;
}

if (args.Length < 2 || !File.Exists(args[1])) { Console.Error.WriteLine("스냅샷 파일을 찾을 수 없습니다."); return 2; }
using var doc = JsonDocument.Parse(File.ReadAllText(args[1]));
// 2026-12-04: 제품은 엔진의 진단을 같이 보낸다(방법 A4). --engine-json <crash_engine diagnose --json 의 출력> 을 주면 화면과 같은 글이 된다.
string engineJson = Arg("--engine-json", "");
using var diag = engineJson.Length > 0 && File.Exists(engineJson) ? JsonDocument.Parse(File.ReadAllText(engineJson)) : null;
if (AiPrompt.Input == "A4" && diag is null) Console.Error.WriteLine("참고: --engine-json 이 없어 엔진의 진단 없이 묶습니다(화면은 엔진의 진단을 같이 보냅니다).");
var bundle = EvidenceBundle.ForProduct(doc.RootElement, diag?.RootElement);
string user = EvidenceBundle.UserMessage(bundle.Text);
string model = Arg("--model", "claude-haiku-5-5");
// 2026-12-04: --raw — 원본(스냅샷 옆의 events.json · snapshot.json)도 값을 빼지 않고 짧게 적어 붙인다. 되돌려 같지 않으면 붙이지 않는다.
if (Array.IndexOf(args, "--raw") >= 0)
{
    var raw = RawCompact.FromDumpFolder(Path.GetDirectoryName(Path.GetFullPath(args[1]))!);
    if (!raw.Lossless) { Console.Error.WriteLine("원본은 붙이지 않습니다: " + raw.Note); return 1; }
    user += RawCompact.UserSection(raw.Text);
    Console.Error.WriteLine($"원본 {raw.RawChars:N0}자 → 짧게 {raw.Text.Length:N0}자 (되돌려 확인함)");
}

switch (args[0])
{
    case "bundle":
        Console.WriteLine(user);
        return 0;
    case "count":
    {
        var (status, tokens, detail) = await ClaudeDiagnosis.CountAsync(Key(), model, user);
        if (status != "ok") { Console.Error.WriteLine($"{status}: {ClaudeDiagnosis.StatusText(status)} {detail}"); return 1; }
        var size = InputSize.Assess(model, tokens, measured: true);
        Console.WriteLine($"모델 {model} · 증거 항목 {bundle.Ids.Count}개 · {size.Text} (지시문 {AiPrompt.PromptVersion}, 묶음 {AiPrompt.BundleVersion}) [{size.Status}]");
        return size.Status == "too_large" ? 3 : 0;
    }
    case "ask":
    {
        // 2026-12-05(정태웅: "넣고 기본으로 키기"): 원본 파일이 있으면 AI 가 원본의 조각을 도구로 골라 읽을 수 있다(방법 P3). --no-agent 면 한 번만 묻는다.
        // --raw(원본 전체를 붙임)와는 같이 쓰지 않는다 — 원본을 이미 다 보냈다.
        var tools = Array.IndexOf(args, "--no-agent") < 0 && Array.IndexOf(args, "--raw") < 0 ? RawTools.FromDumpFolder(Path.GetDirectoryName(Path.GetFullPath(args[1]))!) : null;
        var r = tools is null
            ? await ClaudeDiagnosis.RunAsync(Key(), model, user)
            : await ClaudeDiagnosis.RunAgentAsync(Key(), model, user, tools, progress: new Progress<string>(s => Console.Error.WriteLine(s)));
        Console.WriteLine($"상태 {r.Status} · 모델 {r.Model} · 입력 {r.InputTokens:N0} 출력 {r.OutputTokens:N0} 토큰 · {r.CostUsd:0.0000} 달러 · {(tools is null ? "시도" : "요청")} {r.Attempts}회 {r.Detail}");
        if (r.Reads is { } reads)
            Console.WriteLine(reads.Count == 0 ? "원본: 더 읽지 않음(정리한 자료로 답함)" : $"원본에서 더 읽은 것 {reads.Count}번 · {reads.Sum(x => x.Chars):N0}자: " + string.Join(" / ", reads.Select(x => x.What)));
        if (r.Answer is null) { Console.Error.WriteLine(ClaudeDiagnosis.StatusText(r.Status)); return 1; }
        Console.WriteLine($"판정: {r.Answer.VerdictText}");
        foreach (var (c, i) in r.Answer.Candidates.Select((c, i) => (c, i)))
            Console.WriteLine($"  후보 {i + 1}. {c.Name} ({c.Kind}, 확신 {c.Confidence}) 근거 [{string.Join(",", c.EvidenceIds)}]\n         {c.Reason}");
        foreach (var (a, i) in r.Answer.Actions.Select((a, i) => (a, i)))
        {
            Console.WriteLine($"  조치 {i + 1}. [{a.Level}] {a.Action} — 대상: {a.Target}\n         {a.Why}");
            foreach (var f in r.Findings.Where(f => f.ActionIndex == i)) Console.WriteLine($"         ⚠ 권고 검사({f.Flag}): {f.Why}");
        }
        Console.WriteLine($"설명: {r.Answer.Explanation}");
        int bad = r.Answer.Candidates.SelectMany(c => c.EvidenceIds).Count(id => !bundle.Ids.Contains(id) && !(r.Reads is not null && id.StartsWith("raw", StringComparison.Ordinal)));
        Console.WriteLine($"인용한 근거 번호 중 실제로 보낸 항목에 없는 것: {bad}개");
        if (Arg("--json", "") is { Length: > 0 } outPath)
            File.WriteAllText(outPath, JsonSerializer.Serialize(new { r.Status, r.Model, r.InputTokens, r.OutputTokens, r.CostUsd, r.Attempts, answer = r.Answer, findings = r.Findings.Select(f => new { f.ActionIndex, flag = f.Flag.ToString(), f.Why }),
                                                                    reads = r.Reads?.Select(x => new { x.Tool, input = x.InputJson, x.Chars, x.What }) },
                new JsonSerializerOptions { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }));
        return 0;
    }
    default:
        Console.Error.WriteLine("알 수 없는 명령입니다.");
        return 2;
}
