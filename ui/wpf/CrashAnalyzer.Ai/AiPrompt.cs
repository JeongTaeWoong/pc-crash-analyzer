using System.Reflection;
using System.Text.Json;

namespace CrashAnalyzer.Ai;

/// <summary>
/// 지시문과 답 형식. 글은 평가 실험(eval/prompts.py)에서 내보낸 파일을 그대로 싣는다(eval/export_prompt.py) —
/// 제품에서 따로 고쳐 쓰지 않는다. 고칠 일이 있으면 평가 쪽에서 판을 올리고 다시 내보낸다.
/// </summary>
public static class AiPrompt
{
    public static string System { get; } = Read("system-prompt.txt");
    public static string AnswerSchemaJson { get; } = Read("answer-schema.json");
    public static string PromptVersion { get; }
    public static string BundleVersion { get; }
    /// <summary>방법: "A3"(수집기 요약만) 또는 "A4"(수집기 요약 + 엔진의 진단). versions.json 에 없으면 A3(11월에 내보낸 파일).</summary>
    public static string Input { get; }

    /// <summary>방법 P3(2026-12-05 — 정태웅: "넣고 기본으로 키기"): AI 가 원본 기록을 도구로 골라 읽을 때 지시문 끝에 붙이는 글,
    /// 도구 정의(원본 읽기 넷 + 답 제출), 판, 한도. 모두 eval/agent_raw.py 에서 내보낸 그대로(eval/export_prompt.py).</summary>
    public static string AgentNote { get; } = Read("agent-note.txt");
    public static string AgentToolsJson { get; } = Read("agent-tools.json");
    public static string AgentVersion { get; }
    public static AgentLimitSet AgentLimits { get; }

    public sealed record AgentLimitSet(int MaxCalls, int MaxTurns, int PieceChars, int TotalChars, int MaxTokens);

    static AiPrompt()
    {
        using var doc = JsonDocument.Parse(Read("versions.json"));
        PromptVersion = doc.RootElement.GetProperty("prompt").GetString() ?? "";
        BundleVersion = doc.RootElement.GetProperty("bundle").GetString() ?? "";
        Input = doc.RootElement.TryGetProperty("input", out var i) && i.GetString() is { Length: > 0 } x ? x : "A3";
        AgentVersion = doc.RootElement.TryGetProperty("agent", out var av) ? av.GetString() ?? "" : "";
        var l = doc.RootElement.GetProperty("agent_limits");
        AgentLimits = new AgentLimitSet(l.GetProperty("max_calls").GetInt32(), l.GetProperty("max_turns").GetInt32(), l.GetProperty("piece_chars").GetInt32(),
                                        l.GetProperty("total_chars").GetInt32(), l.GetProperty("max_tokens").GetInt32());
    }

    /// <summary>답 형식(JSON Schema)을 SDK 가 받는 모양으로.</summary>
    public static Dictionary<string, JsonElement> AnswerSchema()
    {
        using var doc = JsonDocument.Parse(AnswerSchemaJson);
        return doc.RootElement.EnumerateObject().ToDictionary(p => p.Name, p => p.Value.Clone());
    }

    private static string Read(string name)
    {
        var asm = Assembly.GetExecutingAssembly();
        string res = asm.GetManifestResourceNames().Single(n => n.EndsWith("." + name, StringComparison.Ordinal));
        using var s = asm.GetManifestResourceStream(res)!;
        using var r = new StreamReader(s, global::System.Text.Encoding.UTF8);   // 'System' 은 이 클래스의 속성 이름이기도 하다
        // 줄 끝을 LF 로 맞춘다(2026-12-05): 이 PC 의 Git 은 꺼낼 때 CRLF 로 바꾼다(core.autocrlf). 원본 문자열 · 자원 파일이 그대로 실리면
        // AI 에 나가는 글이 평가 때 잰 글(LF)과 줄 끝만 달라진다 — 12/5 저녁 RawCompact 시험 하나가 그것으로 실패했다.
        return r.ReadToEnd().ReplaceLineEndings("\n");
    }
}
