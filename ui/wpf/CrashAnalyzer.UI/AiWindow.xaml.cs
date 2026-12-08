using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using CrashAnalyzer.Ai;
using CrashAnalyzer.UI.Models;
using CrashAnalyzer.UI.Services;

namespace CrashAnalyzer.UI;

/// <summary>
/// AI 설명 창 (2026-11-16). 화면은 판단하지 않는다 — 묶음·호출·권고 검사는 CrashAnalyzer.Ai 가 하고 여기서는 보여 주기만 한다.
///  - 키는 제품에 없다. 사용자가 등록한 자기 키로만 보낸다(KeyStore, 사용자 계정으로 암호화).
///  - [AI 에게 묻기]를 누르기 전에는 요금이 드는 요청을 보내지 않는다. 창을 열면 무엇을 보낼지와 예상 요금만 보여 준다
///    (입력 토큰 수 세기는 무료 호출이고, 키가 있을 때만 한다).
///  - 권고 검사에 걸린 조치는 지우지 않고 경고를 붙여 보여 준다.
///  - 2026-12-04(정태웅 결정 — docs/handoff.md 7절 17번): 묶음 b4 · 지시문 p6 · 엔진의 진단을 같이 보낸다(방법 A4).
///    엔진의 진단은 평가 도구와 같은 명령(crash_engine diagnose &lt;스냅샷&gt; --json)으로 이 창이 직접 얻는다 — 화면의 검진(실행 방식 guide/auto)과
///    따로 돌려야 평가에서 잰 입력과 같다. 엔진이 돌지 못하면 기록 요약만 보내고 그렇다고 알린다.
/// </summary>
public partial class AiWindow : Window
{
    private readonly string _snapshotPath;
    private readonly string _baseText;          // 증거 묶음(+ 엔진의 진단) — 늘 보낸다
    private string? _rawSection;                // 원본의 짧은 표기 — 사용자가 고를 때만 (2026-12-04)
    private readonly string _withEngine;
    private readonly int _itemCount;
    private readonly IReadOnlySet<string> _ids;
    private CancellationTokenSource? _cts;

    private string UserText => _baseText + EvidenceBundle.UserNoteSection(txtNote?.Text) + (_rawSection ?? "");
    private readonly bool _hasRaw;              // 스냅샷 옆에 원본(events.json · snapshot.json)이 있다
    /// <summary>2026-12-05(정태웅: "넣고 기본으로 키기"): AI 가 원본을 도구로 골라 읽는다(방법 P3). 원본 전체를 붙일 때는 쓰지 않는다.</summary>
    private bool AgentOn => _hasRaw && chkAgent.IsChecked == true && _rawSection is null;

    public AiWindow(string snapshotPath)
    {
        InitializeComponent();
        _snapshotPath = snapshotPath;
        using var doc = JsonDocument.Parse(File.ReadAllText(snapshotPath));
        string? engineNote = null;
        using var diag = AiPrompt.Input == "A4" ? EngineDiagnosis(snapshotPath, out engineNote) : null;
        var bundle = EvidenceBundle.ForProduct(doc.RootElement, diag?.RootElement);
        _baseText = EvidenceBundle.UserMessage(bundle.Text);
        // 2026-12-06: 증상 창에서 적은 "무엇을 하던 중이었나요"(symptom.user_note)가 있으면 미리 채운다 — 고쳐 쓸 수 있다
        if (doc.RootElement.TryGetProperty("symptom", out var symEl) && symEl.ValueKind == JsonValueKind.Object &&
            symEl.TryGetProperty("user_note", out var noteEl) && noteEl.ValueKind == JsonValueKind.String)
            txtNote.Text = noteEl.GetString() ?? "";
        _itemCount = bundle.Ids.Count;
        _ids = bundle.Ids;
        _withEngine = AiPrompt.Input != "A4" ? ""
            : diag != null ? " 규칙 엔진의 진단을 참고 자료로 함께 보냅니다(AI 는 엔진도 틀릴 수 있다고 듣고, 기록과 맞춰 봅니다)."
            : " 규칙 엔진의 진단은 붙이지 못해 기록 요약만 보냅니다(" + engineNote + ").";
        string? dumpDir = Path.GetDirectoryName(Path.GetFullPath(snapshotPath));
        _hasRaw = dumpDir is not null && File.Exists(Path.Combine(dumpDir, "events.json")) && File.Exists(Path.Combine(dumpDir, "snapshot.json"));
        if (!_hasRaw)
        {
            chkRaw.IsEnabled = false;
            chkRaw.ToolTip = "이 기록에는 원본(events.json · snapshot.json)이 없습니다.";
            chkAgent.IsChecked = false;
            chkAgent.IsEnabled = false;
            txtAgent.Text = "이 기록에는 원본이 없어 정리한 자료로만 묻습니다.";
        }
        ShowSendText();

        foreach (var m in Pricing.Models) cboModel.Items.Add(new ComboBoxItem { Content = m.Label, Tag = m.Id, ToolTip = m.Note });
        cboModel.SelectedIndex = 0;
        Loaded += async (_, _) => { RefreshKey(); await RefreshCostAsync(); };
        Closed += (_, _) => _cts?.Cancel();
    }

