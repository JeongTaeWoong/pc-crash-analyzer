using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using CrashAnalyzer.UI.Models;
using CrashAnalyzer.UI.Services;

namespace CrashAnalyzer.UI;

/// <summary>
/// 원인 추적 · 조치 창 (2026-12-04, 정태웅 결정 — docs/handoff.md 7절 16번 "실행기를 화면에 붙인다").
///
/// 이 창은 실행기(executor/CeExec, ce-exec.exe)를 부르고 결과를 보여 주기만 한다. 판단(무엇이 원인인지 · 무엇을 더 읽을지 · 무엇을 할지)은
/// 엔진의 진단에 있고, 실행 규칙(수준 · 허용 목록 · 약한 진단이면 실행하지 않음 · 원복 지점 · 확인 · 원복)은 실행기에 있다.
///  - "먼저 살펴보기" = 수준 0 으로 한 바퀴: 진단 → (청하면) 관찰 → 다시 진단 → 할 일과 그 수준만 말한다. 아무것도 바꾸지 않는다.
///  - "이 수준으로 실행" = 사용자가 고른 수준으로 한 번 더. 실행 전에 무엇을 할지 다시 묻는다.
///  - 엔진이 확장 목록을 읽자고 하면 사용자에게 묻는다(7절 13번): 체크하지 않으면 실행기는 읽지 않는다(--allow-observe 를 넘기지 않음).
///  - 2026-12-05 (정태웅: "조치는 3단계까지 가능하게, Lv4는 안내만"): 살펴본 뒤 진단의 점검 단계 전체를 실행기의 판정(ce-exec plan — 바꾸지 않음)과 함께
///    보이고, 사용자가 고른 단계 하나만 실행한다(ce-exec run --step). Lv2 · Lv3 은 관리자 권한이 필요하다 — 앱이 관리자가 아니면 그 실행만 Windows 의
///    관리자 확인(UAC)을 거친다. Lv3 은 건마다 승인 창에서 동의해야 하고, 화면은 그 동의를 승인 파일(조치 · 단계 · 진단 파일의 해시 · 시각)로 실행기에 넘긴다.
/// 기록 폴더: %LOCALAPPDATA%\PcCrashAnalyzer\ce-exec\&lt;시각&gt;-&lt;preview|run&gt; — 진단 · 관찰 · 원복 지점 · 조치 로그가 남는다.
/// </summary>
public partial class TraceFixWindow : Window
{
    private readonly string _snapshotPath;
    private string? _lastOut;
    private bool _busy;

    public sealed record StepRow(string Mark, Brush MarkBrush, string Title, string Detail);

    public TraceFixWindow(string snapshotPath)
    {
        InitializeComponent();
        _snapshotPath = snapshotPath;
        if (Tools(out string why) is null)
        {
            btnPreview.IsEnabled = false;
            txtState.Text = "실행기를 찾지 못했습니다: " + why;
        }
    }

    private int Level => rbLv3.IsChecked == true ? 3 : rbLv2.IsChecked == true ? 2 : rbLv1.IsChecked == true ? 1 : 0;

    /// <summary>진단의 점검 단계 하나와 실행기의 판정(ce-exec plan).</summary>
    public sealed record StepChoice(int Index, string Text, string Label, string? CheckId, string Automation, int Need, string Outcome, string Reason,
                                    string? Risk, List<string> Changes, string? RestoreHint, string? RiskNote = null, string? DiagPath = null)
    {
        public override string ToString() => Text;
        public bool Runnable => Outcome is "would_execute" or "needs_approval" or "needs_confirmation" or "weak_evidence";
    }

    private string? _previewDiag, _previewSnap;
    private bool _previewWeak;
    private List<StepRow> _rows = new();

    /// <summary>엔진 · 수집기 · 실행기의 위치. 하나라도 없으면 null 과 까닭.</summary>
    private static (string Engine, string Collector, string CeExec)? Tools(out string why)
    {
        why = "";
        string? root = RepoPaths.FindRepoRoot();
        if (root is null) { why = "엔진 · 수집기 폴더를 찾지 못함"; return null; }
        string engine;
        try { engine = RepoPaths.ResolveEnginePath(root); } catch (Exception ex) { why = ex.Message; return null; }
        string? collector = RepoPaths.BlackBoxExePath(root);
        if (collector is null) { why = "수집기(BlackBox.exe)가 없음"; return null; }
        string ce = RepoPaths.CeExecPath(root);
        if (!File.Exists(ce)) { why = "ce-exec.exe 가 없음 — " + ce; return null; }
        return (engine, collector, ce);
    }

    private async void OnPreview(object sender, RoutedEventArgs e) => await RunLoop(preview: true);

