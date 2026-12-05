namespace BlackBox.Core;

/// <summary>이벤트 로그 레코드 하나를 "트리거 종류"로 분류한 결과. Kind가 null이면 트리거가 아니다(버퍼에만 기록).</summary>
public sealed record TriggerClass(
    string? Kind,          // crash-1000 / crash-1001 / hang-1002 / hang-1001 / kernel-live / bsod-1001 / bsod-41 / power-41 / display-4101 / whea
    string SymptomType,    // 엔진 스키마 symptom.type
    string Scope,          // 엔진 스키마 symptom.scope
    int BaseScore,         // 유의성 기본 점수
    string Note)
{
    public bool IsTrigger => Kind != null;
}

/// <summary>
/// 분류에 필요한 이벤트별 부가 정보 (속성에서 뽑은 값). 모르면 null.
/// - Kernel-Power 41: BugcheckCode / SleepInProgress / PowerButtonTimestamp(0이 아니면 전원 버튼 4초 이상 누름)
/// - WER 1001 LiveKernelEvent: P1 = 라이브 덤프 코드(16진 문자열, 예 "141").
///   ReportFileTime = 보고서에 붙은 덤프 파일 이름의 날짜, ReportAgeHours = 이벤트 기록 시각 − 그 날짜(시간). 이름에 날짜가 없으면 null.
/// </summary>
public sealed record EventDetail(long? BugcheckCode = null, int? SleepInProgress = null, bool PowerButtonHeld = false, string? LiveKernelCode = null,
    DateTime? ReportFileTime = null, double? ReportAgeHours = null);

/// <summary>
/// 트리거 1단계 분류 (규칙, 비용 0). 2026-10-28 30일 재분류 + 10/29 전체 로그(2025-12~) 재검증에서 확인된 사실을 반영한다:
/// - 1001(WER)은 "보고서가 생겼다"는 이벤트라 유형(event name)별로 갈라야 하고, 절반은 크래시가 아니다.
/// - 이벤트 ID 1000 은 다른 공급자도 쓴다(이 PC: ".NET Runtime" 2건 — ASP.NET Kestrel 경고). 앱 크래시는 공급자 "Application Error" 만.
/// - Kernel-Power 41 118건이 전부 BugcheckCode 0, 그중 111건은 SleepInProgress≠0 (절전 전환 중 종료). 전부 최상위로 두면 노이즈.
/// - LiveKernelEvent 코드 141(VIDEO_ENGINE_TIMEOUT_DETECTED) 12건은 4101(디스플레이 드라이버 복구)과 같은 시각 — GPU 응답 없음 계열.
/// 순수 함수 — xUnit으로 검증한다 (BlackBox.Tests).
/// </summary>
public static class TriggerClassifier
{
    public const string BugCheckProvider = "Microsoft-Windows-WER-SystemErrorReporting";
    public const string WheaProvider = "Microsoft-Windows-WHEA-Logger";
    public const string AppErrorProvider = "Application Error";
    public const string AppHangProvider = "Application Hang";
    public const string WerProvider = "Windows Error Reporting";
    public const string KernelPowerProvider = "Microsoft-Windows-Kernel-Power";

    // WER 1001 중 크래시가 아닌 보고 유형(접두 일치). 버퍼에는 남기되 트리거하지 않는다.
    private static readonly string[] NonCrashWerPrefixes =
    {
        "RADAR_PRE_LEAK",                 // 메모리 누수 진단 보고
        "RADAR_",                         // 기타 RADAR 진단
        "StoreAgentScanForUpdatesFailure",// 스토어 업데이트 실패
        "crashpad_log",                   // Chromium crashpad 로그 업로드
        "FaultTolerantHeap",              // FTH 적용 알림
        "WindowsUpdateFailure",
        "ScriptedDiagFailure",
        "PnPDriverImportError",
        "PnPDriverNotFound",
        "PnPGenericDriverFound",
    };

