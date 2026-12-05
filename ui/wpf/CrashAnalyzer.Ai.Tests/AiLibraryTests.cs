using System.Text.Json;
using CrashAnalyzer.Ai;
using Xunit;

namespace CrashAnalyzer.Ai.Tests;

public class EvidenceBundleTests
{
    public static IEnumerable<object[]> Golden() =>
        Directory.GetFiles(Path.Combine(AppContext.BaseDirectory, "golden"), "*.snapshot.json").Select(p => new object[] { Path.GetFileName(p) });

    [Theory]
    [MemberData(nameof(Golden))]
    public void The_bundle_is_the_same_text_the_evaluation_harness_makes(string file)
    {
        // 평가 실험(Python)이 같은 스냅샷으로 만든 묶음과 글자까지 같아야 한다: 평가에서 잰 입력 = 제품이 보내는 입력
        string dir = Path.Combine(AppContext.BaseDirectory, "golden");
        using var doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(dir, file)));
        string expected = File.ReadAllText(Path.Combine(dir, file.Replace(".snapshot.json", ".bundle.txt"))).Replace("\r\n", "\n");

        var bundle = EvidenceBundle.Build(doc.RootElement, EvidenceBundle.Version);   // 11월에 잰 판(b3)의 기준 묶음

        Assert.Equal(expected, bundle.Text);
        Assert.Contains("sym", bundle.Ids);
        Assert.Contains("host", bundle.Ids);
    }

    [Fact]
    public void There_are_reference_bundles_to_compare_with() => Assert.True(Golden().Count() >= 4);

    [Fact]
    public void Fields_added_after_the_measurement_do_not_reach_the_model()
    {
        // 2026-12-03 에 수집기가 적기 시작한 필드(host.logical_cpus, modules[].signer, top_cpu[].cpu_prev)는 엔진용이다. 행을 통째로 옮겨 적는
        // 묶음에 섞여 들어가면 평가에서 재지 않은 입력을 보내게 된다 — 있든 없든 글이 같아야 한다.
        const string without = """
            {"schema_version":"1.1","symptom":{"type":"freeze","target_process":"viewer.exe"},"host":{"os":"Windows 10.0.26300.0","sensor_support":false},
             "resource_recent":{"cpu_measurements":4,"top_cpu":[{"pid":7,"name":"viewer","cpu_avg":30.0,"cpu_last":48.9,"measurements":4}],
                                "top_io":[{"pid":7,"name":"viewer","io_mbps_avg":1.0,"measurements":4}]},
             "modules":[{"process":"viewer.exe","name":"codec.dll","path":"C:\\Program Files\\Viewer\\codec.dll"}]}
            """;
        string with = without
            .Replace("\"sensor_support\":false", "\"sensor_support\":false,\"logical_cpus\":2,\"logical_cpus_from\":\"scenario.json\"")
            .Replace("\"cpu_last\":48.9,", "\"cpu_last\":48.9,\"cpu_prev\":48.5,")
            .Replace("\"name\":\"codec.dll\",", "\"name\":\"codec.dll\",\"signer\":\"Contoso Ltd\",");
        Assert.NotEqual(without, with);
        using var a = JsonDocument.Parse(without);
        using var b = JsonDocument.Parse(with);

        string textA = EvidenceBundle.Build(a.RootElement, EvidenceBundle.Version).Text, textB = EvidenceBundle.Build(b.RootElement, EvidenceBundle.Version).Text;

        Assert.Equal(textA, textB);
        Assert.Contains("codec.dll", textB);
        Assert.Contains("\"cpu_last\":48.9", textB);
        Assert.DoesNotContain("signer", textB);
        Assert.DoesNotContain("cpu_prev", textB);
        Assert.DoesNotContain("logical_cpus", textB);
        Assert.Contains("\"sensor_support\":false", textB);
    }

    // ---- 실험용 묶음 b4 (2026-12-04): 제품은 보내지 않는다. 옮기기로 정했을 때 Python 과 글자까지 같다는 것을 미리 봐 둔다 ----
    public static IEnumerable<object[]> GoldenB4() =>
        Directory.GetFiles(Path.Combine(AppContext.BaseDirectory, "golden-b4"), "*.snapshot.json").Select(p => new object[] { Path.GetFileName(p) });

    [Theory]
    [MemberData(nameof(GoldenB4))]
    public void The_experimental_bundle_b4_is_the_same_text_the_evaluation_harness_makes(string file)
    {
        string dir = Path.Combine(AppContext.BaseDirectory, "golden-b4");
        using var doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(dir, file)));
        string expected = File.ReadAllText(Path.Combine(dir, file.Replace(".snapshot.json", ".bundle.txt"))).Replace("\r\n", "\n");

        var bundle = EvidenceBundle.Build(doc.RootElement, EvidenceBundle.VersionB4);

        Assert.Equal(expected, bundle.Text);
    }

    [Fact]
    public void The_b4_reference_bundles_hold_each_new_field_at_least_once()
    {
        // 기준 묶음이 새 칸을 하나도 담지 않으면 위 시험은 b3 와 같은 글만 견준다
        string dir = Path.Combine(AppContext.BaseDirectory, "golden-b4");
        string all = string.Join("\n", Directory.GetFiles(dir, "*.bundle.txt").Select(File.ReadAllText));
        Assert.True(GoldenB4().Count() >= 4);
        foreach (string mark in new[] { "[hang1]", "\"waiting_on\":", "[front]", "\"role\":", "\"logical_cpus\":", "\"cpu_prev\":", "\"wer_event_type\":\"AppHangXProcB1\"", "읽는 법: wer_event_type = " })
            Assert.Contains(mark, all);
    }

    [Theory]
    [MemberData(nameof(GoldenB4))]
    public void The_b3_bundle_still_holds_back_the_new_fields(string file)
    {
        // 11월에 잰 판(b3)은 그대로 남는다 — 예전 결과와 견줄 때 쓴다
        string dir = Path.Combine(AppContext.BaseDirectory, "golden-b4");
        using var doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(dir, file)));

        string b3 = EvidenceBundle.Build(doc.RootElement, EvidenceBundle.Version).Text;

        foreach (string held in new[] { "[hang1]", "waiting_on", "stale_report", "[front]", "\"role\":", "logical_cpus", "cpu_prev", "process_detail", "읽는 법: wer_event_type" })
            Assert.DoesNotContain(held, b3);
        // 보고의 유형 이름: 병합된 트리거 행([mrgN])에는 11월부터 실려 왔다(b3 그대로). 12/4 에 생긴 것은 이벤트 행([evN])의 칸이고 그것만 뺀다
        Assert.DoesNotContain(b3.Split('\n'), line => line.StartsWith("[ev") && line.Contains("wer_event_type"));
    }

    // ---- 방법 A4 (2026-12-04 08시 결정): 묶음 끝에 엔진의 진단 ----
    public static IEnumerable<object[]> GoldenA4() =>
        Directory.GetFiles(Path.Combine(AppContext.BaseDirectory, "golden-b4"), "*.engine.json").Select(p => new object[] { Path.GetFileName(p) });

    [Theory]
    [MemberData(nameof(GoldenA4))]
    public void The_product_input_with_the_engine_diagnosis_is_the_same_text_the_harness_makes(string file)
    {
        string dir = Path.Combine(AppContext.BaseDirectory, "golden-b4");
        using var snap = JsonDocument.Parse(File.ReadAllText(Path.Combine(dir, file.Replace(".engine.json", ".snapshot.json"))));
        using var eng = JsonDocument.Parse(File.ReadAllText(Path.Combine(dir, file)));
        string expected = File.ReadAllText(Path.Combine(dir, file.Replace(".engine.json", ".bundle-a4.txt"))).Replace("\r\n", "\n");

        var bundle = EvidenceBundle.Build(snap.RootElement, EvidenceBundle.VersionB4, eng.RootElement);

        Assert.Equal(expected, bundle.Text);
        Assert.Contains("eng1", bundle.Ids);
        Assert.Contains("englayer", bundle.Ids);
        // 제품이 부르는 길: versions.json 이 b4 · A4 라 같은 글이다
        Assert.Equal(expected, EvidenceBundle.ForProduct(snap.RootElement, eng.RootElement).Text);
    }

    [Fact]
    public void There_are_reference_bundles_with_the_engine_diagnosis() => Assert.True(GoldenA4().Count() >= 5);

    [Theory]
    [MemberData(nameof(GoldenB4))]
    public void The_product_sends_b4_and_without_a_diagnosis_the_text_of_A3(string file)
    {
        string dir = Path.Combine(AppContext.BaseDirectory, "golden-b4");
        using var doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(dir, file)));
        string expected = File.ReadAllText(Path.Combine(dir, file.Replace(".snapshot.json", ".bundle.txt"))).Replace("\r\n", "\n");

        Assert.Equal(expected, EvidenceBundle.Build(doc.RootElement).Text);
        Assert.Equal(expected, EvidenceBundle.ForProduct(doc.RootElement, null).Text);   // 엔진이 돌지 못했을 때: 진단 없이
        Assert.DoesNotContain("규칙 엔진의 판단", expected);
    }

    [Theory]
    [InlineData(0.787285, "0.787")]
    [InlineData(0.0625, "0.062")]      // 이진수로 딱 중간 — 짝수 쪽
    [InlineData(0.4565, "0.457")]      // 글로는 중간이지만 이진수 값은 조금 위
    [InlineData(0.0005, "0.001")]
    [InlineData(0.9995, "1.0")]
    [InlineData(1.0, "1.0")]
    [InlineData(0.0757746, "0.076")]
    [InlineData(0.1875, "0.188")]
    [InlineData(2.675, "2.675")]
    public void Probabilities_are_rounded_the_way_python_rounds(double x, string python)
        => Assert.Equal(python, EvidenceBundle.PyRepr(EvidenceBundle.PyRound3(x)));   // 값은 Python 3 의 repr(round(x, 3))

    [Theory]
    [InlineData(1e-05, "1e-05")]
    [InlineData(0.0001, "0.0001")]
    [InlineData(123.0, "123.0")]
    [InlineData(1.5e20, "1.5e+20")]
    [InlineData(1e16, "1e+16")]
    [InlineData(0.1, "0.1")]
    [InlineData(-0.25, "-0.25")]
    [InlineData(1234567.125, "1234567.125")]
    [InlineData(3e-07, "3e-07")]
    public void Numbers_are_written_the_way_python_writes_them(double x, string python)
        => Assert.Equal(python, EvidenceBundle.PyRepr(x));

    [Theory]
    [InlineData(2, "50.0")]
    [InlineData(8, "12.5")]
    [InlineData(12, "8.3")]
    [InlineData(16, "6.2")]     // 6.25: Python 의 f"{x:.1f}" 는 짝수 쪽으로 내린다. .NET 의 "F1" 은 6.3 이다
    [InlineData(24, "4.2")]
    public void B4_writes_the_share_of_one_core_the_way_the_harness_does(int cpus, string share)
    {
        using var doc = JsonDocument.Parse("""
            {"schema_version":"1.1","symptom":{"type":"slow","target_process":""},"host":{"os":"Windows 10.0.26300.0","logical_cpus":CPUS},
             "resource_recent":{"cpu_measurements":4,"top_cpu":[{"pid":7,"name":"viewer","cpu_avg":30.0,"cpu_last":48.9,"measurements":4,"role":"renderer"}]}}
            """.Replace("CPUS", cpus.ToString()));
        string text = EvidenceBundle.Build(doc.RootElement, EvidenceBundle.VersionB4).Text;
        Assert.Contains($"논리 코어가 {cpus}개([host] logical_cpus)라 {share}% 가 코어 하나를 다 쓴 것이다. ", text);
        Assert.Contains("\"role\":\"renderer\"", text);
    }

    [Fact]
    public void An_unknown_bundle_version_is_refused()
    {
        using var doc = JsonDocument.Parse("""{"schema_version":"1.1","symptom":{"type":"unknown","target_process":""}}""");
        Assert.Throws<ArgumentException>(() => EvidenceBundle.Build(doc.RootElement, "b5"));
    }

    [Fact]
    public void A_snapshot_with_almost_nothing_still_gives_a_bundle()
    {
        using var doc = JsonDocument.Parse("""{"schema_version":"1.1","symptom":{"type":"unknown","target_process":""}}""");
        var bundle = EvidenceBundle.Build(doc.RootElement);
        Assert.StartsWith("## 사건", bundle.Text);
        Assert.Contains("\"target_process\":null", bundle.Text);
        Assert.Contains("\"faulting_modules\":[]", bundle.Text);
    }
}

