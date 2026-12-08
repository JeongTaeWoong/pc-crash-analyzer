using System.Reflection;
using System.Text;
using System.Text.Json;
using Anthropic;
using Anthropic.Models.Messages;

namespace CrashAnalyzer.Ai;

/// <summary>알려진 해결책 찾기의 결과. Status 가 "ok" 가 아니면 답을 받지 못한 것이다. Found = false 는 "확인하지 못했다"는 답이다(틀린 답이 아니다).</summary>
public sealed record KnownFixResult(
    string Status,                 // ok | no_key | bad_key | refused | truncated | no_answer | unparseable | rate_limited | network | api_error | web_search_off
    bool Found,
    string? Program,
    string? InstalledVersion,
    string? FixedIn,
    IReadOnlyList<string> Sources,
    string? HowToFix,
    string? Confidence,
    IReadOnlyList<string> Queries,
    int Searches,
    string Model,
    long InputTokens,
    long OutputTokens,
    double CostUsd,
    string? Detail = null,
    IReadOnlyList<string>? Fetched = null);   // 2026-12-09 (W3): web_fetch 로 직접 읽은 페이지 주소

/// <summary>
/// 알려진 해결책 찾기 (2026-12-06, 정태웅: "바. 넣기"). 진단이 프로그램을 짚은 뒤, 그 프로그램의 알려진 버그와 "고친 판"을 웹에서 찾는다.
/// 평가 도구 eval/web_fix.py 의 조건 W2 를 그대로 옮긴 것이다 — 같은 지시문(known-fix-prompt.txt), 같은 답 도구, 같은 입력 구성
/// (진단에 보내는 글 + 끝난 프로그램의 파일 정보 + 사용자가 적은 한 줄 + 청하는 문장), 웹 검색은 한 번에 4번까지, 요청은 한 번.
/// 잰 것(개발용 실제 버그 7건, Haiku): 기억만 0/7 · 웹 검색만 0/7 · 판 + 사용자의 한 줄을 더하면 4/7. 지어낸 판 번호 0.
/// 그 한 줄은 정답을 아는 사람이 쓴 것이라 상한이다 — 실제 사용자의 말로는 재지 않았다(docs/evaluation-design-v3.md 변경 기록 12/6).
///  - 사용자가 단추를 눌렀을 때만 부른다. 검색은 Anthropic 의 웹 검색 도구가 한다(검색 1번 0.01달러 + 토큰).
///  - 지시문이 검색어에 프로그램 이름 · 판 · 모듈 · 예외 코드 · 오류 문구만 넣게 한다. 실제로 쓴 검색어는 결과에 담아 화면에 보인다.
///  - 고친 판을 확인하지 못하면 "확인하지 못함"으로 낸다. 판 번호를 지어내지 않게 지시문이 막는다.
///  - 출처는 http · https 주소만 받는다.
///  - 2026-12-09 (정태웅: "A 발표전 마무리", 판 w3): 웹 페이지 읽기(web_fetch, 3번까지)를 더했다 — 검색으로 찾은 이슈 · 변경 기록을 직접 읽어
///    고친 판을 확인한다. 12/9 의 스파이크: 검색만으로는 Godot 의 이슈 #98341 을 찾고도 고친 판을 확인하지 못했다(요약만 봄). 개발용 사례의 결과는 eval/web_fix.py W3.
/// </summary>
public static class KnownFixLookup
{
    public static string System { get; } = Read("known-fix-prompt.txt");
    public static string Version { get; }
    public static int MaxUses { get; }
    public static int FetchMaxUses { get; }
    public static int MaxTokens { get; }
    public static double SearchUsd { get; }
    public static string FileInfoHead { get; }
    public static string NoteHead { get; }
    public static string Ask { get; }
    private static readonly string SubmitToolJson;

