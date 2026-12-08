// 하드웨어 · 커널 층의 사고를 다시 켠 뒤에 보이는 한 번짜리 시연 (2026-12-09, 정태웅: "하드웨어적인 크래시도 잡을 수 있다면, 시연하고 싶음" ·
// "관리자 권한 보유 및 재부팅해도 유지됨").
//   전원 차단: 발표자가 테스트컴의 플러그를 뽑거나(또는 전원 버튼을 4초) → 다시 켬
//   블루스크린: Microsoft 의 시험 도구 NotMyFault(Sysinternals)로 커널 드라이버 오류를 일으킴(관리자) → Windows 가 스스로 다시 켬
// 다시 켠 뒤 Hardware-After-Reboot.bat → 이 화면: 수집기를 켜면 이번 부팅 뒤의 Windows 기록(Kernel-Power 41 · BugCheck)을 다시 읽어 기록을 만든다(boot replay).
// 한계(화면에도 적는다): 수집기의 메모리 링버퍼(앞 5분)는 전원과 함께 사라진다 — 남는 것은 Windows 가 디스크에 적어 둔 기록뿐이다.
using System.IO;
using System.Threading.Tasks;
using System.Windows;

namespace CrashAnalyzer.UI;

public partial class MainWindow
{
    private async void StartAfterReboot()
    {
        try { await AfterRebootAsync(); }
        catch (Exception ex) { SetStatus("다시 켠 뒤의 검진을 진행하지 못했어요: " + ex.Message); LoopNote("ERROR " + ex); }
    }