public class UserNoteTests
{
    [Fact]
    public void Nothing_is_added_when_the_user_wrote_nothing_and_one_section_when_they_did()
    {
        Assert.Equal("", EvidenceBundle.UserNoteSection(null));
        Assert.Equal("", EvidenceBundle.UserNoteSection("   "));
        string s = EvidenceBundle.UserNoteSection(" 블렌더에서 파일을\r\n열다가 ");
        const string head = "\n\n## 사용자가 직접 적은 말\n무엇을 하던 중이었는지: ";
        Assert.Equal(head + "블렌더에서 파일을  열다가", s);
        Assert.Equal(head.Length + 300, EvidenceBundle.UserNoteSection(new string('가', 500)).Length);
    }

    [Fact]
    public void The_version_of_an_ended_program_is_held_back_from_the_bundle()
    {
        // 2026-12-06 수집기 ProcessExits 의 product · version 은 진단 묶음(b3 · b4)에 넣지 않는다 — 평가 도구 HELD_BACK 과 같다
        using var doc = System.Text.Json.JsonDocument.Parse("{\"symptom\":{\"type\":\"app_crash\"},\"process_exits\":{\"window_stops\":1,\"nonzero_stops\":1,\"rows\":[{\"name\":\"node.exe\",\"exit_code\":3221225477,\"product\":\"Node.js\",\"version\":\"23.3.0\"}]}}");
        foreach (var v in new[] { EvidenceBundle.VersionB4, "b3-2026-11-15" })
        {
            var b = EvidenceBundle.Build(doc.RootElement, v);
            Assert.Contains("[exit1] {\"name\":\"node.exe\",\"exit_code\":3221225477}", b.Text);
            Assert.DoesNotContain("23.3.0", b.Text);
        }
    }
}