    private async void OnRun(object sender, RoutedEventArgs e)
    {
        int level = Level;
        if (cbStep.SelectedItem is not StepChoice st)
        {
            MessageBox.Show(this, "먼저 살펴보기를 해 주세요 — 엔진의 점검 단계와 실행기의 판정이 나온 뒤에 실행할 수 있어요.", "원인 추적 · 조치");
            return;
        }
        if (level == 0)
        {
            MessageBox.Show(this, "Lv0 은 관찰만 합니다 — 먼저 살펴보기와 같습니다. 조치를 하려면 Lv1 이상을 고르세요.", "원인 추적 · 조치");
            return;
        }
        if (!st.Runnable)
        {
            MessageBox.Show(this, $"이 단계는 실행기가 하지 않습니다 — {st.Reason}", "원인 추적 · 조치");
            return;
        }
        if (st.Need > level)
        {
            MessageBox.Show(this, $"이 단계는 Lv{st.Need} 이 필요합니다. 고른 수준은 Lv{level} 입니다.\n수준을 Lv{st.Need} 로 고른 뒤 다시 누르세요.", "원인 추적 · 조치");
            return;
        }
        string weakNote = _previewWeak ? "\n\n주의: 엔진이 근거가 약한 진단이라고 했습니다. 그래도 실행할지는 사용자가 정합니다." : "";
        if (st.Need >= 3)
        {
            if (!AskApproval(st, weakNote)) return;
        }
        else if (MessageBox.Show(this,
                $"{RiskName(st.Need)} 로 실행할까요?\n\n할 일: {st.Label}\n" + (st.Changes.Count > 0 ? "실행하면: " + string.Join("; ", st.Changes) + "\n" : "") +
                (IsStopProcess(st) ? "⚠ 그 프로그램에서 저장하지 않은 작업은 사라질 수 있어요 — 먼저 저장해 두세요.\n" : "") +
                (st.RestoreHint is null ? "실행 전에 원복 지점을 남기고, 실행 뒤 나아졌는지 확인합니다. 나아지지 않으면 되돌립니다." : "되돌리기: " + st.RestoreHint) +
                (st.Need >= 2 && !IsElevated ? "\n\nWindows 가 관리자 권한을 물을 거예요(이 조치 하나에만)." : "") + weakNote,
                "실행 확인", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
        await RunStep(st, level);
    }

    private static bool IsElevated => new System.Security.Principal.WindowsPrincipal(System.Security.Principal.WindowsIdentity.GetCurrent())
        .IsInRole(System.Security.Principal.WindowsBuiltInRole.Administrator);

    /// <summary>Lv3 승인 창: 무엇을 바꾸는지 · 어떻게 되돌리는지 · 실행기의 위험 판정을 보이고, 체크해야 [승인하고 실행]이 켜진다.</summary>
    private bool AskApproval(StepChoice st, string weakNote)
    {
        var win = new Window
        {
            Title = "Lv3 시스템 변경 — 승인", Owner = this, Width = 560, SizeToContent = SizeToContent.Height, WindowStartupLocation = WindowStartupLocation.CenterOwner,
            ResizeMode = ResizeMode.NoResize, FontSize = 13, FontFamily = FontFamily, Background = Background,
        };
        var panel = new StackPanel { Margin = new Thickness(18) };
        void Line(string text, bool bold = false) => panel.Children.Add(new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 8), FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal });
        Line("이 조치는 시스템을 바꿉니다. 이번 한 건에만 승인합니다.", bold: true);
        Line("할 일: " + st.Label);
        if (st.Changes.Count > 0) Line("실행하면: " + string.Join("; ", st.Changes));
        if (st.RestoreHint is not null) Line("되돌리기: " + st.RestoreHint);
        Line("실행기의 위험 판정: " + (st.Risk switch
        {
            "ok" => "실행할 수 있는 대상(저장장치 · Windows 기본 드라이버 · 기관 관리 보안 프로그램이 아님)",
            "caution" => "실행할 수 있지만 주의가 필요한 대상",
            _ => st.Risk ?? "(없음)",
        }));
        if (st.RiskNote is not null)
            panel.Children.Add(new TextBlock { Text = "주의: " + st.RiskNote, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 8), FontWeight = FontWeights.SemiBold, Foreground = Ui.Hex("#B45309") });
        // 2026-12-05 정태웅(㉨): "설명을 붙이고, 가능함을 보이는게 중요" — 사용자의 키로 AI 에 이 조치의 이유 · 변화 · 위험과 되돌리기 · 하지 않아도 되는 경우를 묻는다.
        // 보내는 것은 증상 · 엔진의 1~3순위 후보 · 이 조치의 계획뿐(ActionExplanation.UserText). AI 는 설명만 하고 실행하지 않는다. 받지 못해도 승인은 그대로 할 수 있다.
        var aiBox = new Border { Background = Ui.Hex("#F3F6FB"), BorderBrush = Ui.Hex("#D5DEEA"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(6), Padding = new Thickness(10, 8, 10, 8), Margin = new Thickness(0, 2, 0, 10) };
        var aiText = new TextBlock { TextWrapping = TextWrapping.Wrap, Text = "AI 설명: 묻는 중…" };
        aiBox.Child = new ScrollViewer { Content = aiText, MaxHeight = 260, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        panel.Children.Add(aiBox);
        _ = ExplainInto(aiText, st);
        Line("실행 뒤 나빠졌는지 확인하고, 나빠졌으면 스스로 되돌립니다. 모든 일은 기록 폴더에 남습니다." + (IsElevated ? "" : " Windows 가 관리자 권한을 물을 거예요.") + weakNote);
        var chk = new CheckBox { Content = "위 내용을 읽었고, 이 조치 하나의 실행에 동의합니다", Margin = new Thickness(0, 4, 0, 12) };
        panel.Children.Add(chk);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        var ok = new Button { Content = "승인하고 실행", Padding = new Thickness(14, 5, 14, 5), IsEnabled = false, Margin = new Thickness(0, 0, 8, 0) };
        var cancel = new Button { Content = "취소", Padding = new Thickness(14, 5, 14, 5), IsCancel = true };
        if (TryFindResource("BtnPrimary") is Style sp) ok.Style = sp;
        if (TryFindResource("BtnSecondary") is Style ss) cancel.Style = ss;
        chk.Checked += (_, _) => ok.IsEnabled = true;
        chk.Unchecked += (_, _) => ok.IsEnabled = false;
        ok.Click += (_, _) => { win.DialogResult = true; };
        buttons.Children.Add(ok); buttons.Children.Add(cancel);
        panel.Children.Add(buttons);
        win.Content = panel;
        return win.ShowDialog() == true && chk.IsChecked == true;
    }

    /// <summary>승인 창의 AI 설명을 채운다. 키가 없거나 실패하면 그 사실을 적는다 — 승인 창은 그대로 쓸 수 있다.</summary>
    private async Task ExplainInto(TextBlock box, StepChoice st)
    {
        // ce-ai 와 같은 순서: 등록한 키, 없으면 개발용 환경 변수 ANTHROPIC_API_KEY. 키는 화면 · 기록 어디에도 적지 않는다.
        string? key = CrashAnalyzer.Ai.KeyStore.Load() ?? Environment.GetEnvironmentVariable("ANTHROPIC_API_KEY")
                      ?? Environment.GetEnvironmentVariable("ANTHROPIC_API_KEY", EnvironmentVariableTarget.User);
        if (string.IsNullOrWhiteSpace(key))
        {
            box.Text = "AI 설명: AI 키가 없어 붙이지 못했습니다 — 메인 창의 [AI 설정]에서 키를 넣으면 이 자리에 AI 가 이 조치의 이유 · 변화 · 위험을 설명합니다. 위의 실행기 판정만으로도 승인할 수 있습니다.";
            return;
        }
        string? diagPath = st.DiagPath ?? _previewDiag;
        if (diagPath is null || !File.Exists(diagPath)) { box.Text = "AI 설명: 진단 파일이 없어 묻지 않았습니다."; return; }
        try
        {
            string text;
            using (var d = JsonDocument.Parse(File.ReadAllText(diagPath)))
                text = CrashAnalyzer.Ai.ActionExplanation.UserText(d.RootElement, st.Label, st.Automation, st.Need, st.Changes, st.RestoreHint, st.Risk, st.RiskNote);
            string model = CrashAnalyzer.Ai.Pricing.Models[0].Id;
            var r = await CrashAnalyzer.Ai.ActionExplanation.ExplainAsync(key, model, text);
            box.Text = r.Text is { Length: > 0 } t
                ? "AI 설명 (" + CrashAnalyzer.Ai.Pricing.Of(model).Label + $", 약 {r.CostUsd:0.0000}달러 — 설명만 합니다. 실행은 승인한 뒤 실행기가 합니다)\n\n" + t.Replace("**", "")
                : "AI 설명을 받지 못했습니다: " + CrashAnalyzer.Ai.ClaudeDiagnosis.StatusText(r.Status) + " " + (r.Detail ?? "");
            if (_lastOut is not null && Directory.Exists(_lastOut))
                File.WriteAllText(Path.Combine(_lastOut, "approval-ai.json"), JsonSerializer.Serialize(new { r.Status, r.Model, r.InputTokens, r.OutputTokens, r.CostUsd, r.Text, version = CrashAnalyzer.Ai.ActionExplanation.Version, sent = text },
                    new JsonSerializerOptions { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }));
        }
        catch (Exception ex) { box.Text = "AI 설명을 받지 못했습니다: " + ex.Message; }
    }

    /// <summary>
    /// [드라이버 업그레이드] (12/5 ㉧): 고른 드라이버 단계의 장치를, 사용자가 고른 꾸러미(.inf)로 바꾸는 요청을 만든다. 요청은 미리 살펴본 진단의 증상 · 후보에
    /// 이 한 단계만 붙인 파일(request.json)이고, 승인은 그 파일의 해시에 묶인다. 실행 · 확인 · 되돌리기는 다른 Lv3 조치와 같다.
    /// </summary>
    private async void OnUpgrade(object sender, RoutedEventArgs e)
    {
        if (_busy || cbStep.SelectedItem is not StepChoice cur || !cur.Automation.StartsWith("driver_rollback:", StringComparison.Ordinal) || _previewDiag is null || _previewSnap is null) return;
        string device = cur.Automation["driver_rollback:".Length..];
        if (Level < 3) { MessageBox.Show(this, "드라이버 업그레이드는 Lv3(시스템 변경)입니다. 수준을 Lv3 으로 고른 뒤 다시 누르세요.", "드라이버 업그레이드"); return; }
        var dlg = new Microsoft.Win32.OpenFileDialog { Title = $"{device} 의 새 드라이버 꾸러미(.inf) 고르기", Filter = "드라이버 꾸러미 (*.inf)|*.inf", CheckFileExists = true };
        if (dlg.ShowDialog(this) != true) return;
        var tools = Tools(out string why);
        if (tools is null) { txtState.Text = "실행기를 찾지 못했습니다: " + why; return; }
        string reqDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PcCrashAnalyzer", "ce-exec", $"{DateTime.Now:yyyyMMdd-HHmmss}-request");
        Directory.CreateDirectory(reqDir);
        string reqPath = Path.Combine(reqDir, "request.json");
        var root = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(_previewDiag))!.AsObject();
        root["source"] = "user_request";
        root["plan"] = new System.Text.Json.Nodes.JsonObject
        {
            ["steps"] = new System.Text.Json.Nodes.JsonArray(new System.Text.Json.Nodes.JsonObject
            {
                ["check_id"] = "driver_update@user:" + device, ["label"] = "드라이버 업그레이드(사용자가 고른 꾸러미)", ["target"] = device,
                ["action"] = new System.Text.Json.Nodes.JsonObject
                {
                    ["action_id"] = "a_driver_update", ["automation"] = $"driver_update:{device}:{dlg.FileName}", ["execution"] = "confirm",
                    ["label"] = $"{device} 의 드라이버를 고른 꾸러미({Path.GetFileName(dlg.FileName)})로 바꾸기",
                },
            }),
        };
        File.WriteAllText(reqPath, root.ToJsonString(new JsonSerializerOptions { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }));
        txtState.Text = "실행기에게 이 업그레이드의 판정을 받는 중… (바꾸지 않습니다)";
        var (_, stdout, _) = await Task.Run(() => Exec(tools.Value.CeExec, new List<string> { "plan", "--diagnosis", reqPath, "--snapshot", _previewSnap, "--step", "0", "--level", "3", "--out", reqDir }, 120));
        StepChoice st;
        try
        {
            using var pj = JsonDocument.Parse(stdout);
            var p = pj.RootElement;
            st = new StepChoice(0, "업그레이드", $"{device} 드라이버 업그레이드 — {Path.GetFileName(dlg.FileName)}", Str(p, "check_id"), Str(p, "automation") ?? "", Int(p, "required_level"),
                                Str(p, "outcome") ?? "", Str(p, "reason") ?? "", Str(p, "risk_verdict"),
                                Arr(p, "changes").Select(x => x.GetString() ?? "").Where(x => x.Length > 0).ToList(), Str(p, "restore_hint"), Str(p, "risk_note"), reqPath);
        }
        catch (Exception ex) { txtState.Text = "실행기의 판정을 읽지 못했습니다: " + ex.Message; return; }
        if (!st.Runnable) { txtState.Text = "실행기가 이 업그레이드를 하지 않습니다 — " + st.Reason; MessageBox.Show(this, st.Reason, "드라이버 업그레이드"); return; }
        _lastOut = reqDir;
        if (!AskApproval(st, "")) { txtState.Text = "업그레이드를 승인하지 않았습니다 — 아무것도 바꾸지 않았습니다."; return; }
        await RunStep(st, Level);
    }

