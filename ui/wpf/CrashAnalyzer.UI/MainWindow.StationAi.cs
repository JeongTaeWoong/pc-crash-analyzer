// 반복 시연의 AI 단계 (2026-12-09 정태웅: "A 발표전 마무리" — 성능 강화 · AI 의 웹 · API 를 쓰는 작업을 테스트컴에서 보이게).
// 엔진이 진단한 뒤(③) 두 가지를 실제로 부르고, 무엇을 보냈고 · 무엇을 찾았고 · 무엇을 답했는지를 추적 화면에 그대로 적는다:
//   ⓐ AI 진단 — 제품 [AI 설명]의 A4 경로와 같은 호출(ClaudeDiagnosis.RunAsync, 입력 A4 = 수집기 요약 + 엔진의 진단, 지시문 p7). 엔진의 1순위와 같은지 적는다.
//      제품 창의 기본은 원본을 골라 읽는 P3 r2(RunAgentAsync)다 — 스테이션은 바퀴 시간 때문에 A4 만 쓴다(2026-12-09 점검 4.3 에서 바로잡음).
//   ⓑ 고친 판 찾기 — 제품의 [알려진 해결책 찾기]와 같은 호출(KnownFixLookup, 판 w3 = 웹 검색 + 찾은 페이지 직접 읽기). Godot(꺼짐)에서만.
// 키는 등록한 것(KeyStore — AI 설정), 없으면 개발용 환경 변수 ANTHROPIC_API_KEY. 둘 다 없거나 인터넷이 없으면 "건너뜀"으로 적고 바퀴는 그대로 간다.
// AI 의 답은 조치를 바꾸지 않는다 — 조치는 엔진의 계획대로, 사용자가 시작할 때 고른 수준 안에서 실행기가 한다(AI 는 설명과 근거를 더할 뿐).
using System.IO;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using CrashAnalyzer.Ai;
using CrashAnalyzer.UI.Services;

namespace CrashAnalyzer.UI;

public partial class MainWindow
{
    private double _stationAiUsd;         // 이 스테이션이 AI 에 쓴 돈(바퀴를 다 더한 것)
    internal static bool StationAiOff;    // --no-ai

    /// <summary>모델: 환경 변수 CE_STATION_AI_MODEL(개발용), 없으면 Haiku 5.5 — 12/9 개발용 측정에서 고친 판 찾기 W3 를 가장 싸게 맞힌 모델.</summary>
    private static string StationAiModel => Environment.GetEnvironmentVariable("CE_STATION_AI_MODEL") is { Length: > 0 } m ? m : "claude-haiku-5-5";

    /// <summary>
    /// Godot 바퀴에서 사용자가 적는 한 줄을 시연이 대신 적는다 — 사용자가 아는 것만(방금 한 일: 그림 파일을 새로 넣고 프로젝트를 열었다). 원인은 적지 않는다.
    /// 개발용 측정(eval/web_fix.py W2 · W3)의 Godot 사례에 쓴 한 줄과 같은 뜻이다. 이 한 줄이 없으면(W3n) 7개 버그 모두 고친 판을 찾지 못했다(12/9).
    /// 추적 화면에 "시연이 대신 적음"으로 보인다.
    /// </summary>
    private const string GodotUserNote = "Godot 에서 프로젝트를 열자 에셋을 가져오는 중에 창이 그냥 꺼졌어요. 이번에 icon.svg 그림을 새로 넣었어요";

    private static string? StationKey() => KeyStore.Load() ?? Environment.GetEnvironmentVariable("ANTHROPIC_API_KEY");

    /// <summary>③ 엔진의 진단 뒤에 AI 단계. 끝까지 갔으면 true, 그사이 사용자가 멈췄으면 false.</summary>
    private Task<bool> StationAiAsync(bool godot) =>
        godot ? StationAiAsync(GodotUserNote, "Godot " + DemoFaults.FixedVersion) : StationAiAsync(null, null);