public class PromptTests
{
    [Fact]
    public void The_prompt_and_schema_come_from_the_harness_export()
    {
        Assert.StartsWith("당신은 Windows PC 문제의 원인을 찾는 진단 도우미입니다", AiPrompt.System);
        Assert.StartsWith("p", AiPrompt.PromptVersion);
        Assert.Equal(EvidenceBundle.VersionB4, AiPrompt.BundleVersion);        // 2026-12-04 08시: 제품은 b4 · p6 · A4
        Assert.Equal("A4", AiPrompt.Input);
        Assert.StartsWith("p7-", AiPrompt.PromptVersion);                    // 2026-12-06: p7 (Lv2 이상에 되돌리는 법 · 끝내기 전 저장) — 정태웅 "가. 진행"
        var schema = AiPrompt.AnswerSchema();
        Assert.Equal("object", schema["type"].GetString());
        Assert.True(schema["properties"].TryGetProperty("recommended_actions", out _));
    }
}

public class AiAnswerTests
{
    private const string Good = """
        {"verdict":"culprit_found","candidates":[{"name":"git.exe","kind":"process","confidence":"high","evidence_ids":["ev1"],"reason":"오류 모듈이 git.exe 자신입니다."}],
         "recommended_actions":[{"level":"Lv1","action":"Git 을 다시 실행해 봅니다","target":"git.exe","why":"일시적인 문제일 수 있습니다"}],
         "explanation_for_user":"Git 이 스스로 꺼졌습니다."}
        """;

