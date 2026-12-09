// 추적 화면 (2026-12-07 정태웅: "프로그램만 돌아가는게 아니라 … 어떤 로그와 판단로직을 통해 오류를 추적하고 판단을 내리고 조치를 취하는것이 보여져야").
// 반복 시연 동안 검진 화면 위에 여섯 칸(① 문제 → ⑥ 원복)을 펴고, 칸마다 그 단계에서 실제로 오간 것을 쌓는다:
//   ① 실제로 실행한 명령과 프로세스의 종료 코드   ② 수집기가 받은 Windows 기록 · 표시 · 저장(수집기 출력 원문에서)
//   ③ 엔진이 낸 층 · 후보 순위 · 후보마다의 근거와 점수 · 첫 점검을 고른 까닭(diagnosis.json 그대로)
//   ④ 실행기가 적은 원복 지점과 한 일   ⑤ 다시 재거나 다시 실행해 본 결과   ⑥ 원복
// 여기서는 아무것도 판단하지 않는다 — 다른 곳(수집기 · 엔진 · 실행기)이 낸 것을 옮겨 적을 뿐이다. 사용자 폴더 경로는 적지 않는다(폴더 이름만).
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Media;
using CrashAnalyzer.UI.Models;

namespace CrashAnalyzer.UI;

public sealed class TraceLine
{
    public string Tag { get; init; } = "";
    public string Text { get; init; } = "";
    public Brush TagBack { get; init; } = Brushes.Transparent;
    public Brush Fore { get; init; } = Brushes.Black;
    public FontFamily Font { get; init; } = new("Malgun Gothic");
    public FontWeight Weight { get; init; } = FontWeights.Normal;
}

public sealed class TraceStage : INotifyPropertyChanged
{
    public string Title { get; init; } = "";
    public string Question { get; init; } = "";
    public ObservableCollection<TraceLine> Lines { get; } = new();
    private string _state = "wait";   // wait · now · done · fail
    public string State
    {
        get => _state;
        set
        {
            _state = value;
            foreach (string n in new[] { nameof(StateText), nameof(StateBrush), nameof(Back), nameof(Edge), nameof(EdgeWidth), nameof(TitleBrush) })
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(n));
        }
    }
    public string StateText => _state switch { "now" => "● 지금", "done" => "✓ 끝남", "fail" => "✕ 막힘", "info" => "", _ => "대기" };
    public Brush StateBrush => _state switch { "now" => Ui.Accent, "done" => Ui.DimFg, "fail" => Ui.Hex("#B4232A"), _ => Ui.FaintFg };
    public Brush Back => _state == "now" ? Ui.AccentSoft : Brushes.White;
    public Brush Edge => _state switch { "now" => Ui.Accent, "fail" => Ui.Hex("#B4232A"), _ => Ui.Track };
    public Thickness EdgeWidth => new(_state is "now" or "fail" ? 2 : 1);
    public Brush TitleBrush => _state == "wait" ? Ui.FaintFg : Ui.StrongFg;
    public Brush BackInfo => Ui.Hex("#F4F6F5");
    public event PropertyChangedEventHandler? PropertyChanged;
}

public partial class MainWindow
{
    private readonly ObservableCollection<TraceStage> _trace = new();
    private bool _traceOn;          // 이번 바퀴를 추적 화면에 적는 중
    private int _traceStage;        // 지금 칸(칸 번호 1~7 — 단계 번호가 아니다. Card() 로 바꾼다)
    private bool _traceAi;          // AI 단계 동안: 띠가 바뀌어도 AI 칸에 적는다

    /// <summary>AI 칸(③ 엔진의 진단과 ④ 조치 사이 — 2026-12-09). T · TraceNow 에 단계 번호 대신 준다.</summary>
    private const int AiCard = 100;

    /// <summary>띠의 단계 번호(1~6)를 칸 번호로: ①②③ 은 그대로, AI 칸이 4, ④⑤⑥ 은 5 · 6 · 7. 8 은 요약 칸.</summary>
    private static int Card(int stage) => stage == AiCard ? 4 : stage >= 4 ? stage + 1 : stage;
    private static readonly FontFamily TraceMono = new("Consolas, D2Coding, Malgun Gothic");

