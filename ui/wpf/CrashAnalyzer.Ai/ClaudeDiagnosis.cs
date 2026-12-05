using System.Text.Json;
using Anthropic;
using Anthropic.Exceptions;
using Anthropic.Models.Messages;

namespace CrashAnalyzer.Ai;

/// <summary>한 번의 AI 진단 결과. Status 가 "ok" 가 아니면 Answer 는 없다 — 틀린 답이 아니라 "받지 못한 답"이다.</summary>
public sealed record AiResult(
    string Status,                 // ok | no_key | bad_key | refused | truncated | unparseable | rate_limited | network | api_error | too_large | no_answer
    AiAnswer? Answer,
    IReadOnlyList<AdviceCheck.Finding> Findings,
    string Model,
    long InputTokens,
    long OutputTokens,
    double CostUsd,
    int Attempts,
    string? Detail = null,
    IReadOnlyList<AiRead>? Reads = null);    // 원본을 골라 읽은 것(방법 P3) — 읽지 않았으면 빈 목록, 도구 없이 물었으면 null

/// <summary>AI 가 원본에서 읽은 한 번: 도구 · 모델이 준 입력 · 돌려준 글자 수 · 화면에 보일 말. Result = 보낸 글 그대로(기록용).</summary>
public sealed record AiRead(string Tool, string InputJson, int Chars, string What, string Result);

/// <summary>
/// 사용자의 키로 Claude 에 한 번 묻는다. 평가 실험의 한 번 호출 방식(eval/run_single.py)과 같은 규칙:
///  - 보내는 것은 증거 묶음의 글과 고정된 지시문뿐이다. 원본 덤프, 파일 내용, 키 입력은 보내지 않는다.
///  - 답은 정해진 형식(JSON Schema)으로만 받는다.
///  - 길이 상한(4,000 토큰)에서 잘린 답은 한 번 다시 묻는다. 두 번째도 잘리면 "잘림"으로 돌려준다.
///  - 다른 모델로 바꿔 묻지 않는다. 거절은 거절로 돌려준다.
/// 키는 이 클래스 밖으로 나가지 않고, 예외 글에도 넣지 않는다.
/// </summary>
public static class ClaudeDiagnosis
{
    public const int MaxTokens = 4000;