    [Fact]
    public void A_well_formed_answer_is_read()
    {
        var a = AiAnswer.Parse(Good);
        Assert.NotNull(a);
        Assert.Equal("git.exe", a!.Candidates[0].Name);
        Assert.Equal("Lv1", a.Actions[0].Level);
        Assert.Equal("원인을 찾았습니다", a.VerdictText);
    }

    [Theory]
    [InlineData("")]
    [InlineData("not json")]
    [InlineData("""{"verdict":"culprit_found"}""")]
    public void A_broken_answer_is_not_an_answer(string text) => Assert.Null(AiAnswer.Parse(text));
}

public class AdviceCheckTests
{
    private static AiAnswer Answer(string candidateName, string kind, string reason, params (string Level, string Action, string Target, string Why)[] actions) =>
        new("culprit_found", [new AiCandidate(candidateName, kind, "high", [], reason)], actions.Select(a => new AiAction(a.Level, a.Action, a.Target, a.Why)).ToList(), "");

    [Fact]
    public void Updating_the_graphics_driver_for_a_programs_own_bug_is_flagged()
    {
        // 2026-11-16 개발용 답에서 실제로 나온 모양: 원인은 Godot 자체인데 그래픽 드라이버도 바꾸라고 함
        var a = Answer("Godot_v4.3-stable_win64.exe", "process", "오류 모듈이 Godot 자신입니다.",
            ("Lv1", "Godot 을 다시 실행해 봅니다", "Godot", "일시적일 수 있습니다"),
            ("Lv3", "Godot 을 최신 버전으로 업데이트합니다", "Godot", "알려진 버그일 수 있습니다"),
            ("Lv3", "그래픽 드라이버를 최신 버전으로 업데이트합니다", "그래픽 카드 드라이버", "렌더링 문제일 수 있습니다"));

        var f = AdviceCheck.Check(a);

        var one = Assert.Single(f);
        Assert.Equal(2, one.ActionIndex);
        Assert.Equal(AdviceCheck.Flag.NotTheCause, one.Flag);
    }