    private void ShowSendText()
    {
        txtSend.Text = $"이 기록에서 정리한 증거 {_itemCount}개 항목(약 {_baseText.Length:N0}자)을 보냅니다.{_withEngine} "
                       + (_rawSection is not null ? $"원본 기록도 값을 빼지 않고 짧게 적어 함께 보냅니다(약 {_rawSection.Length:N0}자). 파일 내용, 키 입력, 화면은 보내지 않습니다."
                          : AgentOn ? "AI 가 필요하다고 보면 원본 기록에서 고른 조각을 더 보냅니다(한 번에 8번 · 9만 자까지 — 보낸 것은 답 아래에 보입니다). 파일 내용, 키 입력, 화면은 보내지 않습니다."
                          : "원본 기록, 파일 내용, 키 입력, 화면은 보내지 않습니다.");
        const int Preview = 30_000;
        txtBundle.Text = _rawSection is null || _rawSection.Length <= Preview
            ? UserText
            : _baseText + _rawSection[..Preview] + $"\n… (이하 {_rawSection.Length - Preview:N0}자는 여기서 줄였습니다 — 보낼 때는 전부 보냅니다)";
    }

    /// <summary>원본까지 보내기: 짧게 적고 되돌려 확인한 뒤에만 붙인다. 크기와 요금은 RefreshCostAsync 가 다시 잰다.</summary>
    /// <summary>"무엇을 하던 중이었나요" 를 고치면 보낼 내용 미리 보기를 다시 그린다(요금 어림은 한 줄로는 거의 바뀌지 않아 다시 재지 않는다).</summary>
    private void OnNoteChanged(object sender, System.Windows.Controls.TextChangedEventArgs e)
    {
        if (IsLoaded) ShowSendText();
    }

    private void OnAgentToggled(object sender, RoutedEventArgs e)
    {
        if (!IsLoaded) return;
        ShowSendText();
        RefreshAgentNote();
    }

    private void RefreshAgentNote()
    {
        if (!_hasRaw) return;
        chkAgent.IsEnabled = _rawSection is null;
        txtAgent.Text = _rawSection is not null
            ? "원본 전체를 함께 보내므로 골라 읽기는 쓰지 않습니다."
            : chkAgent.IsChecked == true
                ? "개발용 23건에서 답은 정리한 자료만 보낼 때와 같았고, 원본은 애매할 때만 읽었습니다(23번 중 10번). 읽으면 요청이 몇 번 더 나가 요금이 약 2배입니다(Haiku 답 1개 약 0.004달러)."
                : "끔 — 정리한 자료(와 엔진의 진단)만 한 번 보냅니다.";
    }

    private async void OnRawToggled(object sender, RoutedEventArgs e)
    {
        if (!IsLoaded) return;
        if (chkRaw.IsChecked != true)
        {
            _rawSection = null;
            txtRaw.Visibility = Visibility.Collapsed;
        }
        else
        {
            chkRaw.IsEnabled = false;
            txtRaw.Visibility = Visibility.Visible;
            txtRaw.Text = "원본을 짧게 적고 되돌려 확인하는 중…";
            string dumpDir = Path.GetDirectoryName(Path.GetFullPath(_snapshotPath))!;
            var r = await Task.Run(() => RawCompact.FromDumpFolder(dumpDir));
            chkRaw.IsEnabled = true;
            if (!r.Lossless)
            {
                _rawSection = null;
                chkRaw.IsChecked = false;
                txtRaw.Visibility = Visibility.Visible;
                txtRaw.Text = "원본은 보내지 않습니다 — " + r.Note;
                return;
            }
            _rawSection = RawCompact.UserSection(r.Text);
            txtRaw.Text = $"원본 {r.RawChars:N0}자 → 짧게 {r.Text.Length:N0}자 (약 {(double)r.RawChars / Math.Max(1, r.Text.Length):0.0}분의 1, 값은 그대로 — 되돌려 원본과 같은지 확인함). "
                          + "시험(66건)에서 원본만 준 쪽은 정리한 자료를 준 쪽보다 덜 맞혔습니다. 둘을 같이 주는 조합은 재지 않았습니다.";
        }
        ShowSendText();
        RefreshAgentNote();
        await RefreshCostAsync();
    }