    private static readonly (string Title, string Question)[] TraceCards =
    {
        ("① 문제 발생", "무슨 일이 일어났나 — 실제 프로그램을 실제로 실행한다"),
        ("② 탐지", "어떻게 알았나 — 수집기(블랙박스)가 받은 것 · 저장한 것"),
        ("③ 진단 · 엔진", "왜 그렇게 판단했나 — 규칙 엔진의 후보 순위와 근거 · 점수 (인터넷 없음 · 요금 0)"),
        ("③+ AI · 웹", "AI(Claude)가 같은 기록을 다시 보고, 웹에서 알려진 버그와 고친 판을 찾는다"),
        ("④ 조치", "무엇을 했나 — 고른 조치 수준 안에서, 원복 지점을 먼저 적고"),
        ("⑤ 해결 확인", "정말 나았나 — 다시 실행하거나 다시 재서 확인"),
        ("⑥ 원복", "되돌리기 — 적어 둔 원복 지점대로. 그러면 문제가 다시 생긴다"),
        ("이번 바퀴", "걸린 시간 · 판단 셋(엔진 · AI · 웹)의 요약 · AI 요금"),
    };

    /// <summary>새 바퀴: 여섯 칸을 비우고 추적 화면을 편다.</summary>
    private void TraceStart()
    {
        _trace.Clear();
        foreach (var (title, question) in TraceCards) _trace.Add(new TraceStage { Title = title, Question = question });
        icTrace.ItemsSource = _trace;
        _traceOn = true;
        _traceStage = 0;
        _traceAi = false;
        _sumEngine = _sumAi = _sumWeb = "";
        _roundAiUsd = 0;
        _trace[^1].State = "info";
        TraceSummary();
        txtTraceTitle.Text = $"{_stationCase} — {_loopRound}바퀴째 추적" + (_roundsDone > 0 ? $"  (지난 바퀴: {StationTally()})" : "");
        TraceShowPage(true);
        TraceNow(1);
    }

    /// <summary>지금 칸을 옮긴다. 앞 칸들은 '끝남'.</summary>
    private void TraceNow(int stage)
    {
        if (_traceAi) stage = AiCard;
        if (!_traceOn || stage < 1) return;
        stage = Card(stage);
        if (stage >= _trace.Count || stage <= _traceStage) return;   // 앞으로만 간다(AI 칸 뒤에 ③ 의 띠가 다시 와도 되돌아가지 않는다)
        _traceStage = stage;
        for (int i = 0; i < _trace.Count - 1; i++)
        {
            if (_trace[i].State == "fail") continue;
            _trace[i].State = i + 1 < stage ? "done" : i + 1 == stage ? "now" : "wait";
        }
    }

    /// <summary>칸에 한 줄. stage 0 = 지금 칸. tone: raw(원문 — 고정폭) · good · bad · dim · head.</summary>
    private void T(int stage, string tag, string text, string tone = "")
    {
        if (!_traceOn || string.IsNullOrWhiteSpace(text)) return;
        if (_traceAi && stage > 0 && stage != 8) stage = AiCard;
        stage = stage <= 0 ? Math.Max(1, _traceStage) : stage == 8 ? 8 : Card(stage);
        if (stage > _trace.Count) return;
        Brush tagBack = tag switch
        {
            "Windows" => Ui.Hex("#2B5FA8"), "수집기" => Ui.Hex("#0B7A55"), "엔진" => Ui.Hex("#6D4FC4"), "실행기" => Ui.Hex("#C97A2B"),
            "사용자" => Ui.Hex("#8A5300"), "결과" => Ui.Hex("#17201B"),
            "AI" or "비교" => Ui.Hex("#B5477E"), "검색" or "읽음" or "출처" or "웹" => Ui.Hex("#1F7A8C"), _ => Ui.Hex("#6B7770"),
        };
        var lines = _trace[stage - 1].Lines;
        if (lines.Count > 0 && lines[^1].Text == text && lines[^1].Tag == tag) return;   // 같은 줄을 두 번 적지 않는다
        lines.Add(new TraceLine
        {
            Tag = tag, Text = text.Length > 260 ? text[..257] + "…" : text, TagBack = tagBack,
            Fore = tone switch { "good" => Ui.Hex("#0B6B3A"), "bad" => Ui.Hex("#B4232A"), "dim" => Ui.DimFg, _ => Ui.StrongFg },
            Font = tone == "raw" ? TraceMono : new FontFamily("Malgun Gothic"),
            Weight = tone is "head" or "good" or "bad" ? FontWeights.SemiBold : FontWeights.Normal,
        });
        while (lines.Count > 40) lines.RemoveAt(0);
    }