    private async Task AfterRebootAsync()
    {
        if (_demoRunning || _loopActive || _autoPlay || _godotRepeat) return;
        if (_collector is null || _engine is null || _session is null) { LoopFinishedCli("FAIL 엔진 · 수집기가 준비되지 않음", 1); return; }
        _loopActive = true;
        _demoRunning = true;
        btnDemoFault.IsEnabled = false;
        string end = "다시 켠 뒤의 검진을 멈췄어요.";
        int code = 1;
        StationBegin("after-reboot", "전원 차단 · 블루스크린 — 다시 켠 뒤");
        try
        {
            BeginLoopBand();
            OnNavMain(this, new RoutedEventArgs());
            _autoPlay = true;
            btnAutoPlay.Content = "■ 자동 진행 멈추기";
            _loopRound = 1;
            RoundBegin("다시 켠 뒤 수집기가 이번 부팅의 Windows 기록을 읽음");
            DateTime boot = DateTime.Now - TimeSpan.FromMilliseconds(Environment.TickCount64);

            // ① 문제: 이 PC 는 방금 다시 켜졌다
            LoopStage(1, $"① 문제 — 이 PC 는 {boot:HH:mm:ss} 에 다시 켜졌습니다(전원 차단 또는 블루스크린 뒤)",
                      "전원이 끊기거나 블루스크린이 나면 그 순간 PC 의 모든 프로그램이 멈춰요 — 수집기의 메모리(앞 5분 링버퍼)도 같이 사라져요.");
            T(1, "Windows", $"이번 부팅 시각 {boot:yyyy-MM-dd HH:mm:ss}", "raw");
            T(1, "한계", "수집기의 메모리 기록(앞 5분)은 전원과 함께 사라졌어요 — 남는 것은 Windows 가 디스크에 적어 둔 기록뿐이에요", "dim");
            if (!await AutoWait(AutoStepMs)) return;

            // ② 탐지: 수집기를 켜면 이번 부팅 뒤의 41 · BugCheck 를 다시 읽는다
            string? before = _sourcePath;
            chkAutoDiagnose.IsChecked = true;
            _demoExpectUntil = DateTime.Now.AddSeconds(240);
            LoopStage(2, "② 탐지 — 수집기를 켜면 이번 부팅 뒤의 Windows 기록(Kernel-Power 41 · BugCheck)을 다시 읽어요",
                      "사람이 누를 것은 없어요. 수집기가 그 기록을 사고로 표시하고, 그 시각의 기록을 저장해요.");
            if (!_collector.IsRunning)
            {
                OnCollectorStart(this, new RoutedEventArgs());
                if (!_collector.IsRunning) { end = "수집기를 켜지 못했어요."; return; }
            }
            else T(2, "수집기", "수집기가 이미 켜져 있어요 — 이번 부팅의 기록은 수집기를 처음 켤 때 읽어요. 앱을 닫고 다시 여세요", "bad");
            int rec = await LoopWaitRecord(before, timeoutSec: 150, symptom: "unexpected_reboot");
            if (rec < 0) return;
            if (rec == 0) { end = "이번 부팅 뒤에 전원 차단 · 블루스크린 기록이 없어요(정상 종료였거나, 수집기가 이미 읽어 둔 것)."; RoundEnd(false, end); return; }
            chkAutoDiagnose.IsChecked = false;
            BringToFront();
            TraceKernelMinidump();

            // ③ 진단 + AI
            var cands = CandidatesNow();
            string top = cands.Count > 0 ? CandidateName(Str(cands[0]?["id"])) : "(후보 없음)";
            double topPct = cands.Count > 0 ? Num(cands[0]?["probability"]) * 100 : 0;
            LoopStage(3, $"③ 진단 — 1순위: {ShortName(top)} {topPct:0}%", "엔진이 층(소프트웨어 · 드라이버 · 하드웨어)부터 가려요.");
            TraceDiagnosis();
            RoundSet(top: $"{ShortName(top)} {topPct:0}%");
            if (!await AutoWait(AutoStepMs + 1000)) return;
            if (!await StationAiAsync(null, null)) return;

            // ④ 조치: 하드웨어 · 커널 층은 안내만(수준 3 · 4)
            string label = Str(_view?["next_check"]?["label"]), target = Str(_view?["next_check"]?["target"]), automation = Str(_view?["next_check"]?["action"]?["automation"]);
            LoopStage(4, $"④ 조치 — 엔진의 첫 점검: {label}" + (target.Length > 0 ? " → " + target : ""),
                      "전원 · 부품 · 커널 드라이버는 자동으로 고치지 않아요 — 수준 3(드라이버 변경 · 명시적 승인) · 수준 4(사람이 직접)의 안내만 해요.");
            T(4, "엔진", $"첫 점검 '{label}' — 조치 {(automation.Length > 0 ? automation : "(사람이 직접)")}", "raw");
            // 2026-12-09: 1순위(예: myfault.sys)와 첫 점검(예: 전원)이 다를 때 왜 그런지 보이게 — 엔진의 점검 순서를 그대로 적는다
            if (_diag?["plan"]?["steps"] is System.Text.Json.Nodes.JsonArray steps && steps.Count > 1)
            {
                T(4, "까닭", "엔진은 점검을 '해결까지 드는 시간의 기댓값'이 가장 짧은 순서로 늘어놓아요 — 1순위의 점검이 오래 걸리면, 몇 분짜리 점검으로 다른 후보를 먼저 지워요", "dim");
                for (int i = 0; i < steps.Count && i < 3; i++)
                    T(4, "순서", $"{i + 1}. {Str(steps[i]?["label"])} → {Str(steps[i]?["target"])} · 덮는 몫 {Num(steps[i]?["covered_probability"]) * 100:0}% · {Num(steps[i]?["cost_seconds"]) / 60:0.#}분", "raw");
            }
            T(4, "안내", "하드웨어 · 커널 층의 조치는 이 시연에서 실행하지 않아요(수준 3 은 승인 전 호출 불가 · 수준 4 는 안내만)", "dim");
            RoundSet(action: "안내만(수준 3 · 4)");
            if (!await AutoWait(AutoStepMs + 1000)) return;

            // ⑤ 확인
            LoopStage(5, "⑤ 확인 — 다시 켠 뒤 수집기는 정상으로 기록 중이에요", "같은 일이 또 생기면 다음 부팅 때 같은 방식으로 기록돼요. 블루스크린이면 Windows 의 미니덤프(C:\\Windows\\Minidump)도 남아요.");
            string mini = @"C:\Windows\Minidump";
            try
            {
                var latest = Directory.Exists(mini) ? new DirectoryInfo(mini).GetFiles("*.dmp").OrderByDescending(f => f.LastWriteTime).FirstOrDefault() : null;
                T(5, "Windows", latest is { } f && f.LastWriteTime >= boot.AddMinutes(-10) ? $"미니덤프 {f.Name} ({f.Length / 1024} KB · {f.LastWriteTime:HH:mm:ss})" : "이번 사고의 미니덤프 없음(전원 차단이면 정상)", "raw");
            }
            catch (Exception) { T(5, "Windows", "미니덤프 폴더를 읽지 못했어요(관리자 권한 필요할 수 있음)", "dim"); }
            RoundSet(verified: "다시 켠 뒤 정상 기록");
            _loopStage = 6;
            TraceNow(6);
            T(6, "원복", "바꾼 것이 없어 되돌릴 것도 없어요(조치는 안내만 했어요)", "dim");
            LoopShot("r1-5-확인");
            end = "다시 켠 뒤의 검진 끝 — 수집기가 이번 부팅의 Windows 기록으로 사고를 기록했고, 엔진과 AI 가 진단했어요.";
            code = 0;
            RoundEnd(true, "진단 완료");
        }
        catch (Exception ex)
        {
            end = "다시 켠 뒤의 검진을 진행하지 못했어요: " + ex.Message;
            LoopNote("ERROR " + ex);
        }
        finally
        {
            _loopActive = false;
            _demoRunning = false;
            btnDemoFault.IsEnabled = true;
            chkAutoDiagnose.IsChecked = true;
            StopAutoPlay(end);
            StationEnd();
            LoopFinishedCli((code == 0 ? "OK " : "STOP ") + end, code);
            StationForgetLog();
        }
    }

    /// <summary>수집기가 기록에 넣은 블루스크린 미니덤프의 판독(minidumps[] 또는 읽지 못한 까닭)을 ② 칸에 옮긴다 (2026-12-09).</summary>
    private void TraceKernelMinidump()
    {
        try
        {
            if (_sourcePath is null || System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(_sourcePath)) is not System.Text.Json.Nodes.JsonNode s) return;
            if (s["minidumps"] is System.Text.Json.Nodes.JsonArray rows && rows.Count > 0)
                foreach (var r in rows)
                {
                    string mod = Str(r?["faulting_module"]);
                    T(2, "수집기", $"미니덤프 판독 — 블루스크린 코드 {Str(r?["bugcheck"])}" + (mod.Length > 0 ? $" · 원인 드라이버 {mod}" : " · 원인 드라이버 모름")
                        + (Str(r?["note"]) is { Length: > 0 } n ? $" ({n})" : ""), mod.Length > 0 ? "head" : "raw");
                }
            else if (s["minidump_status"] is System.Text.Json.Nodes.JsonNode ms)
                T(2, "수집기", "미니덤프 못 읽음 — " + Str(ms["reason"]), "dim");
        }
        catch (Exception) { /* 기록을 읽지 못하면 적지 않는다 */ }
    }
}