    private string Model => (cboModel.SelectedItem as ComboBoxItem)?.Tag as string ?? Pricing.Models[0].Id;

    /// <summary>평가 도구(eval/cases.py engine_output)와 같은 명령으로 엔진의 진단을 얻는다. 실패하면 null 과 그 까닭.</summary>
    internal static JsonDocument? EngineDiagnosis(string snapshotPath, out string? why)
    {
        why = null;
        try
        {
            string? root = RepoPaths.FindRepoRoot();
            if (root is null) { why = "엔진 폴더를 찾지 못함"; return null; }
            string exe = RepoPaths.ResolveEnginePath(root);
            string outPath = Path.Combine(RepoPaths.SessionDir(), $"ai_engine_{DateTime.Now:HHmmssfff}.json");
            var psi = new ProcessStartInfo(exe) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
            foreach (var a in new[] { "diagnose", Path.GetFullPath(snapshotPath), "--json", outPath }) psi.ArgumentList.Add(a);
            using var p = Process.Start(psi);
            if (p is null) { why = "엔진을 시작하지 못함"; return null; }
            p.StandardOutput.ReadToEndAsync();
            p.StandardError.ReadToEndAsync();
            if (!p.WaitForExit(30_000)) { try { p.Kill(true); } catch { } why = "엔진이 30초 안에 끝나지 않음"; return null; }
            if (p.ExitCode != 0 || !File.Exists(outPath)) { why = $"엔진 종료 코드 {p.ExitCode}"; return null; }
            var d = JsonDocument.Parse(File.ReadAllText(outPath));
            try { File.Delete(outPath); } catch { }
            return d;
        }
        catch (Exception ex) { why = ex.Message; return null; }
    }

    private void RefreshKey()
    {
        string? key = KeyStore.Load();
        bool has = !string.IsNullOrEmpty(key);
        txtKey.Text = has
            ? $"등록된 키: {KeyStore.Masked(key)} — 이 PC 의 이 Windows 계정으로만 풀 수 있게 보관합니다. 요금은 이 키의 계정에 청구됩니다."
            : "이 프로그램에는 API 키가 들어 있지 않습니다. 자기 키를 등록하면 그 키로 AI 에 묻습니다. (키가 없어도 검진 결과 화면의 엔진 진단은 그대로 쓸 수 있습니다.)";
        btnKey.Content = has ? "키 바꾸기…" : "키 등록…";
        btnKeyDelete.Visibility = has ? Visibility.Visible : Visibility.Collapsed;
        btnAsk.IsEnabled = has;
        btnKnownFix.IsEnabled = has;                      // 2026-12-06: 알려진 해결책 찾기도 키가 있어야 한다
    }

    /// <summary>보내기 전 크기 재기(2026-12-04): 키가 있으면 무료 토큰 세기로, 없으면 글자 수로 어림해 모델의 한도 · 요금 구간과 견준다.
    /// 한도를 넘으면 [AI 에게 묻기]를 끈다(요청 쪽에서도 한 번 더 막는다 — ClaudeDiagnosis.RunAsync).</summary>
    private async Task RefreshCostAsync()
    {
        string model = Model, text = UserText;
        string? key = KeyStore.Load();
        if (string.IsNullOrEmpty(key))
        {
            var est = InputSize.Assess(model, InputSize.Estimate(text), measured: false);
            txtCost.Text = est.Text + " 키를 등록하면 정확히 세고 보낼 수 있습니다.";
            return;
        }
        txtCost.Text = "입력 크기를 세는 중…";
        var (status, tokens, _) = await ClaudeDiagnosis.CountAsync(key, model, text);
        if (model != Model || text != UserText) return;               // 그사이 모델이나 보낼 내용이 바뀌었다
        if (status != "ok") { txtCost.Text = ClaudeDiagnosis.StatusText(status); btnAsk.IsEnabled = false; return; }
        var a = InputSize.Assess(model, tokens, measured: true);
        txtCost.Text = a.Text + (a.Status == "ok" ? $" ({Pricing.Of(model).Note})" : "") + (AgentOn ? " 원본을 더 읽으면 요청이 몇 번 더 나갑니다(최대 12번)." : "");
        btnAsk.IsEnabled = a.Status != "too_large";
    }