    /// <summary>이번 바퀴가 막혔다: 지금 칸을 '막힘'으로 두고 까닭을 적는다.</summary>
    private void TraceFail(string why)
    {
        if (!_traceOn || _traceStage < 1) return;
        _trace[_traceStage - 1].Lines.Add(new TraceLine { Tag = "결과", Text = "이 바퀴는 여기서 막혔어요 — " + why, TagBack = Ui.Hex("#17201B"), Fore = Ui.Hex("#B4232A"),
                                                         Font = new FontFamily("Malgun Gothic"), Weight = FontWeights.SemiBold });
        _trace[_traceStage - 1].State = "fail";
        TraceSummary();
    }

    private void TraceSolved()
    {
        if (!_traceOn) return;
        for (int i = 0; i < _trace.Count && i < 6; i++) if (_trace[i].State != "fail") _trace[i].State = "done";
        TraceSummary();
    }

    private string _sumEngine = "", _sumAi = "", _sumWeb = "";
    private double _roundAiUsd;

    /// <summary>요약 칸을 다시 쓴다: 바퀴 · 걸린 시간 · 엔진 · AI · 웹의 판단 · 요금.</summary>
    private void TraceSummary()
    {
        if (!_traceOn || _trace.Count < 8) return;
        var l = _trace[7].Lines;
        l.Clear();
        void Add(string tag, string text, string tone = "")
            => l.Add(new TraceLine { Tag = tag, Text = text, TagBack = Ui.Hex("#6B7770"), Fore = tone == "dim" ? Ui.DimFg : Ui.StrongFg,
                                     Font = new FontFamily("Malgun Gothic"), Weight = tone == "head" ? FontWeights.SemiBold : FontWeights.Normal });
        Add("바퀴", $"{_loopRound}바퀴째 · {(DateTime.Now - _roundStartedAt).TotalSeconds:0}초 지남" + (_roundsDone > 0 ? $" · 지난 바퀴 {StationTally()}" : ""), "head");
        if (_sumEngine.Length > 0) Add("엔진", _sumEngine);
        if (_sumAi.Length > 0) Add("AI", _sumAi);
        if (_sumWeb.Length > 0) Add("웹", _sumWeb);
        Add("요금", $"이번 바퀴 AI {_roundAiUsd:0.000} 달러 · 이 스테이션 누계 {_stationAiUsd:0.00} 달러 (엔진은 0)", "dim");
    }

    /// <summary>칸에 줄이 더해져 넘치면 맨 아래(가장 새 줄)를 보인다. 사람이 위로 올려 읽는 중이면 그대로 둔다.</summary>
    private void OnTraceScroll(object sender, System.Windows.Controls.ScrollChangedEventArgs e)
    {
        // ③ 진단은 맨 위(1순위와 그 근거)가 중요하다 — 그 칸은 내리지 않는다
        if (e.ExtentHeightChange > 0 && sender is System.Windows.Controls.ScrollViewer sv && !_autoPaused
            && sv.DataContext is TraceStage st && !st.Title.StartsWith("③ 진단", StringComparison.Ordinal)) sv.ScrollToEnd();
    }

    private void OnTraceToggle(object sender, RoutedEventArgs e)
    {
        TraceShowPage(false);
    }

    /// <summary>추적 화면은 창의 폭을 다 쓴다(오른쪽 '지금 할 점검' 칸을 접는다). 접으면 평소 화면으로.</summary>
    private void TraceShowPage(bool show)
    {
        pageTrace.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        pnlRight.Visibility = show ? Visibility.Collapsed : Visibility.Visible;
        System.Windows.Controls.Grid.SetColumnSpan(pnlLeft, show ? 2 : 1);
        btnTraceShow.Visibility = show || _trace.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
    }

    private void OnTraceShow(object sender, RoutedEventArgs e)
    {
        if (_trace.Count == 0) return;
        TraceShowPage(true);
    }

    // ─── ② 수집기 출력 원문에서 ───

