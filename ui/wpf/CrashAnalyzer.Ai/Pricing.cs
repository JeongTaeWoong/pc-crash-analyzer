namespace CrashAnalyzer.Ai;

/// <summary>
/// 요금 계산(백만 토큰당 달러). 표는 평가 실험의 것(eval/pricing.py, 2026-11-03 기준)과 같다 — 실제 청구는 Anthropic
/// Console 이 기준이고, 여기 값은 사용자에게 "대략 얼마"를 미리 알리기 위한 것이다.
/// 2026-12-04: 모델이 한 번에 받는 입력의 한도(ContextTokens)와 Haiku 5.5 의 긴 요청 요금(10만 토큰 초과 — 입력 0.50 · 출력 2.50)을 더했다.
/// </summary>
public static class Pricing
{
    public sealed record ModelInfo(string Id, string Label, double InPerMillion, double OutPerMillion, string Note,
                                   long ContextTokens = 1_000_000, long LongOver = 0, double LongInPerMillion = 0, double LongOutPerMillion = 0);

    public static readonly IReadOnlyList<ModelInfo> Models =
    [
        // Note 의 금액은 시험용 66건(12/4, 제품의 방법 A4)에서 잰 답 1개의 요금
        new("claude-haiku-5-5", "Haiku 5.5 (빠르고 저렴)", 0.10, 0.50, "시험에서 잰 값: 진단 1회 약 0.002달러",
            LongOver: 100_000, LongInPerMillion: 0.50, LongOutPerMillion: 2.50),
        new("claude-sonnet-5-5", "Sonnet 5.5 (더 꼼꼼)", 2.00, 10.00, "시험에서 잰 값: 진단 1회 약 0.035달러"),
        new("claude-opus-5-5", "Opus 5.5 (가장 꼼꼼, 비쌈)", 4.00, 20.00, "시험에서 잰 값: 진단 1회 약 0.073달러"),
    ];

    public static ModelInfo Of(string modelId) => Models.FirstOrDefault(m => m.Id == modelId) ?? Models[0];

    /// <summary>요청 하나의 요금. 긴 요청 요금이 있는 모델은 입력이 그 선을 넘으면 입력 · 출력 모두 그 요금.</summary>
    public static double CostUsd(string modelId, long inputTokens, long outputTokens)
    {
        var m = Of(modelId);
        bool longRate = m.LongOver > 0 && inputTokens > m.LongOver;
        double rin = longRate ? m.LongInPerMillion : m.InPerMillion, rout = longRate ? m.LongOutPerMillion : m.OutPerMillion;
        return (inputTokens * rin + outputTokens * rout) / 1_000_000.0;
    }

    /// <summary>보내기 전 어림: 답은 평가에서 1,100~3,250 토큰이었다(422개). 가운데쯤인 2,000 으로 잡는다.</summary>
    public static double EstimateUsd(string modelId, long inputTokens) => CostUsd(modelId, inputTokens, 2000);
}

/// <summary>
/// 보내기 전 크기 재기 (2026-12-04, 정태웅 "보내기 전 크기 재기 + 무손실 표기"). 요청이 모델의 입력 한도를 넘으면 보내지 않고,
/// 긴 요청 요금 구간이면 그렇다고 알린다. 토큰 수는 무료 토큰 세기(키가 있을 때)로 재고, 키가 없으면 글자 수로 어림한다.
/// </summary>
public static class InputSize
{
    /// <summary>어림의 글자/토큰. 잰 값은 덤프 원본 1.75 · 짧게 적은 원본 1.54~1.57 · 증거 묶음 약 1.8 — 한도 검사라 작은 쪽(토큰을 많게)으로 잡는다.</summary>
    public const double CharsPerToken = 1.5;

    public sealed record Assessment(string Status, long Tokens, bool Measured, double EstimatedUsd, string Text);   // Status: ok | long_rate | too_large

    public static long Estimate(string text) => (long)Math.Ceiling(text.Length / CharsPerToken);

    public static Assessment Assess(string model, long tokens, bool measured)
    {
        var m = Pricing.Of(model);
        double usd = Pricing.EstimateUsd(model, tokens);
        string size = measured ? $"입력 {tokens:N0} 토큰" : $"입력 약 {tokens:N0} 토큰(글자 수로 어림 — 키를 등록하면 정확히 셉니다)";
        if (tokens + ClaudeDiagnosis.MaxTokens > m.ContextTokens)
            return new("too_large", tokens, measured, usd, $"{size} — {m.Label} 가 한 번에 받는 {m.ContextTokens:N0} 토큰을 넘어 보낼 수 없습니다.");
        if (m.LongOver > 0 && tokens > m.LongOver)
            return new("long_rate", tokens, measured, usd,
                $"{size} · 예상 요금 약 {usd:0.000} 달러 — {m.LongOver:N0} 토큰이 넘어 이 모델은 {m.LongInPerMillion / m.InPerMillion:0}배 요금 구간입니다.");
        return new("ok", tokens, measured, usd, $"{size} · 예상 요금 약 {usd:0.000} 달러");
    }
}