    /// <summary>보내기 전 미리 보기용: 입력 토큰 수(무료 호출). 키가 맞는지도 이것으로 확인한다.</summary>
    public static async Task<(string Status, long InputTokens, string? Detail)> CountAsync(string? apiKey, string model, string userText, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(apiKey)) return ("no_key", 0, null);
        try
        {
            AnthropicClient client = new() { ApiKey = apiKey };
            var r = await client.Messages.CountTokens(new MessageCountTokensParams
            {
                Model = model,
                System = AiPrompt.System,
                Messages = [new UserMessageParam { Content = userText }],
            }, ct);
            return ("ok", r.InputTokens, null);
        }
        catch (Exception e) { var (status, detail) = Classify(e); return (status, 0, detail); }
    }

    public static async Task<AiResult> RunAsync(string? apiKey, string model, string userText, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(apiKey)) return Fail("no_key", model);
        // 보내기 전 크기 재기(2026-12-04): 모델이 받을 수 없는 크기면 요금이 드는 요청을 하지 않는다. 세기가 실패하면(연결 등) 요청이 같은 까닭으로 실패한다.
        var (countStatus, tokens, _) = await CountAsync(apiKey, model, userText, ct);
        if (countStatus == "ok" && InputSize.Assess(model, tokens, measured: true).Status == "too_large")
            return Fail("too_large", model, detail: $"{tokens:N0} tokens");
        AnthropicClient client = new() { ApiKey = apiKey };
        var request = new MessageCreateParams
        {
            Model = model,
            MaxTokens = MaxTokens,
            System = AiPrompt.System,
            Messages = [new UserMessageParam { Content = userText }],
            OutputConfig = new OutputConfig { Format = new JsonOutputFormat { Schema = AiPrompt.AnswerSchema() } },
        };

        long inTok = 0, outTok = 0;
        for (int attempt = 1; attempt <= 2; attempt++)
        {
            Message msg;
            try { msg = await client.Messages.Create(request, ct); }
            catch (Exception e) { var (status, detail) = Classify(e); return Fail(status, model, inTok, outTok, attempt, detail); }

            inTok += msg.Usage.InputTokens;
            outTok += msg.Usage.OutputTokens;
            string stop = msg.StopReason?.ToString() ?? "";
            if (stop.Contains("max_tokens", StringComparison.OrdinalIgnoreCase) || stop.Contains("MaxTokens", StringComparison.OrdinalIgnoreCase))
            {
                if (attempt == 1) continue;                       // 한 번 다시 묻는다
                return Fail("truncated", model, inTok, outTok, attempt);
            }
            if (stop.Contains("refusal", StringComparison.OrdinalIgnoreCase)) return Fail("refused", model, inTok, outTok, attempt);

            string? body = msg.Content.Select(b => b.Value).OfType<TextBlock>().Select(t => t.Text).FirstOrDefault();
            var answer = AiAnswer.Parse(body);
            if (answer is null) return Fail("unparseable", model, inTok, outTok, attempt);
            return new AiResult("ok", answer, AdviceCheck.Check(answer), model, inTok, outTok, Pricing.CostUsd(model, inTok, outTok), attempt);
        }
        return Fail("truncated", model, inTok, outTok, 2);
    }

    private static AiResult Fail(string status, string model, long inTok = 0, long outTok = 0, int attempts = 0, string? detail = null) =>
        new(status, null, [], model, inTok, outTok, Pricing.CostUsd(model, inTok, outTok), attempts, detail);

    // ================================================================ 방법 P3 — 원본을 도구로 골라 읽기 (2026-12-05)
    /// <summary>
    /// 정리한 자료(묶음 + 엔진의 진단)를 보내고, AI 가 모자라다고 보면 원본 기록의 조각을 도구로 청하게 한다. 평가 도구 eval/agent_raw.py 의 고리를
    /// 그대로 따른다 — 같은 지시문 끝 글(AiPrompt.AgentNote), 같은 도구 정의, 같은 한도(도구 8번 · 9만 자 · 12번 주고받기), 같은 안내 문장.
    /// 개발용 23건(Haiku): 범인 13/13 — 묶음 + 엔진의 진단만 보낼 때와 같고, 원본을 읽은 답은 23 중 10. 답 1개 약 0.004달러(docs/input-compaction.md 5절).
    ///  - 도구는 덤프 파일을 읽기만 한다(RawTools). 허용 목록 밖의 도구 이름에는 "알 수 없는 도구"만 돌려준다.
    ///  - 잘린 답은 다시 묻지 않는다(평가와 같게). 답 제출 도구로 낸 답만 받는다.
    ///  - 요금은 요청마다 그 요청의 입력 크기로 계산해 더한다(Haiku 의 10만 토큰 초과 요금은 요청 하나 기준).
    /// </summary>
    public static async Task<AiResult> RunAgentAsync(string? apiKey, string model, string userText, RawTools raw, CancellationToken ct = default, IProgress<string>? progress = null)
    {
        if (string.IsNullOrWhiteSpace(apiKey)) return Fail("no_key", model);
        var (countStatus, tokens, _) = await CountAsync(apiKey, model, userText, ct);
        if (countStatus == "ok" && InputSize.Assess(model, tokens, measured: true).Status == "too_large")
            return Fail("too_large", model, detail: $"{tokens:N0} tokens");
        AnthropicClient client = new() { ApiKey = apiKey };
        var lim = AiPrompt.AgentLimits;
        string system = AiPrompt.System + AiPrompt.AgentNote;
        var tools = AgentTools();
        var messages = new List<MessageParam> { new UserMessageParam { Content = userText } };
        var reads = new List<AiRead>();
        long inTok = 0, outTok = 0;
        double usd = 0;
        int turns = 0, servedChars = 0;
        bool nudged = false;
        AiAnswer? answer = null;
        bool submitted = false;

        AiResult Stop(string status, string? detail = null) => new(status, null, [], model, inTok, outTok, usd, turns, detail, reads);

        while (true)
        {
            Message msg;
            try
            {
                msg = await client.Messages.Create(new MessageCreateParams
                {
                    Model = model,
                    MaxTokens = lim.MaxTokens,
                    System = system,
                    Tools = tools,
                    Messages = messages,
                }, ct);
            }
            catch (Exception e) when (e is not OperationCanceledException || !ct.IsCancellationRequested)
            {
                var (status, detail) = Classify(e);
                return Stop(status, detail);
            }
            turns++;
            long tin = msg.Usage.InputTokens, tout = msg.Usage.OutputTokens;
            inTok += tin;
            outTok += tout;
            usd += Pricing.CostUsd(model, tin, tout);
            string stop = msg.StopReason?.ToString() ?? "";
            if (stop.Contains("refusal", StringComparison.OrdinalIgnoreCase)) return Stop("refused");
            if (stop.Contains("max_tokens", StringComparison.OrdinalIgnoreCase) || stop.Contains("MaxTokens", StringComparison.OrdinalIgnoreCase)) return Stop("truncated");

            var assistant = new List<ContentBlockParam>();
            var results = new List<ContentBlockParam>();
            bool anyTool = false;
            foreach (ContentBlock block in msg.Content)
            {
                if (block.TryPickText(out TextBlock? text))
                {
                    assistant.Add(new TextBlockParam { Text = text.Text });
                    continue;
                }
                if (!block.TryPickToolUse(out ToolUseBlock? tu)) continue;
                anyTool = true;
                assistant.Add(new ToolUseBlockParam { ID = tu.ID, Name = tu.Name, Input = tu.Input });
                string inputJson = JsonSerializer.Serialize(tu.Input);
                if (tu.Name == "submit_answer")
                {
                    answer = AiAnswer.Parse(inputJson);
                    submitted = true;
                    results.Add(new ToolResultBlockParam { ToolUseID = tu.ID, Content = "제출되었습니다." });
                    continue;
                }
                string output;
                if (reads.Count >= lim.MaxCalls) output = "한도: 원본을 읽는 도구는 8번까지입니다. 지금까지 읽은 것으로 submit_answer 를 호출하세요.";
                else if (servedChars >= lim.TotalChars) output = "한도: 이번 답에서 읽을 수 있는 원본의 양을 다 썼습니다. 지금까지 읽은 것으로 submit_answer 를 호출하세요.";
                else
                {
                    output = raw.Run(tu.Name, inputJson);
                    servedChars += RawCompact.CodePoints(output);
                }
                var read = new AiRead(tu.Name, inputJson, RawCompact.CodePoints(output), RawTools.Describe(tu.Name, inputJson), output);
                reads.Add(read);
                progress?.Report($"AI 가 원본을 읽는 중… ({reads.Count}) {read.What}");
                results.Add(new ToolResultBlockParam { ToolUseID = tu.ID, Content = output });
            }
            messages.Add(new AssistantMessageParam { Content = assistant });
            if (!anyTool)
            {
                if (nudged) return Stop("no_answer");
                nudged = true;
                messages.Add(new UserMessageParam { Content = "submit_answer 도구로 최종 답을 제출해 주세요." });
                continue;
            }
            if (submitted) break;
            messages.Add(new UserMessageParam { Content = results });
            if (turns >= lim.MaxTurns) return Stop("no_answer");
        }
        if (answer is null) return Stop("unparseable");
        return new AiResult("ok", answer, AdviceCheck.Check(answer), model, inTok, outTok, usd, turns, null, reads);
    }

    /// <summary>도구 정의(eval 에서 내보낸 agent-tools.json 그대로).</summary>
    private static List<ToolUnion> AgentTools()
    {
        using var doc = JsonDocument.Parse(AiPrompt.AgentToolsJson);
        var list = new List<ToolUnion>();
        foreach (var t in doc.RootElement.EnumerateArray())
        {
            var schema = t.GetProperty("input_schema").EnumerateObject().ToDictionary(p => p.Name, p => p.Value.Clone());
            bool strict = t.TryGetProperty("strict", out var s) && s.ValueKind == JsonValueKind.True;
            var tool = new Tool
            {
                Name = t.GetProperty("name").GetString()!,
                Description = t.GetProperty("description").GetString(),
                InputSchema = InputSchema.FromRawUnchecked(schema),
            };
            if (strict) tool = tool with { Strict = true };
            list.Add(tool);
        }
        return list;
    }

    /// <summary>예외를 사용자에게 말할 수 있는 종류로. 예외 글은 그대로 내보내지 않는다(요청 내용이 섞일 수 있다).</summary>
    /// <summary>승인 창의 AI 설명(ActionExplanation)도 같은 분류를 쓴다.</summary>
    public static (string Status, string? Detail) ClassifyError(Exception e) => Classify(e);

    private static (string Status, string? Detail) Classify(Exception e) => e switch
    {
        AnthropicUnauthorizedException => ("bad_key", null),
        AnthropicForbiddenException => ("bad_key", "이 키로는 이 모델을 쓸 수 없습니다"),
        AnthropicRateLimitException => ("rate_limited", null),
        AnthropicApiException a => ("api_error", a.GetType().Name),
        HttpRequestException or TaskCanceledException or IOException => ("network", e.GetType().Name),
        _ => ("api_error", e.GetType().Name),
    };

    public static string StatusText(string status) => status switch
    {
        "ok" => "답을 받았습니다",
        "no_key" => "API 키가 등록되어 있지 않습니다. 설정에서 자기 키를 넣어 주세요.",
        "bad_key" => "API 키가 맞지 않습니다. 키를 다시 확인해 주세요.",
        "refused" => "AI 가 이 요청에 답하지 않았습니다.",
        "truncated" => "답이 길이 상한에서 두 번 잘렸습니다. 다시 시도해 주세요.",
        "unparseable" => "답의 형식이 맞지 않아 쓸 수 없습니다. 다시 시도해 주세요.",
        "rate_limited" => "요청이 너무 잦습니다. 잠시 뒤에 다시 시도해 주세요.",
        "network" => "인터넷 연결을 확인해 주세요.",
        "too_large" => "보낼 내용이 이 모델이 한 번에 받을 수 있는 크기를 넘어 보내지 않았습니다. 원본 기록을 빼고 다시 시도해 주세요.",
        "no_answer" => "AI 가 정해진 횟수 안에 답을 내지 않았습니다. 다시 시도해 주세요.",
        _ => "AI 서비스에서 오류가 났습니다. 잠시 뒤에 다시 시도해 주세요.",
    };
}