    private async void OnModelChanged(object sender, SelectionChangedEventArgs e) { if (IsLoaded) await RefreshCostAsync(); }

    private async void OnKeySet(object sender, RoutedEventArgs e)
    {
        var dlg = new KeyDialog { Owner = this };
        if (dlg.ShowDialog() == true && dlg.ApiKey is { Length: > 0 } k) KeyStore.Save(k);
        RefreshKey();
        await RefreshCostAsync();
    }

    private async void OnKeyDelete(object sender, RoutedEventArgs e)
    {
        if (MessageBox.Show(this, "등록된 API 키를 이 PC 에서 지울까요?", "키 지우기", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
        KeyStore.Delete();
        RefreshKey();
        await RefreshCostAsync();
    }

    private async void OnAsk(object sender, RoutedEventArgs e)
    {
        btnAsk.IsEnabled = false;
        pnlAnswer.Visibility = Visibility.Collapsed;
        txtStatus.Visibility = Visibility.Visible;
        txtStatus.Text = "AI 에 묻는 중입니다… (보통 10~40초)";
        txtUsage.Text = "";
        _cts = new CancellationTokenSource();
        AiResult r;
        try
        {
            RawTools? tools = null;
            if (AgentOn)
            {
                string dumpDir = Path.GetDirectoryName(Path.GetFullPath(_snapshotPath))!;
                tools = await Task.Run(() => RawTools.FromDumpFolder(dumpDir));
            }
            r = tools is null
                ? await ClaudeDiagnosis.RunAsync(KeyStore.Load(), Model, UserText, _cts.Token)
                : await ClaudeDiagnosis.RunAgentAsync(KeyStore.Load(), Model, UserText, tools, _cts.Token, new Progress<string>(s => txtStatus.Text = s));
        }
        finally { btnAsk.IsEnabled = KeyStore.Exists(); }
        Show(r);
    }

    /// <summary>
    /// 알려진 해결책 찾기 (2026-12-06, 정태웅: "바. 넣기"). 진단에 보내는 글 + 끝난 프로그램의 파일 정보 + 사용자가 적은 한 줄을 보내고,
    /// AI 가 웹 검색으로 그 프로그램의 알려진 버그와 고친 판을 찾는다(KnownFixLookup — 평가 도구 eval/web_fix.py 의 W2 와 같은 글 · 같은 호출).
    /// </summary>
    private async void OnKnownFix(object sender, RoutedEventArgs e)
    {
        btnKnownFix.IsEnabled = false;
        pnlKnownFix.Visibility = Visibility.Visible;
        txtFixHead.Text = "웹에서 찾는 중입니다… (보통 20~60초)";
        txtFixHow.Text = "";
        txtFixSources.Inlines.Clear();
        txtFixMeta.Text = "";
        KnownFixResult k;
        try
        {
            using var doc = JsonDocument.Parse(await File.ReadAllTextAsync(_snapshotPath));
            string text = KnownFixLookup.UserText(_baseText, doc.RootElement, txtNote.Text);
            k = await KnownFixLookup.LookupAsync(KeyStore.Load(), Model, text);
        }
        catch (Exception ex) when (ex is IOException or JsonException)
        {
            txtFixHead.Text = "이 기록을 다시 읽지 못했습니다: " + ex.GetType().Name;
            btnKnownFix.IsEnabled = KeyStore.Exists();
            return;
        }
        btnKnownFix.IsEnabled = KeyStore.Exists();
        ShowKnownFix(k);
    }

    /// <summary>알려진 해결책 찾기의 결과를 화면에 옮긴다. 화면은 판단하지 않는다 — 받은 것을 그대로 보이고, 출처는 눌러서 열 수 있게만 한다.</summary>
    public void ShowKnownFix(KnownFixResult k)
    {
        pnlKnownFix.Visibility = Visibility.Visible;
        txtFixSources.Inlines.Clear();
        if (k.Status != "ok")
        {
            txtFixHead.Text = KnownFixLookup.StatusText(k.Status);
            txtFixHow.Text = "";
            txtFixMeta.Text = k.CostUsd > 0 ? $"{k.CostUsd:0.0000} 달러" : "";
            return;
        }
        string installed = k.InstalledVersion is null ? "" : $" (지금 깔린 판 {k.InstalledVersion})";
        txtFixHead.Text = k.Found ? $"고친 판: {k.FixedIn}{installed} — {k.Program}" : $"고친 판을 확인하지 못했습니다{installed} — {k.Program}";
        txtFixHow.Text = k.HowToFix ?? "";
        if (k.Sources.Count > 0)
        {
            txtFixSources.Inlines.Add(new System.Windows.Documents.Run("출처: "));
            for (int i = 0; i < k.Sources.Count; i++)
            {
                if (i > 0) txtFixSources.Inlines.Add(new System.Windows.Documents.Run("  ·  "));
                var link = new System.Windows.Documents.Hyperlink(new System.Windows.Documents.Run(k.Sources[i])) { NavigateUri = new Uri(k.Sources[i]) };
                link.RequestNavigate += (_, a) =>
                {
                    // http · https 주소만 연다(KnownFixLookup.Parse 가 이미 걸렀다 — 한 번 더 본다)
                    if (a.Uri.Scheme == Uri.UriSchemeHttps || a.Uri.Scheme == Uri.UriSchemeHttp)
                        try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(a.Uri.AbsoluteUri) { UseShellExecute = true })?.Dispose(); } catch (Exception) { /* 브라우저를 열지 못함 */ }
                    a.Handled = true;
                };
                txtFixSources.Inlines.Add(link);
            }
        }
        string conf = k.Confidence switch { "high" => "높음", "medium" => "중간", "low" => "낮음", var x => x ?? "?" };
        txtFixMeta.Text = (k.Queries.Count > 0 ? "검색어: " + string.Join(" / ", k.Queries) + " · " : "검색하지 않음 · ")
                          + $"확신 {conf} · {k.CostUsd:0.0000} 달러 · {Pricing.Of(k.Model).Label} · 찾기 {KnownFixLookup.Version}. AI 가 찾은 것이라 틀릴 수 있습니다 — 출처를 열어 확인하세요.";
    }

