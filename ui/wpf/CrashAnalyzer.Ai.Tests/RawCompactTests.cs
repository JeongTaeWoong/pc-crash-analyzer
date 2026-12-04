using CrashAnalyzer.Ai;
using Xunit;

namespace CrashAnalyzer.Ai.Tests;

/// <summary>
/// 원본의 무손실 짧은 표기(2026-12-04). 기준 글은 평가 도구가 썼다(eval/export_raw_golden.py → golden-raw): 제품이 같은 원본에서 글자까지 같은
/// 글을 내야 평가에서 잰 "방법 A2c"의 입력과 제품이 보내는 원본 부분이 같다.
/// </summary>
public class RawCompactTests
{
    private static string Dir => Path.Combine(AppContext.BaseDirectory, "golden-raw");

    public static IEnumerable<object[]> Cases() =>
        Directory.GetDirectories(Dir).Select(d => new object[] { Path.GetFileName(d) });

    [Theory]
    [MemberData(nameof(Cases))]
    public void The_short_form_is_the_same_text_the_harness_writes(string name)
    {
        string d = Path.Combine(Dir, name);
        string text = RawCompact.Compact(File.ReadAllText(Path.Combine(d, "events.json")), File.ReadAllText(Path.Combine(d, "snapshot.json")));
        string expected = File.ReadAllText(Path.Combine(d, "compact.txt"));
        if (text != expected)
        {
            int i = 0;
            while (i < Math.Min(text.Length, expected.Length) && text[i] == expected[i]) i++;
            Assert.Fail($"differs at {i}: ours …{text.Substring(Math.Max(0, i - 60), Math.Min(120, text.Length - Math.Max(0, i - 60)))}… harness …{expected.Substring(Math.Max(0, i - 60), Math.Min(120, expected.Length - Math.Max(0, i - 60)))}…");
        }
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public void The_short_form_decodes_back_to_the_dump(string name)
    {
        // the python-equality case is not exact on purpose: 5 and 5.0 (and True and 1) are the same value to Python, so a sample delta
        // keeps the earlier one. The text still matches the harness (test above); the product then does not use the short form.
        string d = Path.Combine(Dir, name);
        var r = RawCompact.FromDumpFolder(d);
        Assert.Equal(!name.Contains("python-equality"), r.Lossless);
        if (r.Lossless) Assert.True(r.Text.Length < r.RawChars);
    }

    [Fact]
    public void A_changed_short_form_is_caught()
    {
        string d = Path.Combine(Dir, Directory.GetDirectories(Dir).Select(Path.GetFileName).First(n => n!.StartsWith("dev-"))!);
        string ev = File.ReadAllText(Path.Combine(d, "events.json")), sn = File.ReadAllText(Path.Combine(d, "snapshot.json"));
        string text = RawCompact.Compact(ev, sn);
        Assert.True(RawCompact.Check(ev, sn, text));
        int at = text.IndexOf("\"$1\\\\", StringComparison.Ordinal);
        Assert.True(at > 0);
        Assert.False(RawCompact.Check(ev, sn, text.Remove(at + 2, 1).Insert(at + 2, "2")));     // one folder key changed
        Assert.False(RawCompact.Check(ev, sn, "{\"~mark\":\"\"}"));                           // not even the shape
    }

    [Fact]
    public void The_reading_guide_is_the_one_the_model_was_measured_with()
    {
        Assert.Equal(File.ReadAllText(Path.Combine(Dir, "a2c-guide.txt")), RawCompact.Guide.TrimEnd('\n'));
    }

    [Fact]
    public void A_record_without_raw_files_says_so()
    {
        var r = RawCompact.FromDumpFolder(Path.Combine(Path.GetTempPath(), "pca-no-such-dump-" + Guid.NewGuid().ToString("N")));
        Assert.False(r.Lossless);
        Assert.Contains("원본", r.Note);
    }

    [Theory]
    [InlineData("claude-haiku-5-5", 50_000, "ok")]
    [InlineData("claude-haiku-5-5", 100_001, "long_rate")]
    [InlineData("claude-sonnet-5-5", 400_000, "ok")]
    [InlineData("claude-haiku-5-5", 996_001, "too_large")]
    [InlineData("claude-opus-5-5", 2_442_156, "too_large")]           // the largest raw test dump (the API said: prompt is too long)
    public void The_size_check_stops_what_the_model_cannot_take(string model, long tokens, string status)
    {
        Assert.Equal(status, InputSize.Assess(model, tokens, measured: true).Status);
    }

    [Fact]
    public void Haiku_costs_five_times_more_past_100K_tokens()
    {
        Assert.Equal(0.010, Pricing.CostUsd("claude-haiku-5-5", 100_000, 0), 6);
        Assert.Equal(0.0500005, Pricing.CostUsd("claude-haiku-5-5", 100_001, 0), 6);
        Assert.Equal(0.8, Pricing.CostUsd("claude-sonnet-5-5", 400_000, 0), 6);
    }
}
