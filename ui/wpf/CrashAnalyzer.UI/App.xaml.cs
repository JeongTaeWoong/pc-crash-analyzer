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

        // --demo-loop <chrome|msedge|whale|brave|godot|godot-editor> [--rounds N] [--demo-log <txt>] [--demo-shots <폴더>] [--step] [--step-hold <초>] [--plan-only] (2026-12-06):
        // --plan-only(브라우저): ④에서 실행기의 계획(plan — 아무것도 끝내지 않는다)만 받아 "무엇이 대상이 되는가"를 기록하고 끝낸다. 발표 PC 에서 먼저 해 보는 리허설.
        // 반복 시연(문제 → 탐지 → 진단 → 조치 → 해결 → 원복)을 시작 확인 창 없이 돌리고, 끝나면 기록을 남기고 닫는다 — 리허설 · 자가 검수용.
        // 이 인자를 준 것이 조치 수준(Lv1)을 고른 것이다. 창은 화면에 그대로 뜬다(브라우저도 실제로 켜진다).
        // --no-ai (2026-12-09): 스테이션의 AI 단계(AI 진단 · 웹에서 고친 판 찾기)를 끈다
        if (Array.IndexOf(e.Args, "--no-ai") >= 0) CrashAnalyzer.UI.MainWindow.StationAiOff = true;
        // --ai-model <모델 ID> (2026-12-09): 스테이션의 AI 단계에 쓸 모델(기본 claude-haiku-5-5)
        if (Array.IndexOf(e.Args, "--ai-model") is var amIdx && amIdx >= 0 && amIdx + 1 < e.Args.Length)
            Environment.SetEnvironmentVariable("CE_STATION_AI_MODEL", e.Args[amIdx + 1]);
        int dlIdx = Array.IndexOf(e.Args, "--demo-loop");
        if (dlIdx >= 0 && dlIdx + 1 < e.Args.Length)
        {
            string what = e.Args[dlIdx + 1];
            int ri = Array.IndexOf(e.Args, "--rounds"), gi = Array.IndexOf(e.Args, "--demo-log"), si = Array.IndexOf(e.Args, "--demo-shots");
            int rounds = ri >= 0 && ri + 1 < e.Args.Length && int.TryParse(e.Args[ri + 1], out int rn) ? rn : 2;
            string? log = gi >= 0 && gi + 1 < e.Args.Length ? Path.GetFullPath(e.Args[gi + 1]) : null;
            string? shots = si >= 0 && si + 1 < e.Args.Length ? Path.GetFullPath(e.Args[si + 1]) : null;
            bool stepMode = Array.IndexOf(e.Args, "--step") >= 0, planOnly = Array.IndexOf(e.Args, "--plan-only") >= 0;
            // --step-hold <초>: 단계마다 멈췄다가 그 시간이 지나면 스스로 넘어간다(사람 없이 돌릴 때 · 멈춤의 자가 검수). 주면 --step 도 켠 것으로 본다.
            int hi = Array.IndexOf(e.Args, "--step-hold");
            int holdSec = hi >= 0 && hi + 1 < e.Args.Length && int.TryParse(e.Args[hi + 1], out int hs) ? Math.Clamp(hs, 1, 600) : 0;
            if (holdSec > 0) { stepMode = true; win.AutoStepHoldMs = holdSec * 1000; }
            // --demo-area <가로>x<세로>: 그 크기의 화면인 것처럼 창을 놓는다(발표 컴퓨터의 화면 크기로 미리 보기 — 예: 1920x1040)
            int ai = Array.IndexOf(e.Args, "--demo-area");
            if (ai >= 0 && ai + 1 < e.Args.Length && e.Args[ai + 1].Split('x') is { Length: 2 } wh
                && double.TryParse(wh[0], out double aw) && double.TryParse(wh[1], out double ah) && aw >= 800 && ah >= 600)
            {
                var wa = SystemParameters.WorkArea;
                win.DemoArea = new Rect(wa.Left, wa.Top, Math.Min(aw, wa.Width), Math.Min(ah, wa.Height));
                win.WindowStartupLocation = WindowStartupLocation.Manual;
                win.Left = wa.Left; win.Top = wa.Top;
                win.Width = Math.Min(win.Width, win.DemoArea.Value.Width); win.Height = Math.Min(win.Height, win.DemoArea.Value.Height);
            }
            win.SuppressDialogs = true;
            // --station 을 같이 주면: 막힌 바퀴에서 서지 않고 적은 뒤 새 바퀴로(스테이션 방식의 자가 검수 — 바퀴 수를 정해 돌리고 닫는다)
            bool stationCheck = Array.IndexOf(e.Args, "--station") >= 0;
            win.Loaded += async (_, _) =>
            {
                await Task.Delay(2500);   // 엔진 연결 · 첫 화면
                win.StartDemoLoopFromCli(what, rounds, log, shots, stepMode, planOnly, stationCheck);
            };
            win.Show();
            return;
        }

        // --station <chrome|msedge|whale|brave|godot|godot-editor|hang> [--rounds N] [--demo-log <txt>] [--step] [--demo-area WxH] (2026-12-06 밤):
        // 테스트컴에서 케이스 하나를 사람 없이 계속 돌린다(발표 내내 — 막바지에 찾아가서 멈추고 보여 준다). 시작 확인 창은 한 번 뜬다 —
        // 거기서 [예]를 누르는 것이 조치 수준(Lv1)을 고르는 것이다. 멈출 때까지 돌고, 멈춰도 앱은 닫지 않는다(바퀴 기록을 볼 수 있게).
        int stIdx = Array.IndexOf(e.Args, "--station");
        if (stIdx >= 0 && stIdx + 1 < e.Args.Length && !e.Args[stIdx + 1].StartsWith("--"))
        {
            string what = e.Args[stIdx + 1];
            int ri = Array.IndexOf(e.Args, "--rounds"), gi = Array.IndexOf(e.Args, "--demo-log");
            int rounds = ri >= 0 && ri + 1 < e.Args.Length && int.TryParse(e.Args[ri + 1], out int rn) ? rn : 0;
            string? log = gi >= 0 && gi + 1 < e.Args.Length ? Path.GetFullPath(e.Args[gi + 1]) : null;
            bool stepMode = Array.IndexOf(e.Args, "--step") >= 0;
            int ai = Array.IndexOf(e.Args, "--demo-area");
            if (ai >= 0 && ai + 1 < e.Args.Length && e.Args[ai + 1].Split('x') is { Length: 2 } wh
                && double.TryParse(wh[0], out double aw) && double.TryParse(wh[1], out double ah) && aw >= 800 && ah >= 600)
            {
                var wa = SystemParameters.WorkArea;
                win.DemoArea = new Rect(wa.Left, wa.Top, Math.Min(aw, wa.Width), Math.Min(ah, wa.Height));
            }
            win.Loaded += async (_, _) =>
            {
                await Task.Delay(2500);   // 엔진 연결 · 첫 화면
                win.StartStationFromCli(what, rounds, log, stepMode);
            };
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
