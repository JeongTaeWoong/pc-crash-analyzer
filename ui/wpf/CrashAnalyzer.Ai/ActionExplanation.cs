using System.Reflection;
using System.Text;
using System.Text.Json;
using Anthropic;
using Anthropic.Models.Messages;

namespace CrashAnalyzer.Ai;

/// <summary>승인 창의 AI 설명 한 번. Status 가 "ok" 가 아니면 Text 는 없다.</summary>
public sealed record ActionExplainResult(string Status, string? Text, string Model, long InputTokens, long OutputTokens, double CostUsd, string? Detail = null);

/// <summary>
/// 수준 3 조치의 승인 창에 붙이는 AI 설명 (2026-12-05, 정태웅: "설명을 붙이고, 가능함을 보이는게 중요" — CLAUDE.md 원칙 3 의 "Lv3 — Agent, 명시적 승인").
/// 진단과 같은 규칙: 사용자의 키로 한 번 묻고, 보내는 것은 아래 UserText 가 만든 글과 고정 지시문(Resources/action-explain-prompt.txt)뿐이다 —
/// 증상 · 엔진의 1~3순위 후보(이름 · 몫 · 근거 두 줄) · 실행기가 할 일(단계 · 바꾸는 것 · 되돌리기 · 위험 판정 · 주의). 기록의 원본 · 파일 내용은 보내지 않는다.
/// AI 는 설명만 한다. 실행 여부는 사용자의 승인이 정하고, 실행은 실행기가 한다(AI 는 실행기를 부를 수 없다). 설명을 받지 못해도 승인 창은 그대로 쓸 수 있다.
/// </summary>
public static class ActionExplanation
{
    public const string Version = "x1-2026-12-05";
    public const int MaxTokens = 2500;   // 800 은 모델이 생각하는 데 다 써서 글이 빈 적이 있다(12/5)
    public static string System { get; } = Read("action-explain-prompt.txt");

    public static string UserText(JsonElement diagnosis, string stepLabel, string automation, int level, IReadOnlyList<string> changes,
                                  string? restoreHint, string? riskVerdict, string? riskNote)
    {
        var sb = new StringBuilder();
        string symptom = Str(diagnosis, "symptom") ?? "(모름)";
        string target = Str(diagnosis, "target_process") ?? "";
        sb.AppendLine($"증상: {symptom}" + (target.Length > 0 ? $" · 대상 프로그램 {target}" : ""));
        if (diagnosis.TryGetProperty("layer", out var layer) && Str(layer, "top") is { } top) sb.AppendLine($"엔진이 본 층: {top}");
        sb.AppendLine("엔진의 원인 후보:");
        if (diagnosis.TryGetProperty("candidates", out var cs) && cs.ValueKind == JsonValueKind.Array)
        {
            int i = 0;
            foreach (var c in cs.EnumerateArray())
            {
                if (++i > 3) break;
                double p = c.TryGetProperty("probability", out var pv) && pv.ValueKind == JsonValueKind.Number ? pv.GetDouble() : 0;
                sb.AppendLine($"{i}. {Str(c, "label")} — 몫 {p * 100:0}%");
                if (c.TryGetProperty("evidence", out var ev) && ev.ValueKind == JsonValueKind.Array)
                    foreach (var e in ev.EnumerateArray().Take(2))
                        if (Str(e, "detail") is { } d) sb.AppendLine($"   근거: {d}");
            }
        }
        if (diagnosis.TryGetProperty("weak_evidence", out var w) && w.ValueKind == JsonValueKind.True) sb.AppendLine("엔진의 표시: 근거가 약한 진단");
        sb.AppendLine();
        sb.AppendLine($"승인하려는 조치(수준 {level}): {stepLabel}");
        sb.AppendLine($"실행기 동작: {automation}");
        foreach (var c in changes) sb.AppendLine($"실행하면: {c}");
        if (!string.IsNullOrEmpty(restoreHint)) sb.AppendLine($"되돌리기: {restoreHint}");
        sb.AppendLine($"실행기의 위험 판정: {riskVerdict ?? "(없음)"}");
        if (!string.IsNullOrEmpty(riskNote)) sb.AppendLine($"주의: {riskNote}");
        sb.AppendLine("실행기는 실행 전에 원복 지점을 남기고, 실행 뒤 나빠졌는지 확인해 나빠졌으면 스스로 되돌린다.");
        return sb.ToString();
    }

    public static async Task<ActionExplainResult> ExplainAsync(string? apiKey, string model, string userText, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(apiKey)) return new("no_key", null, model, 0, 0, 0);
        try
        {
            AnthropicClient client = new() { ApiKey = apiKey };
            var msg = await client.Messages.Create(new MessageCreateParams
            {
                Model = model,
                MaxTokens = MaxTokens,
                System = System,
                Messages = [new UserMessageParam { Content = userText }],
            }, ct);
            long inTok = msg.Usage.InputTokens, outTok = msg.Usage.OutputTokens;
            double cost = Pricing.CostUsd(model, inTok, outTok);
            string stop = msg.StopReason?.ToString() ?? "";
            if (stop.Contains("refusal", StringComparison.OrdinalIgnoreCase)) return new("refused", null, model, inTok, outTok, cost);
            string text = string.Join("\n", msg.Content.Select(b => b.Value).OfType<TextBlock>().Select(t => t.Text)).Trim();
            if (text.Length == 0) return new("no_answer", null, model, inTok, outTok, cost);
            bool cut = stop.Contains("max_tokens", StringComparison.OrdinalIgnoreCase) || stop.Contains("MaxTokens", StringComparison.OrdinalIgnoreCase);
            return new(cut ? "truncated" : "ok", text, model, inTok, outTok, cost);
        }
        catch (Exception e)
        {
            var (status, detail) = ClaudeDiagnosis.ClassifyError(e);
            return new(status, null, model, 0, 0, 0, detail);
        }
    }

    private static string? Str(JsonElement o, string name) => o.ValueKind == JsonValueKind.Object && o.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    private static string Read(string name)
    {
        var asm = Assembly.GetExecutingAssembly();
        string res = asm.GetManifestResourceNames().Single(n => n.EndsWith("." + name, StringComparison.Ordinal));
        using var s = asm.GetManifestResourceStream(res)!;
        using var r = new StreamReader(s, Encoding.UTF8);
        return r.ReadToEnd().ReplaceLineEndings("\n");   // AiPrompt.Read 와 같게 — 줄 끝은 꺼내는 방식에 상관없이 LF
    }
}