    private static readonly string[] CrashWerPrefixes = { "APPCRASH", "CLR20r3", "BEX", "MoAppCrash", "MoBEX" };
    private static readonly string[] HangWerPrefixes = { "AppHang", "MoAppHang" };

    // 라이브 덤프 코드 — Microsoft Learn "Kernel live dump code reference" / Bug Check 0x141·0x117 문서
    private static readonly HashSet<string> GpuLiveCodes = new(StringComparer.OrdinalIgnoreCase) { "141", "117", "0x141", "0x117" };
    private static readonly HashSet<string> Usb3LiveCodes = new(StringComparer.OrdinalIgnoreCase) { "144", "0x144" };

    /// <summary>
    /// WER 1001의 P4([8])가 "오류 모듈 이름"인 유형인가. 유형마다 P4의 뜻이 다르다 — 크래시 계열 보고에서만 모듈로 읽는다.
    /// 11/12 실험실 게스트 실측(가상 머신 사례 덤프들의 1001 기록 53건):
    ///   APPCRASH        → FaultPlugin.dll / KERNELBASE.dll (모듈 맞음)
    ///   LiveKernelEvent → "aaaaaaaaaaaaaaaa" (라이브 덤프 매개변수)
    ///   AppHangB1       → "2cd5" (응답 없음 서명)
    ///   crashpad_log    → "0x80040827" (Edge 업데이트의 오류 코드) — 트리거는 아니지만 이벤트의 faultingModule 로 실려
    ///                     엔진이 "크래시의 오류 모듈"로 읽고 느려짐 사례의 1순위 후보로 올렸다.
    /// 크래시 계열 안에서도 CLR20r3·MoAppCrash 의 P4 뜻은 미확인 — 기존 동작(모듈로 읽음)을 유지한다.
    /// </summary>
    public static bool WerP4IsModule(string? werEventType)
    {
        string t = werEventType ?? "";
        return CrashWerPrefixes.Any(p => t.StartsWith(p, StringComparison.OrdinalIgnoreCase));
    }

    public static TriggerClass Classify(string log, int eventId, string? provider, string? werEventType, EventDetail? detail = null)
    {
        switch (log, eventId)
        {
            case ("Application", 1000):
                if (provider != null && !provider.Equals(AppErrorProvider, StringComparison.OrdinalIgnoreCase))
                    return new(null, "unknown", "unknown", 0, $"ID 1000 이지만 공급자가 {provider} — 앱 크래시 아님(버퍼만)");
                return new("crash-1000", "app_crash", "single_app", 30, "Application Error");
            case ("Application", 1002):
                if (provider != null && !provider.Equals(AppHangProvider, StringComparison.OrdinalIgnoreCase))
                    return new(null, "unknown", "unknown", 0, $"ID 1002 이지만 공급자가 {provider} — 버퍼만");
                return new("hang-1002", "freeze", "single_app", 60, "Application Hang");
            case ("Application", 1001):
                if (provider != null && !provider.Equals(WerProvider, StringComparison.OrdinalIgnoreCase))
                    return new(null, "unknown", "unknown", 0, $"ID 1001 이지만 공급자가 {provider} — 버퍼만");
                return ClassifyWer(werEventType, detail?.LiveKernelCode, detail?.ReportAgeHours);
            case ("System", 41):
                return ClassifyKernelPower41(detail);
            case ("System", 1001) when provider == BugCheckProvider:
                return new("bsod-1001", "unexpected_reboot", "system_wide", 90, "BugCheck(BSOD) 기록");
            case ("System", 4101):
                return new("display-4101", "flicker", "system_wide", 70, "디스플레이 드라이버 복구(TDR)");
            case ("System", >= 17 and <= 20) when provider == WheaProvider:
                return new("whea", "freeze", "system_wide", 90, "WHEA 하드웨어 오류");
            // 12/5 저녁(HardwareEvents): 더 받기 시작한 하드웨어 계열은 버퍼에만 — 정정된 오류 · 불량 블록은 짧은 시간에 수십 건 몰린다
            case ("System", _) when string.Equals(provider, WheaProvider, StringComparison.OrdinalIgnoreCase):
                return new(null, "unknown", "unknown", 0, "WHEA(17~20 밖 — 정정된 메모리 오류 등) — 버퍼만, 자동 표시하지 않음");
            case ("System", _) when HardwareEvents.IsStorageProvider(provider):
                return new(null, "unknown", "unknown", 0, "저장장치 오류 · 경고 — 버퍼만, 자동 표시하지 않음");
            default:
                return new(null, "unknown", "unknown", 0, "구독 대상 아님");
        }
    }