    /// <summary>고른 단계 하나를 실행한다: ce-exec run --step (Lv3 이면 승인 파일과 함께). Lv2 이상이고 앱이 관리자가 아니면 그 실행만 관리자로.</summary>
    private async Task RunStep(StepChoice st, int level)
    {
        string? diagPath = st.DiagPath ?? _previewDiag;
        if (_busy || diagPath is null || _previewSnap is null) return;
        var tools = Tools(out string why);
        if (tools is null) { txtState.Text = "실행기를 찾지 못했습니다: " + why; return; }
        _busy = true;
        btnPreview.IsEnabled = btnRun.IsEnabled = btnRestore.IsEnabled = false;
        string outDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PcCrashAnalyzer", "ce-exec", $"{DateTime.Now:yyyyMMdd-HHmmss}-run");
        Directory.CreateDirectory(outDir);
        var args = new List<string> { "run", "--diagnosis", diagPath, "--snapshot", _previewSnap, "--step", st.Index.ToString(), "--level", level.ToString(),
                                      "--yes", "--watch-sec", "20", "--out", outDir };
        if (st.Need >= 3)
        {
            string approval = Path.Combine(outDir, "approval.json");
            var ap = new Dictionary<string, object?>
            {
                ["automation"] = st.Automation, ["check_id"] = st.CheckId,
                ["diagnosis_sha256"] = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(diagPath))),
                ["approved_at"] = DateTimeOffset.Now, ["approved_by"] = "user", ["statement"] = "승인 창에서 위험을 읽고 이 조치 하나의 실행에 동의함",
            };
            File.WriteAllText(approval, JsonSerializer.Serialize(ap, new JsonSerializerOptions { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }));
            args.Add("--approval"); args.Add(approval);
        }
        txtState.Text = $"{RiskName(st.Need)} 로 실행하는 중… (확인까지 20초쯤)";
        try
        {
            var (exit, _, err) = st.Need >= 2 && !IsElevated ? await Task.Run(() => ExecElevated(tools.Value.CeExec, args, 1800)) : await Task.Run(() => Exec(tools.Value.CeExec, args, 1800));
            _lastOut = outDir;
            txtFolder.Text = outDir;
            btnFolder.IsEnabled = true;
            ShowRun(outDir, st, exit, err);
            // 2026-12-06: 프로그램 끝내기는 정상 종료를 먼저 요청한다. 끝나지 않았으면(needs_force) 강제로 끝낼지 사용자에게 다시 묻는다.
            if (ReadOutcome(outDir) is ("needs_force", var reason) &&
                MessageBox.Show(this, reason + "\n\n강제로 끝낼까요? 저장하지 않은 작업은 사라집니다.", "강제 종료 확인",
                                MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) == MessageBoxResult.Yes)
            {
                string forceDir = outDir + "-force";
                Directory.CreateDirectory(forceDir);
                int o = args.IndexOf("--out");
                args[o + 1] = forceDir;
                args.Add("--force-kill");
                txtState.Text = "강제로 끝내는 중… (확인까지 20초쯤)";
                var (exit2, _, err2) = await Task.Run(() => Exec(tools.Value.CeExec, args, 1800));
                _lastOut = forceDir;
                txtFolder.Text = forceDir;
                ShowRun(forceDir, st, exit2, err2);
            }
        }
        catch (Exception ex) { txtState.Text = "실행기를 부르지 못했습니다: " + ex.Message; }
        finally { _busy = false; btnPreview.IsEnabled = true; btnRun.IsEnabled = cbStep.SelectedItem is StepChoice s2 && s2.Runnable; }
    }

    /// <summary>run 의 result.json 을 한 줄로 더한다. 화면은 판단하지 않는다 — 실행기가 적은 말을 그대로 보인다.</summary>
    private void ShowRun(string outDir, StepChoice st, int exit, string err)
    {
        string rp = Path.Combine(outDir, "result.json");
        Brush ok = Ui.Hex("#2F9E63"), warn = Ui.Hex("#B7791F"), dim = Ui.Hex("#8A94A6");
        if (!File.Exists(rp)) { txtState.Text = $"실행기가 결과를 남기지 않았습니다(종료 코드 {exit}). {err}".Trim(); return; }
        using var doc = JsonDocument.Parse(File.ReadAllText(rp));
        var r = doc.RootElement;
        string outcome = Str(r, "outcome") ?? "";
        string detail = $"할 일: {st.Label} (Lv{st.Need})\n결과: {ExecName(outcome)} — {Str(r, "reason")}";
        var changes = Arr(r, "changes").Select(x => x.GetString()).Where(x => x != null).ToList();
        if (changes.Count > 0) detail += "\n바꾼 것: " + string.Join("; ", changes);
        var stopped = Arr(r, "stopped").Select(x => x.GetString()).Where(x => x != null).ToList();
        if (stopped.Count > 0) detail += "\n끝낸 것: " + string.Join(", ", stopped);
        if (Str(r, "verification") is { } v) detail += $"\n확인: {VerifyName(v)}" + (Num(r, "verified_after_sec") is { } s ? $" ({s:0.#}초)" : "");
        var details = Arr(r, "verify_details").Select(x => x.GetString()).Where(x => x != null).ToList();
        if (details.Count > 0) detail += "\n본 것: " + string.Join("; ", details);
        if (Bool(r, "restored")) detail += "\n원래대로 되돌렸습니다" + (Str(r, "restore_check") == "ok" ? " — 되돌린 뒤 같은 확인을 통과했습니다." : ".");
        if (Str(r, "restore_hint") is { } hint) detail += "\n" + hint;
        if (Bool(r, "reboot_needed")) detail += "\nPC 를 다시 시작해야 적용됩니다.";
        _rows.Add(new StepRow((_rows.Count + 1).ToString(), outcome == "executed" && !Bool(r, "restored") ? ok : outcome is "level_too_low" or "guide" ? dim : warn,
                              "조치와 확인 — " + DateTime.Now.ToString("HH:mm:ss"), detail));
        icSteps.ItemsSource = null; icSteps.ItemsSource = _rows;
        Dispatcher.BeginInvoke(new Action(() => svSteps.ScrollToEnd()), System.Windows.Threading.DispatcherPriority.Background);
        bool canUndo = outcome == "executed" && !Bool(r, "restored") && (File.Exists(Path.Combine(outDir, "restore-point.json")) || File.Exists(Path.Combine(outDir, "restore-change.json")));
        btnRestore.IsEnabled = canUndo;
        txtState.Text = outcome switch
        {
            "executed" when Bool(r, "restored") => "실행 뒤 나빠져서 원래대로 되돌렸습니다.",
            "executed" => "실행했습니다." + (canUndo ? " 나빠지면 [되돌리기]를 누르세요." : ""),
            "needs_admin" => "관리자 권한이 없어 실행하지 않았습니다 — 관리자 확인 창에서 [예]를 누르거나 앱을 관리자로 켜 주세요.",
            _ => "실행기가 실행하지 않았습니다 — " + Str(r, "reason"),
        };
    }

    private string? _plannedStep;

    private async Task RunLoop(bool preview)
    {
        if (_busy) return;
        var tools = Tools(out string why);
        if (tools is null) { txtState.Text = "실행기를 찾지 못했습니다: " + why; return; }
        _busy = true;
        btnPreview.IsEnabled = btnRun.IsEnabled = btnRestore.IsEnabled = false;
        int level = preview ? 0 : Level;
        string outDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PcCrashAnalyzer", "ce-exec",
            $"{DateTime.Now:yyyyMMdd-HHmmss}-{(preview ? "preview" : "run")}");
        var args = new List<string> { "loop", "--snapshot", Path.GetFullPath(_snapshotPath), "--engine", tools.Value.Engine, "--collector", tools.Value.Collector,
                                      "--level", level.ToString(), "--out", outDir };
        if (!preview) args.Add("--yes");                                   // 사용자가 방금 확인 창에서 "예"를 눌렀다
        if (chkAllowExt.IsChecked == true) { args.Add("--allow-observe"); args.Add("browser_extensions"); }
        txtState.Text = preview ? "살펴보는 중… (진단 · 필요하면 13초 관찰 — 아무것도 바꾸지 않습니다)" : $"{RiskName(level)} 로 실행하는 중… (확인까지 20초쯤)";
        try
        {
            var (exit, _, err) = await Task.Run(() => Exec(tools.Value.CeExec, args, 180));
            _lastOut = outDir;
            txtFolder.Text = outDir;
            btnFolder.IsEnabled = Directory.Exists(outDir);
            Show(outDir, preview, exit, err);
            if (preview) await LoadSteps(outDir, tools.Value.CeExec);
        }
        catch (Exception ex) { txtState.Text = "실행기를 부르지 못했습니다: " + ex.Message; }
        finally
        {
            _busy = false;
            btnPreview.IsEnabled = true;
        }
    }

    /// <summary>--shot-trace 용 (2026-12-04): 이미 돈 한 바퀴(loop.json 이 든 폴더)를 실행기를 부르지 않고 그대로 그린다.</summary>
    public void ShowSaved(string outDir, bool preview, bool allowExt)
    {
        chkAllowExt.IsChecked = allowExt;
        if (allowExt) pnlAsk.Visibility = Visibility.Visible;
        _lastOut = outDir;
        txtFolder.Text = outDir;
        btnFolder.IsEnabled = Directory.Exists(outDir);
        // 실행한 한 바퀴면 사용자가 그때 고른 수준을 먼저 맞춘다(상태 글이 그 수준으로 나오게)
        using (var saved = JsonDocument.Parse(File.ReadAllText(Path.Combine(outDir, "loop.json"))))
        {
            int chosen = Int(saved.RootElement, "level");
            if (!preview && chosen > 0) { rbLv1.IsChecked = chosen == 1; rbLv2.IsChecked = chosen == 2; rbLv3.IsChecked = chosen == 3; }
        }
        Show(outDir, preview, 0, "");
        if (allowExt && string.IsNullOrEmpty(txtAsk.Text))
            txtAsk.Text = "엔진이 '어느 확장 프로그램인지'를 가리려면 브라우저의 확장 목록을 읽어야 한다고 합니다. 확장 목록은 허락을 받고 읽습니다.";
    }

    /// <summary>--shot-trace 용: 창 내용을 PNG 로 (사용자 화면을 캡처하지 않는다).</summary>
    public void SavePng(string outPath)
    {
        var rtb = new System.Windows.Media.Imaging.RenderTargetBitmap((int)ActualWidth, (int)ActualHeight, 96, 96, PixelFormats.Pbgra32);
        rtb.Render(this);
        var enc = new System.Windows.Media.Imaging.PngBitmapEncoder();
        enc.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(rtb));
        using var fs = File.Create(outPath);
        enc.Save(fs);
    }

    private static (int Exit, string Out, string Err) Exec(string exe, List<string> args, int timeoutSec)
    {
        var psi = new ProcessStartInfo(exe) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true,
                                              StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8 };
        foreach (var a in args) psi.ArgumentList.Add(a);
        using var p = Process.Start(psi) ?? throw new InvalidOperationException("ce-exec 를 시작하지 못함");
        var o = p.StandardOutput.ReadToEndAsync();
        var e = p.StandardError.ReadToEndAsync();
        if (!p.WaitForExit(timeoutSec * 1000)) { try { p.Kill(true); } catch { } return (-1, "", "시간 초과"); }
        return (p.ExitCode, o.Result, e.Result);
    }

    /// <summary>관리자로 한 번 실행한다(Windows 의 관리자 확인 창). 출력은 받을 수 없어 실행기가 기록 폴더에 남긴 파일을 읽는다.</summary>
    private static (int Exit, string Out, string Err) ExecElevated(string exe, List<string> args, int timeoutSec)
    {
        static string Q(string a) => a.Length > 0 && a.IndexOfAny(new[] { ' ', '"', '\t' }) < 0 ? a : "\"" + a.Replace("\"", "\\\"") + "\"";
        var psi = new ProcessStartInfo(exe, string.Join(" ", args.Select(Q))) { UseShellExecute = true, Verb = "runas", WindowStyle = ProcessWindowStyle.Hidden };
        try
        {
            using var p = Process.Start(psi) ?? throw new InvalidOperationException("ce-exec 를 시작하지 못함");
            if (!p.WaitForExit(timeoutSec * 1000)) return (-1, "", "시간 초과");
            return (p.ExitCode, "", "");
        }
        catch (System.ComponentModel.Win32Exception) { return (-2, "", "관리자 권한 요청을 취소했습니다 — 아무것도 바꾸지 않았습니다."); }
    }

    /// <summary>loop.json 을 단계별 줄로 옮긴다. 화면은 판단하지 않는다 — 진단 · 실행기가 적은 말을 그대로 보인다.</summary>
    private void Show(string outDir, bool preview, int exit, string err)
    {
        string loopPath = Path.Combine(outDir, "loop.json");
        if (!File.Exists(loopPath)) { txtState.Text = $"실행기가 결과를 남기지 않았습니다(종료 코드 {exit}). {err}".Trim(); return; }
        using var doc = JsonDocument.Parse(File.ReadAllText(loopPath));
        var r = doc.RootElement;
        var rows = new List<StepRow>();
        Brush ok = Ui.Hex("#2F9E63"), warn = Ui.Hex("#B7791F"), dim = Ui.Hex("#8A94A6");

        if (Obj(r, "first") is { } first) rows.Add(DiagRow("1", "첫 진단", first, ok, warn));
        else rows.Add(new StepRow("1", warn, "첫 진단", Str(r, "reason") ?? "엔진이 진단을 내지 못했습니다"));

        bool askedExt = false;
        if (Obj(r, "observe") is { } obs)
        {
            var lines = new List<string>();
            foreach (var o in Arr(obs, "observations"))
            {
                string auto = Str(o, "automation") ?? "";
                string outcome = Str(o, "outcome") ?? "";
                if (auto.Contains("browser_extensions") && outcome == "not_allowed") askedExt = true;
                lines.Add($"{ObsName(auto)}: {OutcomeName(outcome)} — {Str(o, "reason")}".TrimEnd(' ', '—'));
            }
            lines.AddRange(ObservedExtensions(outDir));                    // 무엇을 읽었는지 (2026-12-04)
            string oc = Str(obs, "outcome") ?? "";
            rows.Add(new StepRow("2", oc == "observed" ? ok : dim, "추가 관찰 (읽기만)",
                lines.Count > 0 ? string.Join("\n", lines) : (Str(obs, "reason") ?? OutcomeName(oc))));
        }
        else rows.Add(new StepRow("2", dim, "추가 관찰 (읽기만)", "엔진이 더 읽자고 한 것이 없습니다."));

        if (Obj(r, "second") is { } second)
        {
            var row = DiagRow("3", "다시 진단 (관찰을 더한 기록으로)", second, ok, warn);
            // 관찰로 엔진이 새로 적은 말(2026-12-04): 첫 진단의 notes 에 없던 줄만 — 화면은 고르지 않고 엔진의 글을 옮긴다
            var added = NewNotes(outDir, first: Obj(r, "first") is { } f1 ? Str(f1, "file") : null, second: Str(second, "file"));
            if (added.Count > 0) row = row with { Detail = row.Detail + "\n엔진이 관찰로 새로 적은 것: " + string.Join("\n", added) };
            rows.Add(row);
        }
        else rows.Add(new StepRow("3", dim, "다시 진단", "관찰로 더한 것이 없어 첫 진단 그대로입니다."));

        _plannedStep = null;
        if (Obj(r, "executor") is { } ex)
        {
            string outcome = Str(ex, "outcome") ?? "";
            // 할 일의 이름은 엔진의 점검 계획에 적힌 글 그대로(2026-12-04) — 없으면 자동화 문자열 · 점검 id
            string automation = Str(ex, "automation") ?? "";
            var (label, target, advice) = PlanStep(outDir, Obj(r, "second") is { } s2 ? Str(s2, "file") : Obj(r, "first") is { } f2 ? Str(f2, "file") : null,
                                                   Str(ex, "check_id"));
            string step = label is not null ? label + (target is not null ? $" — {target}" : "") : automation.Length > 0 ? automation : Str(ex, "check_id") ?? "(없음)";
            int need = Int(ex, "required_level");
            _plannedStep = step + (need > 0 ? $" — 필요한 수준 Lv{need}" : "");
            var stopped = Arr(ex, "stopped").Select(x => x.GetString()).Where(x => x != null).ToList();
            string detail = $"할 일: {step}" + (need > 0 ? $" (Lv{need} 필요)" : "") + (label is not null && automation.Length > 0 ? $"\n실행기가 하는 일: {automation}" : "")
                            + (outcome == "guide" && advice is not null ? $"\n방법: {advice}" : "")
                            + (preview ? "\n살펴보기라 실행하지 않았습니다 — 위의 '실행할 단계'에서 단계마다 실행기의 판정을 보고 고르세요."
                                       : $"\n결과: {ExecName(outcome)} — {Str(ex, "reason")}");
            if (stopped.Count > 0) detail += "\n끝낸 것: " + string.Join(", ", stopped);
            if (Str(ex, "verification") is { } v) detail += $"\n확인: {VerifyName(v)}" + (Num(ex, "verified_after_sec") is { } s ? $" ({s:0.#}초 뒤)" : "");
            if (Bool(ex, "restored")) detail += "\n나아지지 않아 원래대로 되돌렸습니다.";
            rows.Add(new StepRow("4", outcome == "executed" ? ok : outcome is "level_too_low" or "guide" ? dim : warn,
                preview ? "첫 단계 (살펴보기 — 실행하지 않음)" : "조치와 확인", detail));
            btnRestore.IsEnabled = !preview && outcome == "executed" && !Bool(ex, "restored") && File.Exists(Path.Combine(outDir, "restore-point.json"));
            btnRun.IsEnabled = false;   // 단계 목록(LoadSteps)이 채워진 뒤 고른 단계에 따라 켠다 (2026-12-05)
            if (need > 0 && Level < need) txtState.Text = $"할 일에는 Lv{need} 이 필요합니다. 수준을 고른 뒤 [이 수준으로 실행]을 누르세요.";
            else txtState.Text = preview ? "살펴봤습니다. 아무것도 바꾸지 않았습니다." : $"끝났습니다 ({Num(r, "seconds"):0.#}초).";
            if (outcome is "weak_evidence" or "nothing_to_fix" or "refused") txtState.Text = "실행기는 이 진단으로는 실행하지 않습니다 — " + Str(ex, "reason");
        }
        else txtState.Text = Str(r, "reason") ?? "실행 단계 없음";

        if (askedExt)
        {
            pnlAsk.Visibility = Visibility.Visible;
            txtAsk.Text = "엔진이 '어느 확장 프로그램인지'를 가리려면 브라우저의 확장 목록을 읽어야 한다고 합니다. 확장 목록은 허락을 받고 읽습니다 — 아래를 체크하고 다시 살펴보세요.";
        }

        _rows = rows;
        icSteps.ItemsSource = rows;
        txtNone.Visibility = rows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>실행기가 허락을 받고 읽어 온 확장 목록(snapshot-observed.json 의 browser_extensions) — 이름 · 켜짐 · 어디서 왔나. 없으면 빈 목록.</summary>
    private static List<string> ObservedExtensions(string outDir)
    {
        var lines = new List<string>();
        string p = Path.Combine(outDir, "snapshot-observed.json");
        if (!File.Exists(p)) return lines;
        try
        {
            using var d = JsonDocument.Parse(File.ReadAllText(p));
            if (!d.RootElement.TryGetProperty("browser_extensions", out var be)) return lines;
            foreach (var b in Arr(be, "browsers"))
                foreach (var prof in Arr(b, "profiles"))
                {
                    var items = Arr(prof, "extensions").Select(x =>
                        $"{Str(x, "name") ?? Str(x, "id")} — {(Bool(x, "enabled") ? "켜짐" : "꺼짐")} · {Origin(Str(x, "location") ?? "")}"
                        + (Num(x, "days_before_mark") is { } days ? $" · {days:0}일 전 설치·갱신" : "")).ToList();
                    int builtin = Int(prof, "skipped_builtin");
                    lines.Add($"읽은 확장({Str(b, "browser")} · {Str(prof, "profile")}): " + (items.Count > 0 ? string.Join(" / ", items) : "없음")
                              + (builtin > 0 ? $"  (브라우저 내장 {builtin}개는 셈만)" : ""));
                }
        }
        catch (Exception) { }
        return lines;
    }

    private static string Origin(string location) => location switch
    {
        "store" => "스토어", "command_line" => "명령줄로 올림", "unpacked" => "압축 풀린 폴더에서(개발자 모드)", "external" => "다른 프로그램이 설치",
        "policy" => "정책(관리자)", "other" => "기타", _ => location,
    };

    /// <summary>진단 파일의 점검 계획에서 그 점검(check_id)의 조치 이름 · 대상 · 안내. 없으면 셋 다 null.</summary>
    private static (string? Label, string? Target, string? Advice) PlanStep(string outDir, string? diagFile, string? checkId)
    {
        if (diagFile is null || checkId is null) return (null, null, null);
        string p = Path.Combine(outDir, diagFile);
        if (!File.Exists(p)) return (null, null, null);
        try
        {
            using var d = JsonDocument.Parse(File.ReadAllText(p));
            if (Obj(d.RootElement, "plan") is not { } plan) return (null, null, null);
            foreach (var st in Arr(plan, "steps"))
                if (Str(st, "check_id") == checkId)
                    return (Obj(st, "action") is { } a ? Str(a, "label") ?? Str(st, "label") : Str(st, "label"), Str(st, "target"), Str(st, "advice"));
        }
        catch (Exception) { }
        return (null, null, null);
    }

    /// <summary>두 번째 진단의 notes 가운데 첫 진단에 없던 줄.</summary>
    private static List<string> NewNotes(string outDir, string? first, string? second)
    {
        var added = new List<string>();
        if (first is null || second is null) return added;
        try
        {
            static List<string> Notes(string path)
            {
                using var d = JsonDocument.Parse(File.ReadAllText(path));
                return Arr(d.RootElement, "notes").Select(x => x.GetString() ?? "").Where(x => x.Length > 0).ToList();
            }
            string p1 = Path.Combine(outDir, first), p2 = Path.Combine(outDir, second);
            if (!File.Exists(p1) || !File.Exists(p2)) return added;
            var n1 = Notes(p1);
            added.AddRange(Notes(p2).Where(x => !n1.Contains(x)));
        }
        catch (Exception) { }
        return added;
    }

    private static StepRow DiagRow(string mark, string title, JsonElement d, Brush ok, Brush warn)
    {
        bool weak = Bool(d, "weak_evidence");
        string text = $"1순위: {Str(d, "candidate") ?? "(없음)"}" + (Num(d, "probability") is { } p ? $" {p * 100:0.0}%" : "") + (weak ? " — 약한 진단(근거가 모자람)" : "");
        var asked = Arr(d, "asked").Select(x => ObsName(x.GetString() ?? "")).ToList();
        if (asked.Count > 0) text += "\n엔진이 더 읽자고 한 것: " + string.Join(", ", asked);
        var chk = Arr(d, "checked").Select(x => x.GetString()).Where(x => x != null).Take(3).ToList();
        if (chk.Count > 0) text += "\n이번 기록에서 확인한 것: " + string.Join(" / ", chk);
        return new StepRow(mark, weak ? warn : ok, title, text);
    }

    private static string RiskName(int level) => level switch { 1 => "Lv1 일시 조치", 2 => "Lv2 설정 변경", 3 => "Lv3 시스템 변경", 4 => "Lv4 안내만", _ => "Lv0 관찰" };
    private static string ObsName(string auto) => auto.Contains("hung_windows") ? "응답 없는 창이 지금 무엇을 기다리는지" : auto.Contains("browser_extensions") ? "브라우저의 확장 목록(허락 필요)" : auto;
    private static string OutcomeName(string o) => o switch
    {
        "observed" => "읽어 옴", "nothing_seen" => "읽을 것이 없었음", "not_allowed" => "허락하지 않아 읽지 않음", "not_implemented" => "실행기에 아직 없음",
        "refused" => "관찰이 아니라 하지 않음", "failed" => "실패", "nothing_to_observe" => "더 읽을 것 없음", _ => o,
    };
    private static string ExecName(string o) => o switch
    {
        "executed" => "실행함", "level_too_low" => "고른 수준이 낮아 실행하지 않음", "weak_evidence" => "약한 진단이라 실행하지 않음",
        "needs_confirmation" => "동의가 필요함", "not_implemented" => "실행기에 아직 없는 조치", "refused" => "실행기가 하지 않는 조치",
        "target_not_found" => "대상이 이미 없음", "nothing_to_fix" => "이미 나아져 할 일이 없음", "guide" => "안내만",
        "needs_approval" => "승인이 필요함", "needs_admin" => "관리자 권한이 필요함", "would_execute" => "실행할 수 있음", "failed" => "실패(바뀐 것은 되돌림)",
        "needs_force" => "정상 종료되지 않음 — 강제 종료는 다시 골라야 함", _ => o,
    };

    private static bool IsStopProcess(StepChoice st) => (st.Automation ?? "").StartsWith("stop_process", StringComparison.Ordinal);

    /// <summary>run 의 result.json 에서 결과와 이유만 (없으면 null).</summary>
    private static (string, string)? ReadOutcome(string outDir)
    {
        string rp = Path.Combine(outDir, "result.json");
        if (!File.Exists(rp)) return null;
        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(rp));
            return (Str(doc.RootElement, "outcome") ?? "", Str(doc.RootElement, "reason") ?? "");
        }
        catch (JsonException) { return null; }
    }
    private static string VerifyName(string v) => v switch
    {
        "recovered" => "멈췄던 프로그램이 다시 응답함", "still_hung" => "여전히 응답 없음", "victim_gone" => "멈췄던 프로그램이 꺼져 있음", "not_verified" => "확인하지 못함",
        "ok" => "지켜보는 동안 나빠진 것 없음", "worse" => "나빠짐 → 스스로 되돌림", "needs_reboot" => "다시 시작한 뒤에 확인",
        "load_relieved" => "끝내자 PC 부하가 내려감", "load_same" => "끝내도 PC 부하가 그대로 → 스스로 되돌림", _ => v,   // 2026-12-06: 느려짐
    };

    /// <summary>
    /// 살펴본 진단의 점검 단계마다 실행기의 판정을 받는다(ce-exec plan --level 3 — 위험 판정까지만, 바꾸지 않는다). 수준 3 으로 묻는 것은
    /// "이 단계가 몇 수준이고 실행기가 할 수 있는가"를 보려는 것이고, 실제 실행은 사용자가 고른 수준으로 한다.
    /// </summary>
    private async Task LoadSteps(string outDir, string ceExec)
    {
        cbStep.Items.Clear();
        pnlStep.Visibility = Visibility.Collapsed;
        txtStepPlan.Text = "";
        string loopPath = Path.Combine(outDir, "loop.json");
        if (!File.Exists(loopPath)) return;
        string? diagFile;
        using (var loop = JsonDocument.Parse(File.ReadAllText(loopPath)))
        {
            var r = loop.RootElement;
            diagFile = Obj(r, "second") is { } s2 ? Str(s2, "file") : Obj(r, "first") is { } f1 ? Str(f1, "file") : null;
            bool observed = Obj(r, "second") is not null && File.Exists(Path.Combine(outDir, "snapshot-observed.json"));
            _previewSnap = observed ? Path.Combine(outDir, "snapshot-observed.json") : Path.GetFullPath(_snapshotPath);
        }
        if (diagFile is null) return;
        _previewDiag = Path.Combine(outDir, diagFile);
        var steps = new List<(int I, string Label, string? Target, string? CheckId, bool HasAction)>();
        using (var d = JsonDocument.Parse(File.ReadAllText(_previewDiag)))
        {
            _previewWeak = Bool(d.RootElement, "weak_evidence");
            int i = 0;
            if (Obj(d.RootElement, "plan") is { } plan)
                foreach (var st in Arr(plan, "steps"))
                {
                    var a = Obj(st, "action");
                    steps.Add((i++, (a is { } aa ? Str(aa, "label") : null) ?? Str(st, "label") ?? "(이름 없음)", Str(st, "target"), Str(st, "check_id"), a is not null));
                }
        }
        txtState.Text = "점검 단계마다 실행기의 판정을 받는 중… (바꾸지 않습니다)";
        var choices = new List<StepChoice>();
        foreach (var st in steps)
        {
            if (!st.HasAction) { choices.Add(new StepChoice(st.I, $"{st.I + 1}. {st.Label} · 안내만", st.Label, st.CheckId, "", 0, "guide", "사람이 직접 하는 점검입니다.", null, new(), null)); continue; }
            var args = new List<string> { "plan", "--diagnosis", _previewDiag, "--snapshot", _previewSnap!, "--step", st.I.ToString(), "--level", "3" };
            var (_, stdout, _) = await Task.Run(() => Exec(ceExec, args, 120));
            try
            {
                using var pj = JsonDocument.Parse(stdout);
                var p = pj.RootElement;
                string outcome = Str(p, "outcome") ?? "";
                int need = Int(p, "required_level");
                var changes = Arr(p, "changes").Select(x => x.GetString() ?? "").Where(x => x.Length > 0).ToList();
                string verdict = outcome switch
                {
                    "would_execute" or "needs_confirmation" or "weak_evidence" => "실행할 수 있음",
                    "needs_approval" => "실행할 수 있음 · 승인 필요",
                    "refused" when Str(p, "risk_verdict") == "lv4" => "Lv4 — 안내만",
                    _ => ExecName(outcome),
                };
                string text = $"{st.I + 1}. {st.Label}{(st.Target is null ? "" : " — " + st.Target)} · " + (need > 0 ? $"Lv{need} · " : "") + verdict;
                choices.Add(new StepChoice(st.I, text, st.Label, Str(p, "check_id") ?? st.CheckId, Str(p, "automation") ?? "", need, outcome, Str(p, "reason") ?? "",
                                           Str(p, "risk_verdict"), changes, Str(p, "restore_hint"), Str(p, "risk_note")));
            }
            catch (Exception) { choices.Add(new StepChoice(st.I, $"{st.I + 1}. {st.Label} · 판정을 받지 못함", st.Label, st.CheckId, "", 0, "failed", "실행기의 판정을 읽지 못했습니다.", null, new(), null)); }
        }
        foreach (var c in choices) cbStep.Items.Add(c);
        pnlStep.Visibility = choices.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        cbStep.SelectedItem = choices.FirstOrDefault(c => c.Runnable) ?? choices.FirstOrDefault();
        txtState.Text = choices.Any(c => c.Runnable) ? "단계를 고르고, 그 단계에 맞는 수준을 고른 뒤 [이 단계 실행]을 누르세요." : "실행기가 할 수 있는 단계가 없습니다 — 각 단계의 안내를 따라 주세요.";
    }

    private void OnLevelChanged(object sender, RoutedEventArgs e) { if (IsLoaded) OnStepChanged(sender, null!); }

    private void OnStepChanged(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
    {
        if (cbStep.SelectedItem is not StepChoice st) { txtStepPlan.Text = ""; btnRun.IsEnabled = false; return; }
        var lines = new List<string> { $"실행기: {ExecName(st.Outcome)} — {st.Reason}" };
        if (st.Need >= 2) lines.Add($"이 단계는 Lv{st.Need} 입니다" + (st.Need >= 3 ? " — 실행하려면 승인 창에서 동의해야 합니다." : " — 관리자 권한이 필요합니다."));
        if (st.RiskNote is not null) lines.Add("주의: " + st.RiskNote);
        if (st.Runnable && Level < st.Need) lines.Add($"지금 고른 수준은 Lv{Level} 입니다. Lv{st.Need} 이상을 고르세요.");
        txtStepPlan.Text = string.Join("\n", lines);
        btnRun.IsEnabled = st.Runnable && !_busy;
        btnUpgrade.Visibility = st.Automation.StartsWith("driver_rollback:", StringComparison.Ordinal) && st.Risk != "lv4" ? Visibility.Visible : Visibility.Collapsed;
    }

    private void OnOpenFolder(object sender, RoutedEventArgs e)
    {
        if (_lastOut != null && Directory.Exists(_lastOut)) Process.Start(new ProcessStartInfo("explorer.exe", _lastOut) { UseShellExecute = true });
    }

    private async void OnRestore(object sender, RoutedEventArgs e)
    {
        if (_lastOut is null || Tools(out _) is not { } tools) return;
        bool change = File.Exists(Path.Combine(_lastOut, "restore-change.json"));
        if (MessageBox.Show(this, change ? "실행 전에 남긴 원복 지점대로 되돌릴까요? (바꾼 설정 · 드라이버 · 지운 프로그램을 원래대로)" + (IsElevated ? "" : "\nWindows 가 관리자 권한을 물을 거예요.")
                                         : "실행 전에 남긴 원복 지점대로 되돌릴까요? (끝낸 프로그램을 다시 켭니다)", "되돌리기", MessageBoxButton.YesNo) != MessageBoxResult.Yes) return;
        btnRestore.IsEnabled = false;
        var args = new List<string> { "restore", "--out", _lastOut };
        var (exit, _, err) = change && !IsElevated ? await Task.Run(() => ExecElevated(tools.CeExec, args, 1800)) : await Task.Run(() => Exec(tools.CeExec, args, 1800));
        string? reason = null;
        string rr = Path.Combine(_lastOut, "restore-result.json");
        if (change && File.Exists(rr)) { using var d = JsonDocument.Parse(File.ReadAllText(rr)); reason = Str(d.RootElement, "reason"); }
        txtState.Text = exit == 0 ? "되돌렸습니다. " + (reason ?? "") + " 기록 폴더의 actions.log.jsonl 에 남았습니다." : $"되돌리지 못한 것이 있습니다(종료 코드 {exit}). {reason ?? err}".Trim();
    }

    private static JsonElement? Obj(JsonElement e, string n) => e.ValueKind == JsonValueKind.Object && e.TryGetProperty(n, out var v) && v.ValueKind == JsonValueKind.Object ? v : null;
    private static IEnumerable<JsonElement> Arr(JsonElement e, string n) => e.ValueKind == JsonValueKind.Object && e.TryGetProperty(n, out var v) && v.ValueKind == JsonValueKind.Array ? v.EnumerateArray() : Enumerable.Empty<JsonElement>();
    private static string? Str(JsonElement e, string n) => e.ValueKind == JsonValueKind.Object && e.TryGetProperty(n, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
    private static double? Num(JsonElement e, string n) => e.ValueKind == JsonValueKind.Object && e.TryGetProperty(n, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetDouble() : null;
    private static int Int(JsonElement e, string n) => Num(e, n) is { } d ? (int)d : 0;
    private static bool Bool(JsonElement e, string n) => e.ValueKind == JsonValueKind.Object && e.TryGetProperty(n, out var v) && v.ValueKind == JsonValueKind.True;
}