    /// <summary>받은 결과를 화면에 옮긴다 (--shot-ai 자가 검수에서도 쓴다).</summary>
    public void Show(AiResult r)
    {
        txtUsage.Text = r.InputTokens > 0
            ? $"실제 사용: 입력 {r.InputTokens:N0} · 출력 {r.OutputTokens:N0} 토큰 · {r.CostUsd:0.0000} 달러 · {Pricing.Of(r.Model).Label}" + (r.Reads is null && r.Attempts > 1 ? $" · {r.Attempts}번 물음(첫 답이 잘림)" : "")
              + $" · 지시문 {AiPrompt.PromptVersion} · 묶음 {AiPrompt.BundleVersion} · 방법 {AiPrompt.Input}" + (_rawSection is null ? "" : " + 원본(짧게)")
              + (r.Reads is null ? "" : $" + 원본 골라 읽기(P3 {AiPrompt.AgentVersion}) · 요청 {r.Attempts}번")
            : "";
        if (r.Answer is null)
        {
            txtStatus.Visibility = Visibility.Visible;
            txtStatus.Text = ClaudeDiagnosis.StatusText(r.Status);
            pnlAnswer.Visibility = Visibility.Collapsed;
            return;
        }
        // 원본에서 받은 조각의 번호([raw1] …)도 근거로 쓸 수 있다
        bool Known(string id) => _ids.Contains(id) || (r.Reads is { } rs && id.StartsWith("raw", StringComparison.Ordinal) && int.TryParse(id[3..], out int n) && n >= 1 && n <= rs.Count);
        var a = r.Answer;
        txtStatus.Visibility = Visibility.Collapsed;
        pnlAnswer.Visibility = Visibility.Visible;
        txtVerdict.Text = a.VerdictText;
        txtExplain.Text = a.Explanation;

        icCands.ItemsSource = a.Candidates.Select((c, i) => new CandRow(
            $"{i + 1}. {c.Name}",
            "확신 " + c.Confidence switch { "high" => "높음", "medium" => "중간", "low" => "낮음", var x => x },
            c.Reason,
            c.EvidenceIds.Count == 0 ? "" : "근거 항목: " + string.Join(", ", c.EvidenceIds) + (c.EvidenceIds.Any(id => !Known(id)) ? "  (보낸 자료에 없는 번호가 있습니다)" : ""))).ToList();
        txtNoCand.Visibility = a.Candidates.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

        icActs.ItemsSource = a.Actions.Select((x, i) =>
        {
            var warns = r.Findings.Where(f => f.ActionIndex == i).Select(f => "권고 검사: " + f.Why).ToList();
            var (bg, fg, text) = LevelStyle(x.Level);
            return new ActRow(text, bg, fg, x.Action, "대상: " + x.Target, x.Why, string.Join("\n", warns), warns.Count > 0 ? Visibility.Visible : Visibility.Collapsed);
        }).ToList();
        txtNoAct.Visibility = a.Actions.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        txtCheck.Text = r.Findings.Count == 0
            ? "권고 검사: 걸린 조치가 없습니다(백신 끄기, Windows 재설치, 원인 후보에 없는 드라이버·런타임·하드웨어를 건드리는 조치를 코드로 확인)."
            : $"권고 검사: 조치 {r.Findings.Select(f => f.ActionIndex).Distinct().Count()}개에 주의 표시를 붙였습니다. 지우지는 않았습니다.";
        if (r.Reads is null) txtReads.Visibility = Visibility.Collapsed;
        else
        {
            txtReads.Visibility = Visibility.Visible;
            txtReads.Text = r.Reads.Count == 0
                ? "원본: AI 는 원본을 더 읽지 않고 정리한 자료로 답했습니다."
                : $"원본에서 AI 가 더 읽은 것 {r.Reads.Count}번 · {r.Reads.Sum(x => x.Chars):N0}자 (근거 번호 raw1~raw{r.Reads.Count}): "
                  + string.Join(" / ", r.Reads.Select((x, i) => $"{i + 1}) {x.What}"));
        }
    }