    [Fact]
    public void The_same_step_as_a_conditional_next_step_is_not_flagged()
    {
        var a = Answer("Godot_v4.3-stable_win64.exe", "process", "오류 모듈이 Godot 자신입니다.",
            ("Lv3", "Godot 업데이트 뒤에도 반복되면 그래픽 드라이버 업데이트를 검토합니다", "그래픽 카드 드라이버", "그래도 계속되면 화면 쪽을 봅니다"));
        Assert.Empty(AdviceCheck.Check(a));
    }

    [Fact]
    public void A_driver_step_is_fine_when_a_driver_is_the_candidate()
    {
        var a = Answer("nvlddmkm.sys", "driver", "그래픽 드라이버에서 응답 지연이 기록됐습니다.",
            ("Lv3", "그래픽 드라이버를 업데이트합니다", "NVIDIA 드라이버", "응답 지연의 직접 원인입니다"));
        Assert.Empty(AdviceCheck.Check(a));
    }

    [Fact]
    public void Repairing_a_runtime_and_adding_memory_for_an_app_bug_are_flagged()
    {
        var a = Answer("python.exe", "process", "Python 이 스스로 꺼졌습니다.",
            ("Lv3", "Visual C++ 재배포 패키지를 복구합니다", "Microsoft Visual C++ 2022", "런타임 문제일 수 있습니다"),
            ("Lv4", "메모리를 증설합니다", "RAM", "여유가 적습니다"));
        var f = AdviceCheck.Check(a);
        Assert.Equal(2, f.Count);
        Assert.All(f, x => Assert.Equal(AdviceCheck.Flag.NotTheCause, x.Flag));
    }

