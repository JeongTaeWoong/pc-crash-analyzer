using System.IO;
using System.Text.Json.Nodes;
using System.Windows;
using CrashAnalyzer.UI.Services;

namespace CrashAnalyzer.UI;

public partial class App : Application
{
    private void OnAppStartup(object sender, StartupEventArgs e)
    {
        KoreanWordWrap.Install();   // 2026-11-18 추가: 한글을 단어(띄어쓰기) 단위로만 줄바꿈

        // --selftest [출력파일]: GUI 없이 엔진 연결·진단 변환을 검증하고 종료 (CI/스모크용)
        if (e.Args.Length >= 1 && e.Args[0] == "--selftest")
        {
            string outPath = e.Args.Length >= 2 ? e.Args[1] : Path.Combine(Path.GetTempPath(), "crashui_selftest.txt");
            int code = 0;
            string text;
            try
            {
                string root = RepoPaths.FindRepoRoot() ?? throw new InvalidOperationException("저장소 루트를 찾지 못함");
                var engine = new EngineClient(RepoPaths.ResolveEnginePath(root));
                string snap = DumpLocator.FindLatestEngineSnapshot(RepoPaths.ResolveDumpsRoot(root))
                              ?? Path.Combine(root, "engine", "data", "samples", "s1_anticheat_crash.json");
                var result = engine.CallTool("diagnose", new JsonObject { ["snapshot_path"] = snap });
                var vm = Models.ViewMap.FromDiagnose(result);
                text = $"OK snapshot={Path.GetFileName(Path.GetDirectoryName(snap) ?? snap)}/{Path.GetFileName(snap)} " +
                       $"layer={vm.LayerTop}({vm.LayerConfidencePct}%) cand1={vm.Candidates.FirstOrDefault()?.Label} " +
                       $"cands={vm.Candidates.Count} steps={vm.Steps.Count}";
            }
            catch (Exception ex)
            {
                code = 1;
                text = "FAIL " + ex.Message;
            }
            File.WriteAllText(outPath, text);
            Shutdown(code);
            return;
        }

        // --shot-ai <png> --open <스냅샷> [--answer <ce-ai ask --json 으로 저장한 결과>]: AI 설명 창을 화면 밖에서 그려 PNG 로 저장하고 종료
        // (자가 검수용 — 아무것도 보내지 않는다. --answer 가 있으면 그 답을 화면에 채운다.)
        int aiIdx = Array.IndexOf(e.Args, "--shot-ai");
        if (aiIdx >= 0 && aiIdx + 1 < e.Args.Length)
        {
            int oi = Array.IndexOf(e.Args, "--open"), ai = Array.IndexOf(e.Args, "--answer");
            string png = e.Args[aiIdx + 1];
            ShutdownMode = ShutdownMode.OnExplicitShutdown;
            try
            {
                var w = new AiWindow(Path.GetFullPath(e.Args[oi + 1]))
                {
                    WindowStartupLocation = WindowStartupLocation.Manual, Left = -16000, Top = 0, ShowActivated = false, ShowInTaskbar = false,
                };
                w.Loaded += async (_, _) =>
                {
                    // --raw (2026-12-04): 원본까지 보내기를 켠 모양 — 짧게 적고 되돌려 확인하는 시간을 기다린다
                    if (Array.IndexOf(e.Args, "--raw") >= 0) { w.chkRaw.IsChecked = true; await Task.Delay(6000); }
                    if (ai >= 0 && ai + 1 < e.Args.Length)
                    {
                        using var doc = System.Text.Json.JsonDocument.Parse(File.ReadAllText(e.Args[ai + 1]));
                        var root = doc.RootElement;
                        var answer = CrashAnalyzer.Ai.AiAnswer.Parse(root.GetProperty("answer").GetRawText());
                        string model = root.GetProperty("Model").GetString() ?? "";
                        long inTok = root.GetProperty("InputTokens").GetInt64(), outTok = root.GetProperty("OutputTokens").GetInt64();
                        // 2026-12-05: 원본을 골라 읽은 답(ce-ai ask 의 reads)이면 읽은 것과 실제 요금(요청 여러 번의 합)을 그대로 보인다
                        List<CrashAnalyzer.Ai.AiRead>? reads = root.TryGetProperty("reads", out var rd) && rd.ValueKind == System.Text.Json.JsonValueKind.Array
                            ? rd.EnumerateArray().Select(x => new CrashAnalyzer.Ai.AiRead(x.GetProperty("Tool").GetString() ?? "", x.GetProperty("input").GetString() ?? "",
                                                                                          x.GetProperty("Chars").GetInt32(), x.GetProperty("What").GetString() ?? "", "")).ToList()
                            : null;
                        double cost = root.TryGetProperty("CostUsd", out var cu) ? cu.GetDouble() : CrashAnalyzer.Ai.Pricing.CostUsd(model, inTok, outTok);
                        w.Show(new CrashAnalyzer.Ai.AiResult(answer is null ? "unparseable" : "ok", answer,
                            answer is null ? [] : CrashAnalyzer.Ai.AdviceCheck.Check(answer), model, inTok, outTok,
                            cost, root.GetProperty("Attempts").GetInt32(), null, reads));
                    }
                    // 2026-12-06: --note "<한 줄>" = "무엇을 하던 중이었나요" 칸, --known-fix <ce-ai known-fix --json 결과> = 알려진 해결책 찾기의 결과를 채운 모양
                    int ni = Array.IndexOf(e.Args, "--note"), ki = Array.IndexOf(e.Args, "--known-fix");
                    if (ni >= 0 && ni + 1 < e.Args.Length) w.txtNote.Text = e.Args[ni + 1];
                    if (ki >= 0 && ki + 1 < e.Args.Length)
                    {
                        using var kdoc = System.Text.Json.JsonDocument.Parse(File.ReadAllText(e.Args[ki + 1]));
                        var k = System.Text.Json.JsonSerializer.Deserialize<CrashAnalyzer.Ai.KnownFixResult>(kdoc.RootElement.GetProperty("result").GetRawText());
                        if (k is not null) w.ShowKnownFix(k);
                    }
                    await Task.Delay(1500);
                    w.SavePng(png);
                    Shutdown(0);
                };
                w.Show();
            }
            catch (Exception ex)
            {
                File.WriteAllText(png + ".error.txt", ex.ToString());
                Shutdown(1);
            }
            return;
        }

        // --shot-trace <png> --open <스냅샷> --loop <ce-exec 기록 폴더> [--preview] [--allow-ext] (2026-12-04): 원인 추적 · 조치 창을
        // 화면 밖에서 그려 PNG 로 저장하고 종료. 실행기를 부르지 않는다 — 이미 돈 한 바퀴의 loop.json 을 창이 그리는 그대로 보인다.
        int trIdx = Array.IndexOf(e.Args, "--shot-trace");
        if (trIdx >= 0 && trIdx + 1 < e.Args.Length)
        {
            int oi = Array.IndexOf(e.Args, "--open"), li = Array.IndexOf(e.Args, "--loop");
            string png = e.Args[trIdx + 1];
            ShutdownMode = ShutdownMode.OnExplicitShutdown;
            try
            {
                var w = new TraceFixWindow(Path.GetFullPath(e.Args[oi + 1]))
                {
                    WindowStartupLocation = WindowStartupLocation.Manual, Left = -16000, Top = 0, ShowActivated = false, ShowInTaskbar = false,
                };
                w.Loaded += async (_, _) =>
                {
                    w.ShowSaved(Path.GetFullPath(e.Args[li + 1]), preview: Array.IndexOf(e.Args, "--preview") >= 0,
                                allowExt: Array.IndexOf(e.Args, "--allow-ext") >= 0);
                    await Task.Delay(1200);
                    w.SavePng(png);
                    Shutdown(0);
                };
                w.Show();
            }
            catch (Exception ex)
            {
                File.WriteAllText(png + ".error.txt", ex.ToString());
                Shutdown(1);
            }
            return;
        }

        ShutdownMode = ShutdownMode.OnMainWindowClose;
        var win = new MainWindow();
        MainWindow = win;

        // --open <스냅샷경로>: 시작하자마자 해당 스냅샷 진단 (시연용)
        int openIdx = Array.IndexOf(e.Args, "--open");
        string? openPath = openIdx >= 0 && openIdx + 1 < e.Args.Length ? e.Args[openIdx + 1] : null;

        // --shot <png경로>: 화면 밖에서 창을 렌더해 PNG 저장 후 종료 (사용자 화면을 캡처하지 않는 자가 검수용)
        int shotIdx = Array.IndexOf(e.Args, "--shot");
        string? shotPath = shotIdx >= 0 && shotIdx + 1 < e.Args.Length ? e.Args[shotIdx + 1] : null;

        if (shotPath != null)
        {
            win.WindowStartupLocation = WindowStartupLocation.Manual;
            win.Left = -16000; win.Top = 0;
            win.ShowActivated = false;
            win.ShowInTaskbar = false;
        }
        // --rehearse <png> <txt>: 오프스크린에서 수집기 기동→크래시 자동 진단 시나리오 전체 검증
        int rhIdx = Array.IndexOf(e.Args, "--rehearse");
        if (rhIdx >= 0 && rhIdx + 2 < e.Args.Length)
        {
            win.WindowStartupLocation = WindowStartupLocation.Manual;
            win.Left = -16000; win.Top = 0;
            win.ShowActivated = false;
            win.ShowInTaskbar = false;
            win.SuppressDialogs = true;
            string png = e.Args[rhIdx + 1], txt = e.Args[rhIdx + 2];
            win.Loaded += (_, _) => win.StartRehearse(png, txt);
            win.Show();
            return;
        }

        // --record-demo <marker.txt>: 촬영용 — 고정 위치·최상위 창에서 수집 시작→로그 탭을 자동 수행,
        // 크래시 자동 진단이 끝나면 marker 파일을 써서 외부 녹화 스크립트(tools/record-demo.ps1)에 알린다.
        int rdIdx = Array.IndexOf(e.Args, "--record-demo");
        if (rdIdx >= 0)
        {
            string marker = rdIdx + 1 < e.Args.Length
                ? e.Args[rdIdx + 1]
                : Path.Combine(Path.GetTempPath(), "crashui_demo_marker.txt");
            win.WindowStartupLocation = WindowStartupLocation.Manual;
            win.Left = 60; win.Top = 60; win.Width = 1600; win.Height = 900;
            win.Topmost = true; // 녹화 영역에 다른 창이 끼어들지 않도록
            win.Loaded += (_, _) => win.StartRecordDemo(marker);
            win.Show();
            return;
        }

        if (openPath != null)
            win.Loaded += (_, _) => win.OpenSnapshotOnStartup(openPath);
        // --page <main|bb|progress> (2026-12-04): --shot 과 같이 — 그 페이지를 띄운 뒤 그린다
        int pageIdx = Array.IndexOf(e.Args, "--page");
        string? shotPage = pageIdx >= 0 && pageIdx + 1 < e.Args.Length ? e.Args[pageIdx + 1] : null;
        if (shotPath != null)
            win.Loaded += async (_, _) =>
            {
                await Task.Delay(3500); // 진단·레이아웃 완료 대기
                if (shotPage != null) { win.ShowPageForShot(shotPage); await Task.Delay(800); }
                win.SaveWindowPng(shotPath);
                Shutdown(0);
            };
        win.Show();
    }
}