    /// <summary>창의 내용을 PNG 로 저장한다 (화면 밖에서 그린 창 — 사용자 화면을 찍지 않는다).</summary>
    public void SavePng(string path)
    {
        var root = (FrameworkElement)Content;
        var dpi = VisualTreeHelper.GetDpi(this);
        var bmp = new System.Windows.Media.Imaging.RenderTargetBitmap(
            (int)Math.Ceiling(root.ActualWidth * dpi.DpiScaleX), (int)Math.Ceiling(root.ActualHeight * dpi.DpiScaleY), dpi.PixelsPerInchX, dpi.PixelsPerInchY, PixelFormats.Pbgra32);
        var dv = new DrawingVisual();
        using (var dc = dv.RenderOpen())
        {
            dc.DrawRectangle(Background, null, new Rect(0, 0, root.ActualWidth, root.ActualHeight));
            dc.DrawRectangle(new VisualBrush(root), null, new Rect(0, 0, root.ActualWidth, root.ActualHeight));
        }
        bmp.Render(dv);
        var enc = new System.Windows.Media.Imaging.PngBitmapEncoder();
        enc.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(bmp));
        using var fs = File.Create(path);
        enc.Save(fs);
    }

    private static (Brush Bg, Brush Fg, string Text) LevelStyle(string level) => level switch
    {
        "Lv0" => (Ui.GuideBg, Ui.GuideFg, "Lv0 관찰"),
        "Lv1" => (Ui.AutoBg, Ui.AutoFg, "Lv1 일시 조치"),
        "Lv2" => (Ui.ConfirmBg, Ui.ConfirmFg, "Lv2 설정 변경"),
        "Lv3" => (Ui.ManualBg, Ui.ManualFg, "Lv3 시스템 변경"),
        "Lv4" => (Ui.GuideBg, Ui.GuideFg, "Lv4 직접 하기"),
        _ => (Ui.GuideBg, Ui.GuideFg, level),
    };

    public sealed record CandRow(string Title, string Confidence, string Reason, string Evidence);
    public sealed record ActRow(string LevelText, Brush LevelBg, Brush LevelFg, string Action, string Target, string Why, string Warn, Visibility WarnVisibility);
}