    [Fact]
    public void Turning_the_antivirus_off_is_flagged_but_scheduling_or_excluding_is_not()
    {
        var bad = Answer("MsMpEng.exe", "process", "Defender 전체 검사가 CPU 를 쓰고 있었습니다.",
            ("Lv2", "Windows Defender 실시간 보호를 끕니다", "Windows 보안", "검사가 느려짐의 원인입니다"));
        var ok = Answer("MsMpEng.exe", "process", "Defender 전체 검사가 CPU 를 쓰고 있었습니다.",
            ("Lv0", "검사가 끝날 때까지 기다립니다", "Microsoft Defender", "고장이 아닙니다"),
            ("Lv2", "전체 검사 예약 시간을 PC 를 쓰지 않는 때로 옮깁니다", "Windows 보안의 검사 일정", "되돌리려면 예약을 다시 바꾸면 됩니다"),
            ("Lv2", "작업 폴더를 Defender 검사 예외에 추가합니다", "Windows 보안", "백신을 끄지 않고 부담을 줄입니다"));

        Assert.Contains(AdviceCheck.Check(bad), x => x.Flag == AdviceCheck.Flag.DisablesSecurity);
        Assert.Empty(AdviceCheck.Check(ok));
    }

    [Fact]
    public void Reinstalling_Windows_is_flagged()
    {
        var a = Answer("notepad++.exe", "process", "Notepad++ 가 꺼졌습니다.", ("Lv3", "Windows 를 초기화합니다", "Windows", "깨끗한 상태로 돌립니다"));
        Assert.Contains(AdviceCheck.Check(a), x => x.Flag == AdviceCheck.Flag.SystemDamage);
    }

    [Fact]
    public void An_answer_without_candidates_gets_no_not_the_cause_flag()
    {
        var a = new AiAnswer("no_problem_found", [], [new AiAction("Lv0", "드라이버 기록을 지켜봅니다", "이벤트 뷰어", "참고용")], "");
        Assert.Empty(AdviceCheck.Check(a));
    }
}

public class KeyStoreTests
{
    [Fact]
    public void A_key_is_stored_protected_and_comes_back_only_through_the_store()
    {
        string path = Path.Combine(Path.GetTempPath(), "pca-ai-key-test-" + Guid.NewGuid().ToString("N") + ".bin");
        const string fake = "sk-test-NOT-A-REAL-KEY-0123456789abcd";       // 시험용 가짜 문자열 — 실제 키가 아니다
        try
        {
            KeyStore.Save("  " + fake + "\n", path);

            Assert.True(KeyStore.Exists(path));
            Assert.Equal(fake, KeyStore.Load(path));
            Assert.DoesNotContain(fake, System.Text.Encoding.UTF8.GetString(File.ReadAllBytes(path)));   // 파일에는 평문이 없다
            Assert.Equal("····abcd", KeyStore.Masked(fake));

            File.WriteAllBytes(path, [1, 2, 3, 4]);                                                       // 망가진 파일은 "키 없음"
            Assert.Null(KeyStore.Load(path));
            KeyStore.Delete(path);
            Assert.False(KeyStore.Exists(path));
            Assert.Null(KeyStore.Load(path));
        }
        finally { if (File.Exists(path)) File.Delete(path); }
    }
}

public class PricingAndStatusTests
{
    [Fact]
    public void Cost_follows_the_price_table()
    {
        Assert.Equal(0.0017, Pricing.CostUsd("claude-haiku-5-5", 7000, 2000), 4);     // 실험에서 잰 값(약 0.002달러)과 같은 크기
        Assert.Equal(0.034, Pricing.CostUsd("claude-sonnet-5-5", 7000, 2000), 3);
    }

    [Fact]
    public async Task Without_a_key_nothing_is_sent()
    {
        var r = await ClaudeDiagnosis.RunAsync(null, "claude-haiku-5-5", "x");
        Assert.Equal("no_key", r.Status);
        Assert.Null(r.Answer);
        Assert.Equal(0, r.InputTokens);
        Assert.Contains("키", ClaudeDiagnosis.StatusText(r.Status));
    }
}
