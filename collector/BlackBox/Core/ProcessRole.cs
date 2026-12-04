using System.Text.RegularExpressions;

namespace BlackBox.Core;

/// <summary>
/// 명령줄에서 "이 프로세스가 그 프로그램 안에서 맡은 일"만 꺼낸다 (읽기만, 2026-12-04).
///
/// 왜 필요한가: 브라우저·Electron 프로그램은 같은 이름의 프로세스를 수십 개 띄운다. CPU 기록에는 "msedge (pid 10364) 48%"만
/// 남아, 그것이 탭인지·확장 프로그램인지·GPU 프로세스인지 알 수 없었다(12/4 실험실: 확장 프로그램이 코어 하나를 계속 썼는데
/// 엔진은 후보로 올리지 못했고, 같은 기록을 읽은 모델 세 개도 답이 갈렸다). 답은 그 프로세스의 시작 명령줄에 있었다
/// (--type=renderer --extension-process). svchost 도 같다: 이름은 모두 svchost 이고 어느 서비스인지는 -s 뒤에 있다.
///
/// 꺼내는 것은 정해진 낱말뿐이다 — 프로그램이 스스로 붙이는 종류 표시(--type, --utility-sub-type, --extension-process),
/// 서비스 이름(svchost -k/-s), COM 대리 프로세스의 클래스 ID(dllhost /Processid). 주소·파일 이름·토큰 같은 나머지 인자는
/// 읽지 않고 남기지도 않는다(CLAUDE.md 6). 그래서 인자를 지우는 참여자판에서도 이 값은 남길 수 있다.
/// 값을 옮겨 적을 뿐이다 — 그 프로세스가 원인인지는 판단하지 않는다(추론은 엔진의 몫).
/// </summary>
public static partial class ProcessRole
{
    [GeneratedRegex(@"(?<![\w-])--type=([A-Za-z0-9-]{1,32})(?=\s|$|"")")]
    private static partial Regex TypeSwitch();

    [GeneratedRegex(@"(?<![\w-])--utility-sub-type=([A-Za-z0-9_.]{1,80})(?=\s|$|"")")]
    private static partial Regex UtilitySubType();

    [GeneratedRegex(@"(?<![\w-])--extension-process(?=\s|$|"")")]
    private static partial Regex ExtensionProcess();

    [GeneratedRegex(@"\s-k\s+""?([A-Za-z0-9_.-]{1,64})""?", RegexOptions.IgnoreCase)]
    private static partial Regex SvchostGroup();

    [GeneratedRegex(@"\s-s\s+""?([A-Za-z0-9_.-]{1,64})""?", RegexOptions.IgnoreCase)]
    private static partial Regex SvchostService();

    [GeneratedRegex(@"/Processid:(\{[0-9A-Fa-f-]{36}\})", RegexOptions.IgnoreCase)]
    private static partial Regex DllhostClass();

    // Firefox 의 자식 프로세스: "...firefox.exe" -contentproc ... <종류>. 종류는 명령줄의 마지막 낱말이다.
    // 아래 목록에 있는 낱말만 종류로 받는다 — 그 밖의 낱말(주소·파일 이름일 수 있다)은 남기지 않고 "contentproc" 만 적는다.
    // 어떤 낱말이 실제로 나오는지는 collector/NOTES.md 의 12/4 절에 본 것만 적는다.
    private static readonly HashSet<string> FirefoxKinds = new(StringComparer.Ordinal)
        { "tab", "gpu", "socket", "rdd", "utility", "gmplugin", "extension", "privilegedabout", "file", "web", "webIsolated", "privilegedmozilla", "forkserver" };

    /// <summary>알아볼 낱말이 없으면 null (프로그램의 본체 프로세스, 또는 종류를 명령줄에 적지 않는 프로그램).</summary>
    public static string? FromCommandLine(string? imageName, string? commandLine)
    {
        if (string.IsNullOrWhiteSpace(commandLine)) return null;
        var cmd = commandLine;
        var image = Path.GetFileNameWithoutExtension((imageName ?? "").Trim().Trim('"'));

        if (image.Equals("svchost", StringComparison.OrdinalIgnoreCase))
        {
            if (SvchostService().Match(cmd) is { Success: true } s) return "service/" + s.Groups[1].Value;
            if (SvchostGroup().Match(cmd) is { Success: true } g) return "service-group/" + g.Groups[1].Value;
            return null;
        }
        if (image.Equals("dllhost", StringComparison.OrdinalIgnoreCase))
            return DllhostClass().Match(cmd) is { Success: true } c ? "com-surrogate/" + c.Groups[1].Value.ToUpperInvariant() : null;

        // Chromium 계열(Chrome·Edge·Whale·WebView2·Electron 프로그램): --type=<종류>
        if (TypeSwitch().Match(cmd) is { Success: true } t)
        {
            var role = t.Groups[1].Value.ToLowerInvariant();
            if (UtilitySubType().Match(cmd) is { Success: true } u) role += "/" + u.Groups[1].Value;
            if (ExtensionProcess().IsMatch(cmd)) role += "+extension";
            return role;
        }

        if (cmd.Contains(" -contentproc", StringComparison.Ordinal))
        {
            var last = cmd.TrimEnd().Split(' ', StringSplitOptions.RemoveEmptyEntries)[^1].Trim('"');
            return FirefoxKinds.Contains(last) ? "contentproc/" + last : "contentproc";
        }
        return null;
    }
}