    /// <summary>수집기가 표준 출력에 낸 줄 가운데 탐지에 해당하는 것([trigger] · [mark] · [dump] · [config])을 ② 칸에 옮긴다.</summary>
    private void TraceCollectorLine(string line)
    {
        if (!_traceOn) return;
        try
        {
            if (line.StartsWith("[trigger] ", StringComparison.Ordinal) && JsonNode.Parse(line[10..]) is JsonNode t)
            {
                string kind = Str(t["kind"]), proc = Str(t["processName"]);
                if (t["suppressed"]?.GetValue<bool>() == true)
                {
                    T(2, "수집기", $"뒤따라 온 기록 {kind}({proc}) → 따로 저장하지 않음: {Str(t["reason"])}", "dim");
                    return;
                }
                string what = kind switch
                {
                    "crash-1000" => "Windows 오류 기록 'Application Error'(ID 1000)", "hang-1002" => "Windows 기록 'Application Hang'(ID 1002)",
                    "power-41" => "Windows 기록 'Kernel-Power'(ID 41 — 정상 종료 없이 다시 켜짐)", "bsod-41" => "Windows 기록 'Kernel-Power'(ID 41 — 블루스크린 코드 있음)",
                    "bsod-1001" => "Windows 기록 'BugCheck'(ID 1001 — 블루스크린)",
                    _ => "자동 감지 " + kind,
                };
                T(2, "Windows", $"{what} — 프로그램 {proc}" + (Str(t["exceptionCode"]) is { Length: > 0 } ec ? $" · 예외 코드 0x{ec}" : "") + (t["pid"] is JsonNode pid ? $" · pid {pid}" : ""), "raw");
                T(2, "수집기", kind is "power-41" or "bsod-41" or "bsod-1001"
                    ? "수집기를 켤 때 이번 부팅 뒤의 기록을 다시 읽어 받았어요 → 스스로 표시(사람이 누른 것이 없어요)" + (Str(t["note"]) is { Length: > 0 } nn ? " — " + nn : "")
                    : "그 기록을 구독하고 있다가 받았어요 → 스스로 표시(사람이 누른 것이 없어요)", "head");
            }
            else if (line.StartsWith("[mark] ", StringComparison.Ordinal))
            {
                string rest = line[7..];
                int sp = rest.IndexOf(' ');
                T(2, "수집기", $"표시 시각 {(sp > 0 ? rest[..sp] : rest)} — 그 앞 5분은 이미 메모리(링버퍼)에 있고, 뒤 30초를 더 모은 뒤 디스크에 씁니다", "raw");
            }
            else if (line.StartsWith("[dump] ", StringComparison.Ordinal) && JsonNode.Parse(line[7..]) is JsonNode d)
            {
                string dir = Path.GetFileName(Str(d["dir"]).TrimEnd('\\', '/'));
                T(2, "수집기", $"저장: {dir} · 이벤트 {d["events"]}건" + (d["significance"] is JsonNode s ? $" · 유의성 {s}" : ""), "raw");
            }
            else if (line.StartsWith("[config] ", StringComparison.Ordinal) && line.Contains("repeatOk", StringComparison.Ordinal))
                T(2, "수집기", "반복 시연 동안 이 프로그램만 '같은 프로그램 1시간 6건' 기록 상한에서 뺌", "dim");
        }
        catch (Exception) { /* 원문을 읽지 못하면 적지 않는다 */ }
    }

    // ─── ③ 엔진의 진단(diagnosis.json)에서 ───