    /// <summary>
    /// Kernel-Power 41(정상 종료 없이 재시작). BugcheckCode≠0 이면 블루스크린, 0 이면 전원 계열.
    /// SleepInProgress 값의 의미는 Microsoft 공식 문서에서 확인하지 못함(미확인) — "절전 전환 중"이라는 필드명만 근거로 점수를 낮춘다.
    /// </summary>
    private static TriggerClass ClassifyKernelPower41(EventDetail? d)
    {
        if (d?.BugcheckCode is { } bc && bc != 0)
            return new("bsod-41", "unexpected_reboot", "system_wide", 90, $"비정상 재시작 + 블루스크린 코드 0x{bc:x}");
        if (d?.PowerButtonHeld == true)
            return new("power-41", "unexpected_reboot", "system_wide", 60, "전원 버튼을 길게 눌러 끈 기록 — 멈춤 때문에 강제 종료했을 수 있음");
        if (d?.SleepInProgress is { } sp && sp != 0)
            return new("power-41", "unexpected_reboot", "system_wide", 40, $"절전 전환 중 비정상 종료(SleepInProgress={sp}, 의미 미확인) — 이 PC 118건 중 111건이 이 유형");
        return new("power-41", "unexpected_reboot", "system_wide", 90, "블루스크린 코드 없이 갑자기 꺼짐(전원·하드웨어 의심)");
    }

    /// <summary>
    /// 붙은 덤프 파일이 이벤트 기록보다 이만큼(시간) 넘게 앞서면 "예전 보고서를 다시 보낸 것"으로 본다.
    /// 파일 이름의 시각이 현지 시각인지 UTC 인지는 미확인이라, 시간대 차이(최대 14시간)로는 넘지 못하는 값으로 잡았다.
    /// </summary>
    public const double StaleReportHours = 24;

    /// <summary>
    /// WER 1001 중 "다른 프로세스를 기다리다 멈췄다"는 응답 없음 보고(AppHangXProc…)인가. 이 유형은 문제 서명 P6 에 기다리던 상대의
    /// 실행 파일 이름이, P7 에 그 버전이 온다. 12/4 실험실 기록의 응답 없음 보고 19건을 다시 읽어 확인했다:
    ///   AppHangXProcB1 5건(메시지 답 · 잠금 · 프로세스 종료 대기 / 게스트 3대) — P6 이 다섯 번 모두 실제로 기다리게 한 프로그램이었다.
    ///   AppHangB1 14건(혼자 멈춘 프로그램) — P6 이 비어 있었다.
    /// 다른 이름(MoAppHangXProc 등)은 본 적이 없다(미확인) — 같은 머리말이면 같은 칸으로 읽되, 비어 있으면 아무것도 적지 않는다.
    /// </summary>
    public static bool WerNamesWaitedProcess(string? werEventType)
    {
        string t = werEventType ?? "";
        return t.StartsWith("AppHangXProc", StringComparison.OrdinalIgnoreCase) || t.StartsWith("MoAppHangXProc", StringComparison.OrdinalIgnoreCase);
    }

    private static readonly System.Text.RegularExpressions.Regex LiveReportFile = new(
        @"LiveKernelReports[^\s]*?-(\d{8})-(\d{4})\.dmp", System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.Compiled);

