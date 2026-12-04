namespace BlackBox.Core;

/// <summary>
/// 브라우저의 프로세스가 "크래시의 종료 코드"로 끝난 것을 자동 표시 조건으로 삼는다 (2026-12-04 06시, 읽기만).
///
/// 새로 수집하는 것은 없다 — 이미 받아 버퍼에 적던 값(etw-kernel processStop 의 종료 코드)이다.
/// 탭이나 창이 죽어도 Windows 이벤트 로그에는 아무것도 남지 않는다(브라우저가 스스로 처리한다). 그래서 12/4 02시에
/// 브라우저의 크래시 보고서 폴더를 보기 시작했는데(BrowserCrashReportSource), 그 방법에는 빈칸이 둘 있었다:
/// 네이버 웨일은 보고서 파일을 남기지 않았고, 메모리 부족으로 죽은 탭이 파일을 남기는지는 재지 못했다.
///
/// 개발용 실험실 기록 197건을 다시 읽었다(12/4 06:06, 스크래치패드 exit_codes.py):
/// - 탭 · 창 · 그래픽 프로세스 크래시와 탭의 메모리 부족 기록 24건 중 20건에, 그 브라우저의 프로세스가 아래 세 코드 가운데 하나로 끝난 기록이 있다
///   (Chrome 7 · Edge 8 · Firefox 3 · 웨일 2). 없는 4건: Firefox 창 전체 크래시 2건, 12/3 새벽의 첫 Firefox 탭 크래시 · Chrome 메모리 부족 각 1건.
/// - 그 밖의 173건(문제 없는 PC 34건 포함)에는 브라우저 프로세스가 이 세 코드로 끝난 기록이 0건이다.
///   (실험실이 프로그램을 닫을 때 남는 0xFFFFFFFF 는 1건 있었다 — 그 코드는 받지 않는다.)
///
/// 판단하지 않는다: "이 코드로 끝났다"를 적고 자동 표시를 청할 뿐이다.
///
/// 2026-12-04 10시, 받는 범위를 넓혔다(정태웅 결정 — docs/handoff.md 7절 12번 "넓히는 방향"):
/// - 코드: 위 셋에 Windows 의 크래시 등급 코드 여섯을 더했다(스택 버퍼 초과 · 잘못된 명령 · 힙 손상 · 스택 넘침 · 0 으로 나눔 · 콜백 안의 예외).
/// - 프로그램: 위 넷에 Chromium 브라우저 셋(Brave · Vivaldi · Opera), 그리고 <b>시작 기록에 Chromium 의 자식 종류(--type=…)나
///   Firefox 의 자식 표시(-contentproc)가 있던 프로세스</b>(Electron 프로그램 · WebView2 를 쓰는 프로그램 · 다른 Chromium 브라우저)를 더했다.
///   이것들은 기본 점수를 20 으로 둔다(재 본 적이 없다 — 화면이 숨기는 등급).
/// 넓힌 조건으로 개발용 213건을 다시 읽었다(12/4 10:45, 스크래치패드 exit_codes_wide.py): 진짜 브라우저 크래시 · 메모리 부족 30건 밖의
/// 183건에서 더 걸리는 것은 0건이다. 넓힌 쪽으로 걸린 진짜 사례도 아직 0건이다 — 그 기록에는 그런 사고가 없었다(미확인).
/// </summary>
public static class CrashExitCodes
{
    public const string TriggerKind = "crash-exit-code";

    /// <summary>실험실 기록에서 브라우저 프로세스의 크래시 · 메모리 부족에 남은 종료 코드.</summary>
    private static readonly Dictionary<uint, string> SeenCodes = new()
    {
        [0xC0000005] = "접근 위반",                      // Chrome · Edge · 웨일의 탭 크래시, Chrome 의 그래픽 프로세스 크래시
        [0x80000003] = "중단점 예외",                    // Firefox 의 탭 크래시, Chrome · Edge 의 창 전체 크래시
        [0xE0000008] = "메모리 부족(Chromium 계열의 코드)",   // Chrome · Edge · 웨일의 탭이 메모리 부족으로 죽음
        // 12/4 10시 넓힘: Windows 의 크래시 등급 코드. 실험실 기록의 브라우저 프로세스에서는 아직 보지 못했다
        [0xC0000409] = "스택 버퍼 초과 · 빠른 종료",
        [0xC000001D] = "잘못된 명령(프로그램의 의도적 중단에도 쓰임)",
        [0xC0000374] = "힙 손상",
        [0xC00000FD] = "스택 넘침",
        [0xC0000094] = "0 으로 나눔",
        [0xC000041D] = "콜백 안의 처리되지 않은 예외",
    };
    private static readonly HashSet<uint> MeasuredCodes = new() { 0xC0000005, 0x80000003, 0xE0000008 };