    /// <summary>
    /// ③ 엔진의 진단 뒤에 AI 단계. note 가 있으면(꺼진 실제 프로그램 — Godot · Blender · Notepad++ · Python) 이어서 고친 판 찾기도 한다.
    /// fixedLabel = 시연이 올릴 판(예: "Blender 5.1.1"). 끝까지 갔으면 true, 그사이 사용자가 멈췄으면 false.
    /// </summary>
    private async Task<bool> StationAiAsync(string? note, string? fixedLabel)
    {
        bool godot = note is not null;
        if (!_loopStation || _sourcePath is not { } snap || !File.Exists(snap)) return _autoPlay;
        TraceNow(AiCard);
        if (StationAiOff) { T(AiCard, "AI", "AI 단계 꺼짐(--no-ai) — 엔진의 진단만으로 갑니다", "dim"); return _autoPlay; }
        string? key = StationKey();
        if (string.IsNullOrWhiteSpace(key))
        {
            T(AiCard, "AI", "건너뜀 — 이 PC 에 등록된 API 키가 없어요([AI 설정]에서 등록하면 여기에 AI 의 진단과 웹 검색이 나와요)", "dim");
            LoopNote($"round {_loopRound} ai skipped: no key");
            return _autoPlay;
        }
        string model = StationAiModel;
        string baseText;
        note ??= "";
        JsonElement snapRoot;
        string? engineName = CandidatesNow() is { Count: > 0 } c0 ? CandidateName(Str(c0[0]?["id"])) : null;
        try
        {
            using var doc = JsonDocument.Parse(await File.ReadAllTextAsync(snap));
            snapRoot = doc.RootElement.Clone();
            using var diag = await Task.Run(() => AiWindow.EngineDiagnosis(snap, out _));
            baseText = EvidenceBundle.UserMessage(EvidenceBundle.ForProduct(snapRoot, diag?.RootElement).Text);
        }
        catch (Exception ex)
        {
            T(AiCard, "AI", "건너뜀 — 보낼 글을 만들지 못했어요: " + ex.Message, "dim");
            return _autoPlay;
        }

        _traceAi = true;
        try
        {
            // ⓐ AI 진단
            ShowAutoBanner($"③+ AI 진단 — 같은 기록과 엔진의 진단을 Claude({Pricing.Of(model).Label})에 보내 다시 보게 합니다",
                           "보내는 것은 수집기의 요약과 엔진의 진단뿐이에요(원본 덤프 · 파일 내용 · 키 입력은 보내지 않아요). AI 는 엔진도 틀릴 수 있다고 듣고 기록과 맞춰 봐요.");
            T(AiCard, "AI", $"보냄: 수집기 요약 + 엔진의 진단({baseText.Length:N0}자) → {Pricing.Of(model).Label}", "raw");
            AiResult r;
            using (var cts = new CancellationTokenSource(TimeSpan.FromSeconds(120)))
            {
                try { r = await ClaudeDiagnosis.RunAsync(key, model, baseText, cts.Token); }
                catch (OperationCanceledException) { r = new AiResult("network", null, [], model, 0, 0, 0, 0, "120초 안에 답이 없음"); }
            }
            _stationAiUsd += r.CostUsd;
            _roundAiUsd += r.CostUsd;
            LoopNote($"round {_loopRound} ai diagnosis status={r.Status} model={model} in={r.InputTokens} out={r.OutputTokens} usd={r.CostUsd:0.0000} top=\"{r.Answer?.Candidates.FirstOrDefault()?.Name}\"");
            if (!_autoPlay) return false;
            if (r.Status == "ok" && r.Answer is { } a && a.Candidates.Count > 0)
            {
                var top = a.Candidates[0];
                T(AiCard, "AI", $"1순위 {top.Name} (확신 {top.Confidence}) — {top.Reason}", "head");
                if (engineName is not null)
                {
                    bool same = Same(engineName, top.Name);
                    T(AiCard, "비교", same ? "엔진의 1순위와 같아요" : $"엔진의 1순위({ShortName(engineName)})와 달라요 — 조치는 엔진의 계획대로 하고, 두 판단을 다 보여요", same ? "good" : "bad");
                    _sumAi = $"1순위 {ShortName(top.Name)} — 엔진과 {(same ? "같음" : "다름")}";
                }
                AddAutoLog($"AI 진단: 1순위 {ShortName(top.Name)} ({r.CostUsd:0.000}달러)");
            }
            else
            {
                T(AiCard, "AI", "AI 진단을 받지 못했어요 — " + ClaudeDiagnosis.StatusText(r.Status) + (r.Detail is { Length: > 0 } d ? $" ({d})" : ""), "dim");
                _sumAi = "받지 못함(" + r.Status + ")";
            }
            TraceSummary();
            if (!await AutoWait(AutoStepMs)) return false;
            if (!godot) { _loopStage = Math.Max(_loopStage, 4); return _autoPlay; }

            // ⓑ 고친 판 찾기 (웹 검색 + 찾은 페이지 읽기)
            ShowAutoBanner("③+ 웹에서 근거 찾기 — AI 가 이 꺼짐이 알려진 버그인지, 어느 판에서 고쳐졌는지 찾습니다",
                           "검색어에는 프로그램 이름 · 판 · 오류 모양만 넣어요(사용자 이름 · 폴더는 넣지 않아요). 찾은 이슈 · 변경 기록은 직접 열어 읽고 고친 판을 확인해요.");
            T(AiCard, "사용자", $"\"{note}\" (사용자가 적는 한 줄 — 시연이 대신 적음: 사용자가 아는 것만, 원인은 적지 않음)", "dim");
            KnownFixResult k;
            using (var cts = new CancellationTokenSource(TimeSpan.FromSeconds(180)))
            {
                try { k = await KnownFixLookup.LookupAsync(key, model, KnownFixLookup.UserText(baseText, snapRoot, note), cts.Token); }
                catch (OperationCanceledException) { k = new KnownFixResult("network", false, null, null, null, [], null, null, [], 0, model, 0, 0, 0, "180초 안에 답이 없음"); }
            }
            _stationAiUsd += k.CostUsd;
            _roundAiUsd += k.CostUsd;
            LoopNote($"round {_loopRound} known-fix status={k.Status} found={k.Found} fixed_in=\"{k.FixedIn}\" searches={k.Searches} fetched={k.Fetched?.Count ?? 0} usd={k.CostUsd:0.0000} sources=[{string.Join(" ", k.Sources)}]");
            if (!_autoPlay) return false;
            foreach (string q in k.Queries) T(AiCard, "검색", q, "raw");
            foreach (string u in k.Fetched ?? []) T(AiCard, "읽음", ShortUrl(u), "raw");
            if (k.Status != "ok")
            {
                T(AiCard, "웹", "고친 판 찾기를 끝내지 못했어요 — " + KnownFixLookup.StatusText(k.Status) + (k.Detail is { Length: > 0 } kd ? $" ({kd})" : ""), "dim");
                _sumWeb = "받지 못함(" + k.Status + ")";
            }
            else if (k.Found)
            {
                T(AiCard, "웹", $"알려진 버그 — 고친 판 {k.FixedIn} (확신 {k.Confidence})" + (k.Sources.Count > 0 ? $" · 출처 {ShortUrl(k.Sources[0])}" : ""), "good");
                // 2026-12-09 점검(review 4.3): 전에는 AI 가 찾은 판과 상관없이 "고친 것이 들어 있는 {시연 판}" 이라고 적었다 — 찾은 판과 시연 묶음의 판을 맞춰 보고 다르면 다르다고 적는다
                string fixedVer = fixedLabel?.Split(' ').LastOrDefault() ?? "";
                // "4.5" · "v4.5" · "Godot 4.5-stable" 은 같은 판으로, "4.5.1" · "4.5-dev3" · "4.5-rc1" · "4.6" 은 다른 판으로 본다
                bool sameVer = fixedVer.Length > 0 && (k.FixedIn ?? "").Split(' ', ',', '(', ')', '/')
                    .Select(t => t.Trim().TrimStart('v', 'V'))
                    .Any(t => t == fixedVer || t == fixedVer + "-stable");
                if (sameVer)
                    T(AiCard, "판단", $"AI 가 찾은 고친 판이 시연 묶음에 미리 받아 둔 {fixedLabel} 와 같아요 → 그 판으로 올려 다시 해 봅니다", "head");
                else
                    T(AiCard, "판단", $"AI 가 찾은 판({k.FixedIn})과 시연 묶음에 미리 받아 둔 판({fixedLabel})이 달라요 — 엔진의 점검(새 판으로 올려 재현)대로 {fixedLabel} 로 올리고 결과로 확인해요", "head");
                _sumWeb = $"고친 판 {k.FixedIn}" + (k.Sources.Count > 0 ? $" ({ShortUrl(k.Sources[0])})" : "");
                AddAutoLog($"웹: 고친 판 {k.FixedIn} ({k.Searches}번 검색 · {k.Fetched?.Count ?? 0}쪽 읽음)");
            }
            else
            {
                T(AiCard, "웹", "고친 판을 확인하지 못했어요(판 번호를 지어내지 않아요)" + (k.Sources.Count > 0 ? $" · 비슷한 이슈 {ShortUrl(k.Sources[0])}" : ""), "dim");
                T(AiCard, "판단", "엔진의 첫 점검대로 새 판으로 올려 다시 해 봅니다 — 결과로 확인해요", "head");
                _sumWeb = "고친 판 확인 못 함";
            }
            T(AiCard, "요금", $"이번 바퀴 AI {_roundAiUsd:0.000} 달러(검색 {k.Searches}번 · 페이지 {k.Fetched?.Count ?? 0}쪽)", "dim");
            TraceSummary();
            return await AutoWait(AutoStepMs + 1500);
        }
        finally
        {
            _traceAi = false;
            _loopStage = Math.Max(_loopStage, 4);   // 이 뒤는 엔진의 계획대로 점검 · 조치 — ④ 칸에 적힌다
        }
    }

    /// <summary>화면에 보일 짧은 주소: https:// 와 www. 를 뗀다.</summary>
    private static string ShortUrl(string u) => u.Replace("https://", "").Replace("http://", "").Replace("www.", "").TrimEnd('/');

    /// <summary>엔진의 후보 이름과 AI 의 후보 이름이 같은 프로그램을 가리키는가(대소문자 · .exe · 괄호 설명 무시, 한쪽이 다른 쪽을 품으면 같다).</summary>
    private static bool Same(string engine, string ai)
    {
        static string N(string s)
        {
            int p = s.IndexOf(" (", StringComparison.Ordinal);
            if (p > 0) s = s[..p];
            return s.Replace(".exe", "", StringComparison.OrdinalIgnoreCase).Trim().ToLowerInvariant();
        }
        string a = N(engine), b = N(ai);
        return a.Length > 0 && b.Length > 0 && (a.Contains(b) || b.Contains(a));
    }
}
