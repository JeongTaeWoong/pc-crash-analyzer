namespace BlackBox.Core;

/// <summary>
/// 하드웨어 계열 이벤트 — 구독 조건 · WHEA 부품 · 덤프에 넘길 행의 상한 (2026-12-05 저녁, 정태웅 "ㅊ. 넣기", docs/hardware-signals-research.md 6절 1번).
///
/// 무엇을 더 받는가 (콘솔판의 CollectorHostOptions.HardwareSignals 일 때만 — 참여자판의 구독은 그대로):
///   · WHEA-Logger 전부. 지금까지는 17~20 만 받았다(그것은 그대로 자동 표시). 나머지(정정된 메모리 오류 47 등)는 **버퍼만** — 정정된 오류는
///     한 시간에 수천 건 날 수도 있어 자동 표시하지 않는다.
///   · 저장장치 공급자(disk · Ntfs · Microsoft-Windows-Ntfs · stornvme · storahci · volmgr)의 **오류 · 경고 수준만**(Level 1~3). Ntfs 98(정보,
///     "볼륨이 정상") 같은 정보 수준은 이 PC 90일에 141건이라 뺀다. 이것도 **버퍼만** — 불량 블록(disk 7)은 이 PC 에서 1분 안에 26건이 몰렸다.
/// 공급자 이름은 이 PC 에 등록된 이름을 Get-WinEvent -ListProvider 로 확인했다(12/5). 엔진은 이 행들을 이미 읽는다
/// (engine/src/signals.cpp — isWheaEvent · wheaComponent · isDiskEvent).
/// </summary>
public static class HardwareEvents
{
    public const string WheaProvider = "Microsoft-Windows-WHEA-Logger";

    public static readonly string[] StorageProviders = { "disk", "Ntfs", "Microsoft-Windows-Ntfs", "stornvme", "storahci", "volmgr" };

    /// <summary>System 로그 구독에 더하는 조건(XPath — EventLogSource 의 기존 조건과 or 로 묶는다).</summary>
    public static string SubscriptionCondition =>
        $"(Provider[@Name='{WheaProvider}']) or (Provider[{string.Join(" or ", StorageProviders.Select(p => $"@Name='{p}'"))}] and (Level=1 or Level=2 or Level=3))";

    public static bool IsStorageProvider(string? provider) =>
        provider != null && StorageProviders.Any(p => string.Equals(p, provider, StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// WHEA 이벤트가 말하는 부품 — 엔진의 events[].component(memory | cpu | pcie). 이 PC 에 등록된 WHEA-Logger 의 이벤트 정의(메시지 틀 ·
    /// 데이터 칸)로 확인했다(12/5, Get-WinEvent -ListProvider): 17 = PCI Express 칸(Bus · Device · Function · VendorID …) "구성 요소: %5",
    /// 18 · 19 = "보고 주체 구성 요소: 프로세서 코어", 20 = "구성 요소: AMD Northbridge"(CPU 안의 메모리 제어기 쪽 — cpu 로 둔다),
    /// 46 · 47 = "구성 요소: 메모리". 그 밖(1 · 2 · 3 = 원시 레코드만)은 부품을 말하지 않는다 — null(엔진은 빈 값으로 받는다).
    /// 실제 WHEA 사건은 이 PC 90일에 0건이라, 정의로 확인한 것이지 실제 기록으로 본 것은 아니다.
    /// </summary>
    public static string? WheaComponent(int eventId) => eventId switch
    {
        17 => "pcie",
        18 or 19 or 20 => "cpu",
        46 or 47 => "memory",
        _ => null,
    };

    /// <summary>덤프의 events[] 에 (공급자, id) 묶음마다 넘기는 행의 상한. 넘으면 가장 최근 것만 남기고 버린 수를 events_capped 에 적는다.</summary>
    public const int RowsPerGroup = 20;

    /// <summary>상한을 거는 행인가: 이번에 더 받기 시작한 하드웨어 계열(WHEA · 저장장치)만. 앱 크래시 등 예전부터 받던 행은 그대로 둔다.</summary>
    public static bool IsCapped(string? provider) =>
        string.Equals(provider, WheaProvider, StringComparison.OrdinalIgnoreCase) || IsStorageProvider(provider);
}