    static KnownFixLookup()
    {
        using var doc = JsonDocument.Parse(Read("known-fix.json"));
        var r = doc.RootElement;
        Version = r.GetProperty("version").GetString() ?? "";
        MaxUses = r.GetProperty("max_uses").GetInt32();
        FetchMaxUses = r.TryGetProperty("fetch_max_uses", out var fm) ? fm.GetInt32() : 0;
        MaxTokens = r.GetProperty("max_tokens").GetInt32();
        SearchUsd = r.GetProperty("search_usd").GetDouble();
        FileInfoHead = r.GetProperty("file_info_head").GetString() ?? "";
        NoteHead = r.GetProperty("note_head").GetString() ?? "";
        Ask = r.GetProperty("ask").GetString() ?? "";
        SubmitToolJson = r.GetProperty("submit_tool").GetRawText();
    }

    /// <summary>
    /// 끝난 프로그램의 제품 이름 · 판 — 수집기가 적은 process_exits.rows[].product · version (2026-12-06 부터). 사용자가 지목한 프로그램 먼저, 셋까지.
    /// 그 칸이 없는 기록이면 빈 글이다(진단에 보내는 묶음에는 이 칸을 넣지 않는다 — EvidenceBundle.HeldBackExit).
    /// </summary>
    public static string FileInfoSection(JsonElement snapshot)
    {
        if (snapshot.ValueKind != JsonValueKind.Object || !snapshot.TryGetProperty("process_exits", out var px) || px.ValueKind != JsonValueKind.Object ||
            !px.TryGetProperty("rows", out var rows) || rows.ValueKind != JsonValueKind.Array) return "";
        var lines = new List<(bool Target, string Line)>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var row in rows.EnumerateArray())
        {
            if (row.ValueKind != JsonValueKind.Object) continue;
            string? name = Str(row, "name"), product = Str(row, "product"), version = Str(row, "version");
            if (name is null || (product is null && version is null) || !seen.Add(name)) continue;
            bool target = row.TryGetProperty("is_target", out var t) && t.ValueKind == JsonValueKind.True;
            string what = product is not null && version is not null ? $"제품 {product}, 판 {version}" : product is not null ? $"제품 {product}" : $"판 {version}";
            lines.Add((target, $"{name}: {what}"));
        }
        if (lines.Count == 0) return "";
        return FileInfoHead + "\n" + string.Join("\n", lines.OrderByDescending(x => x.Target).Take(3).Select(x => x.Line));
    }

    /// <summary>보내는 글: 진단에 보내는 글(묶음 + 엔진의 진단) + 파일 정보 + 사용자가 적은 한 줄 + 청하는 문장 (eval/web_fix.py W2 와 같은 순서 · 같은 글귀).</summary>
    public static string UserText(string diagnosisUserText, JsonElement snapshot, string? note) =>
        diagnosisUserText + FileInfoSection(snapshot) + EvidenceBundle.UserNoteSection(note) + Ask;

    public static async Task<KnownFixResult> LookupAsync(string? apiKey, string model, string userText, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(apiKey)) return Fail("no_key", model);
        Message msg;
        try
        {
            AnthropicClient client = new() { ApiKey = apiKey };
            msg = await client.Messages.Create(new MessageCreateParams
            {
                Model = model,
                MaxTokens = MaxTokens,
                System = System,
                Tools = FetchMaxUses > 0
                    ? [SubmitTool(), new ToolUnion(new WebSearchTool20260209 { MaxUses = MaxUses }), new ToolUnion(new WebFetchTool20260209 { MaxUses = FetchMaxUses })]
                    : [SubmitTool(), new ToolUnion(new WebSearchTool20260209 { MaxUses = MaxUses })],
                Messages = [new UserMessageParam { Content = userText }],
            }, ct);
        }
        catch (Exception e) when (e is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            var (status, detail) = ClaudeDiagnosis.ClassifyError(e);
            // 조직 설정에서 웹 검색이 꺼져 있으면 요청이 400 으로 거절된다 — 사용자에게 그 까닭을 말할 수 있게 따로 가른다(예외 글은 내보내지 않는다)
            if (status == "api_error" && e.Message.Contains("web search", StringComparison.OrdinalIgnoreCase)) status = "web_search_off";
            return Fail(status, model, detail);
        }

        long inTok = msg.Usage.InputTokens, outTok = msg.Usage.OutputTokens;
        var queries = new List<string>();
        var fetched = new List<string>();
        string? answerJson = null;
        foreach (ContentBlock block in msg.Content)
        {
            if (block.TryPickServerToolUse(out ServerToolUseBlock? stu))
            {
                string input = JsonSerializer.Serialize(stu.Input);
                try
                {
                    using var qd = JsonDocument.Parse(input);
                    if (Str(qd.RootElement, "query") is { Length: > 0 } q) queries.Add(q);
                    else if (Str(qd.RootElement, "url") is { Length: > 0 } fu) fetched.Add(fu);
                }
                catch (JsonException) { /* 검색어를 읽지 못하면 목록에 넣지 않는다 */ }
                continue;
            }
            if (block.TryPickToolUse(out ToolUseBlock? tu) && tu.Name == "submit_lookup") answerJson = JsonSerializer.Serialize(tu.Input);
        }
        int searches = queries.Count;
        double usd = Pricing.CostUsd(model, inTok, outTok) + searches * SearchUsd;
        string stop = msg.StopReason?.ToString() ?? "";
        KnownFixResult Stop(string status) => new(status, false, null, null, null, [], null, null, queries, searches, model, inTok, outTok, usd, null, fetched);
        if (stop.Contains("refusal", StringComparison.OrdinalIgnoreCase)) return Stop("refused");
        if (answerJson is null)
            return Stop(stop.Contains("max_tokens", StringComparison.OrdinalIgnoreCase) || stop.Contains("MaxTokens", StringComparison.OrdinalIgnoreCase) ? "truncated" : "no_answer");
        return Parse(answerJson, queries, searches, model, inTok, outTok, usd) with { Fetched = fetched };
    }

    /// <summary>답 도구의 입력(JSON)을 결과로. 형식이 맞지 않으면 unparseable.</summary>
    public static KnownFixResult Parse(string answerJson, IReadOnlyList<string> queries, int searches, string model, long inTok, long outTok, double usd)
    {
        try
        {
            using var doc = JsonDocument.Parse(answerJson);
            var a = doc.RootElement;
            bool found = a.TryGetProperty("known_issue_found", out var f) && f.ValueKind == JsonValueKind.True;
            string? fixedIn = Str(a, "fixed_in");
            var sources = new List<string>();
            if (a.TryGetProperty("sources", out var ss) && ss.ValueKind == JsonValueKind.Array)
                foreach (var s in ss.EnumerateArray())
                    if (s.ValueKind == JsonValueKind.String && Uri.TryCreate(s.GetString(), UriKind.Absolute, out var u) && (u.Scheme == Uri.UriSchemeHttps || u.Scheme == Uri.UriSchemeHttp))
                        sources.Add(u.AbsoluteUri);
            // "찾았다"면서 고친 판이 비어 있으면 찾은 것으로 치지 않는다
            if (string.IsNullOrWhiteSpace(fixedIn)) { found = false; fixedIn = null; }
            return new("ok", found, Str(a, "program"), NullIfEmpty(Str(a, "installed_version")), found ? fixedIn : null, sources, Str(a, "how_to_fix_for_user"), Str(a, "confidence"),
                       queries, searches, model, inTok, outTok, usd);
        }
        catch (JsonException) { return new("unparseable", false, null, null, null, [], null, null, queries, searches, model, inTok, outTok, usd); }
    }

    public static string StatusText(string status) => status == "web_search_off"
        ? "이 API 키의 조직에서 웹 검색이 꺼져 있습니다. Claude Console 의 설정에서 웹 검색을 켠 뒤 다시 시도해 주세요."
        : ClaudeDiagnosis.StatusText(status);

    private static ToolUnion SubmitTool()
    {
        using var doc = JsonDocument.Parse(SubmitToolJson);
        var t = doc.RootElement;
        var schema = t.GetProperty("input_schema").EnumerateObject().ToDictionary(p => p.Name, p => p.Value.Clone());
        return new Tool
        {
            Name = t.GetProperty("name").GetString()!,
            Description = t.GetProperty("description").GetString(),
            InputSchema = InputSchema.FromRawUnchecked(schema),
            Strict = true,
        };
    }

    private static KnownFixResult Fail(string status, string model, string? detail = null) => new(status, false, null, null, null, [], null, null, [], 0, model, 0, 0, 0, detail);

    private static string? NullIfEmpty(string? s) => string.IsNullOrWhiteSpace(s) ? null : s;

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