    /// <summary>실험실 기록에 있는 네 브라우저.</summary>
    private static readonly HashSet<string> Browsers = new(StringComparer.OrdinalIgnoreCase)
        { "chrome.exe", "msedge.exe", "firefox.exe", "whale.exe" };
    /// <summary>12/4 10시 넓힘: 같은 구조(Chromium)의 브라우저 — 재 본 적은 없다.</summary>
    private static readonly HashSet<string> OtherBrowsers = new(StringComparer.OrdinalIgnoreCase)
        { "brave.exe", "vivaldi.exe", "opera.exe" };

    /// <summary>시작 기록의 종류(ProcessRole)가 Chromium 의 자식(--type=…)이나 Firefox 의 자식(-contentproc)인가. 서비스 · COM 대리는 아니다.</summary>
    public static bool IsBrowserStyleChild(string? role) =>
        role is { Length: > 0 } r && !r.StartsWith("service", StringComparison.Ordinal) && !r.StartsWith("com-surrogate/", StringComparison.Ordinal)
        && r != "crashpad-handler";

    public static bool IsSeenCode(uint code) => SeenCodes.ContainsKey(code);

    /// <param name="imageName">processStop 의 프로세스 이름(실행 파일 이름).</param>
    /// <param name="exitStatus">processStop 의 종료 코드 — 부호 있는 32비트로 온다(0xC0000005 = -1073741819).</param>
    /// <param name="role">그 PID 의 시작 기록에서 꺼낸 종류(ProcessRole). 시작을 보지 못했으면 null.</param>
    /// <returns>자동 표시용 기록. 조건에 맞지 않으면 null.</returns>
    public static EventLogTrigger? Classify(string? imageName, int pid, int exitStatus, string? role, DateTimeOffset now)
    {
        string name = (imageName ?? "").Trim();
        if (name.Length == 0) return null;
        if (!name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) name += ".exe";
        bool measured = Browsers.Contains(name);
        bool browserLike = measured || OtherBrowsers.Contains(name) || IsBrowserStyleChild(role);
        if (!browserLike) return null;
        uint code = unchecked((uint)exitStatus);
        if (!SeenCodes.TryGetValue(code, out var meaning)) return null;
        // 실험실에서 잰 조합(네 브라우저 × 세 코드)은 30점, 넓힌 쪽은 20점(화면이 숨기는 등급 — 재 본 적이 없다)
        int baseScore = measured && MeasuredCodes.Contains(code) ? 30 : 20;

        string what = role is { Length: > 0 } ? $"프로세스(종류 {role}, pid {pid})" : $"프로세스(pid {pid})";
        string message = $"{name} 의 {what}가 종료 코드 0x{code:X8}({meaning})로 끝났습니다. Windows 이벤트 로그에는 남지 않는 종료입니다.";
        // 대상은 브라우저(이름)다. 끝난 자식 프로세스의 PID 는 문장에만 적고 트리거의 Pid 는 비운다 — 크래시 보고서 폴더의 표시와 같은 꼴이다.
        // PID 를 넣으면 유의성 점수가 "창이 없는 배경 프로세스"로 세고(탭은 창이 없다), 모듈 목록도 브라우저 본체가 아니라 그 자식의 것이 된다.
        return new EventLogTrigger(now, "etw-kernel", 0, "process exit code", now, message,
            name, null, null, TriggerKind, null, $"{code:x8}", null, null,
            new TriggerClass(TriggerKind, "app_crash", "single_app", baseScore,
                measured ? "브라우저의 프로세스가 크래시의 종료 코드로 끝났다" : "브라우저 구조(Chromium · Firefox)의 프로세스가 크래시의 종료 코드로 끝났다"));
    }
}