    /// <summary>
    /// 라이브 덤프 보고(WER 1001 LiveKernelEvent)의 메시지에 붙은 덤프 파일 이름에서 날짜를 읽는다
    /// (…\LiveKernelReports\WATCHDOG\WATCHDOG-20261112-0356.dmp → 2026-11-12 03:56). 이름에 날짜가 없으면 null.
    /// 왜 읽는가(12/4): 실험실의 GPU 게스트 두 대에서 11/12~12/4 의 44회 실행에 라이브 덤프 보고가 55건 있었는데, 전부 게스트마다
    /// 하나뿐인 11/12 의 덤프 파일을 Windows 가 부팅 몇 분 뒤마다 다시 보고한 것이었다(같은 보고서 ID). 수집기는 그때마다
    /// "방금 시스템이 멈췄다"로 자동 표시했고, 30초 안에 온 진짜 사건(프로그램 멈춤)이 그 표시에 합쳐져 증상이 뒤바뀌었다.
    /// </summary>
    public static DateTime? LiveReportFileTime(string? message)
    {
        if (string.IsNullOrEmpty(message)) return null;
        var m = LiveReportFile.Match(message);
        if (!m.Success) return null;
        return DateTime.TryParseExact(m.Groups[1].Value + m.Groups[2].Value, "yyyyMMddHHmm", System.Globalization.CultureInfo.InvariantCulture,
            System.Globalization.DateTimeStyles.None, out var at) ? at : null;
    }

    private static TriggerClass ClassifyWer(string? werEventType, string? liveKernelCode, double? reportAgeHours = null)
    {
        string t = werEventType ?? "";
        if (t.StartsWith("LiveKernelEvent", StringComparison.OrdinalIgnoreCase))
        {
            // 예전 덤프 파일을 다시 보고한 것은 지금 일어난 일이 아니다 — 버퍼에는 남기고 자동 표시는 하지 않는다
            if (reportAgeHours is > StaleReportHours)
                return new(null, "unknown", "unknown", 0, $"예전 라이브 덤프(코드 {liveKernelCode ?? "미상"})를 다시 보고한 것 — 붙은 덤프 파일이 {reportAgeHours.Value / 24:0}일 전 것(버퍼에만 기록)");
            if (liveKernelCode != null && GpuLiveCodes.Contains(liveKernelCode))
                return new("kernel-live", "flicker", "system_wide", 80, $"GPU 엔진 응답 없음(라이브 덤프 0x{liveKernelCode.Replace("0x", "")}, TDR 계열)");
            if (liveKernelCode != null && Usb3LiveCodes.Contains(liveKernelCode))
                return new("kernel-live", "freeze", "system_wide", 60, "USB3 드라이버 이상(라이브 덤프 0x144)");
            return new("kernel-live", "freeze", "system_wide", 90, $"커널 라이브 덤프(코드 {liveKernelCode ?? "미상"})");
        }
        if (NonCrashWerPrefixes.Any(p => t.StartsWith(p, StringComparison.OrdinalIgnoreCase)))
            return new(null, "unknown", "unknown", 0, $"WER 비크래시 보고({t}) — 버퍼에만 기록");
        if (HangWerPrefixes.Any(p => t.StartsWith(p, StringComparison.OrdinalIgnoreCase)))
            return new("hang-1001", "freeze", "single_app", 60, "WER 응답 없음 보고 — 1002와 중복 제거 대상");
        if (CrashWerPrefixes.Any(p => t.StartsWith(p, StringComparison.OrdinalIgnoreCase)))
            return new("crash-1001", "app_crash", "single_app", 30, "WER 크래시 보고 — 1000과 중복 제거 대상");
        if (t.Length == 0)
            return new("crash-1001", "app_crash", "single_app", 20, "WER 유형 없음");
        return new("crash-1001", "app_crash", "single_app", 20, $"WER 미분류 유형({t}) — 보수적으로 트리거, 낮은 점수");
    }
}