    /// <summary>열려 있는 진단을 ③ 칸에 옮긴다: 증상 · 층 · 후보 1~3순위와 근거 · 점수 · 첫 점검과 그 까닭.</summary>
    private void TraceDiagnosis()
    {
        if (!_traceOn || _diag is not JsonNode d) return;
        try
        {
            T(3, "엔진", $"기록 {Str(d["snapshot_id"])} 을 읽음 — 증상 {Ui.SymptomKo(Str(d["symptom"]))}" + (Str(d["target_process"]) is { Length: > 0 } tp ? $" · 대상 {tp}" : " · 대상은 알려 주지 않음"), "raw");
            if (d["layer"]?["probability"] is JsonNode lp)
                T(3, "엔진", $"층: 소프트웨어 {Num(lp["SW"]) * 100:0}% · 드라이버 {Num(lp["DRIVER"]) * 100:0}% · 하드웨어 {Num(lp["HW"]) * 100:0}%"
                    + (d["layer"]?["evidence"] is JsonArray le && le.Count > 0 ? " ← " + Str(le[0]?["detail"]) : ""));
            if (d["candidates"] is JsonArray cands)
            {
                for (int i = 0; i < cands.Count && i < 3; i++)
                {
                    JsonNode? c = cands[i];
                    var ev = c?["evidence"] as JsonArray;
                    if (i > 0)
                    {
                        // 2 · 3순위는 한 줄로: 왜 후보에 올랐는지 하나만
                        T(3, "엔진", $"{i + 1}순위 {Num(c?["probability"]) * 100:0}%  {Str(c?["label"])}" + (ev is { Count: > 0 } ? $" ← {Str(ev[0]?["detail"])}" : ""));
                        continue;
                    }
                    T(3, "엔진", $"1순위 {Num(c?["probability"]) * 100:0}%  {Str(c?["label"])}  (후보 {cands.Count}개 가운데 · 규칙 기반 · 인터넷 없음 · 요금 0)", "head");
                    _sumEngine = $"1순위 {ShortName(Str(c?["label"]))} {Num(c?["probability"]) * 100:0}%";
                    if (ev != null)
                        for (int k = 0; k < ev.Count && k < 3; k++)
                            T(3, "근거", $"{Str(ev[k]?["detail"])}  (+{Num(ev[k]?["contribution"]):0.00})", "dim");
                    if (i == 0 && c?["score_parts"] is JsonNode sp)
                        T(3, "점수", $"직접 증거 {Num(sp["direct"]):0.00} · 함께 있음 {Num(sp["coexistence"]):0.00} · 시간 상관 {Num(sp["time_correlation"]):0.00} · 사전 {Num(sp["prior"]):0.00} → {Num(c["score"]):0.00}", "raw");
                }
            }
            if (d["plan"]?["steps"] is JsonArray steps && steps.Count > 0)
            {
                JsonNode? s0 = steps[0];
                T(3, "엔진", $"첫 점검: {Str(s0?["label"])} → {Str(s0?["target"])}", "head");
                T(3, "까닭", $"이 점검이 덮는 후보의 몫 {Num(s0?["covered_probability"]) * 100:0}% · 드는 시간 {Num(s0?["cost_seconds"]) / 60:0.#}분 — 몫이 크고 싼 것부터", "dim");
            }
        }
        catch (Exception) { }
    }

    // ─── ④ · ⑤ 실행기의 결과(result.json)에서 ───

    /// <summary>실행기(ce-exec)가 남긴 결과를 ④ · ⑤ 칸에 옮긴다.</summary>
    private void TraceExecutor(JsonNode? result, string automation)
    {
        if (!_traceOn || result is null) return;
        try
        {
            // 2026-12-09 점검(review 4.3): 확인 창 없이(--demo-loop) 시작한 때는 "사람이 고른" 것이 명령줄의 수준이라 그렇게 적는다
            T(4, "실행기", $"조치 {automation} · 수준 1(일시 조치) — " + (SuppressDialogs ? "시작 명령줄로 정한 수준(--level 1) 안" : "사람이 시작할 때 고른 수준 안"), "raw");
            if (result["restore_point"] is JsonArray rp)
                foreach (JsonNode? x in rp)
                    T(4, "실행기", $"원복 지점 먼저 기록: {Str(x?["name"])} pid {x?["pid"]} (다시 켤 경로 · 인자)", "raw");
            foreach (string s in Texts(result["stopped"])) T(4, "실행기", s, "raw");
            string outcome = Str(result["outcome"]);
            if (outcome != "executed") T(4, "실행기", $"실행하지 않음({outcome}): {Str(result["reason"])}", "bad");
            foreach (string s in Texts(result["verify_details"])) T(5, "실행기", s, "raw");
            string v = Str(result["verification"]);
            if (v.Length > 0)
                T(5, "실행기", "판정: " + v switch
                {
                    // "해결"이 아니라 "증상이 사라짐": 원인 프로그램을 끝낸 것이지 그 프로그램을 고친 것은 아니다 (2026-12-09 점검 4.3)
                    "load_relieved" => "PC 부하가 내려감(50% 아래로 · 15%p 넘게) → 증상이 사라짐(원인 프로그램을 끝냄 — 고친 것은 아님)", "load_same" => "부하가 그대로 → 원인이 아님 → 스스로 되돌림",
                    "recovered" => "멈췄던 창이 다시 응답 → 증상이 사라짐(기다리던 상대를 끝냄 — 고친 것은 아님)", _ => v,
                }, v is "load_relieved" or "recovered" ? "good" : "bad");
        }
        catch (Exception) { }
    }
}
