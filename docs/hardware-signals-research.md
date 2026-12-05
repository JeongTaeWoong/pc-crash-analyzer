# 하드웨어 신호 연구 — 무엇을 어디서 읽고, 사건과 어떻게 엮나 (2026-12-05)

정태웅 요청(12/5): "하드웨어 정보를 불러올 방법 및 추적할 방법 연구". 이 문서는 **연구와 스파이크 결과**이고 제품 코드는 바꾸지 않았다.

- 방법: 영역마다 후보 방법을 공식 문서로 확인하고, CLAUDE.md 작업 방식대로 **5초짜리 읽기 전용 스파이크**로 이 PC 에서 값이 나오는지 봤다.
- 이 PC: Ryzen 7 9800X3D · RTX 4070 Ti SUPER(드라이버 621.40) · ASUS TUF GAMING B850M-PLUS(BIOS 1022, 2025-03-05) · DDR5 48 GB × 2 · NVMe 3 + SATA HDD 1 · Windows 11 Enterprise 26300(한국어).
- 권한: **이 세션은 관리자가 아니다.** 관리자가 필요한 것은 시도해 거부되는 것까지 보고 "권한 필요"로 적었다.
- 아무것도 설치하지 않았고(PawnIO · LHM 드라이버 · PresentMon 포함), 레지스트리 · 서비스 · 설정을 바꾸지 않았고, 부하 시험을 하지 않았다. 게임은 꺼져 있었다.
- 분류는 수집기 NOTES 의 넷: **검증됨**(이 PC 에서 값 확인) · **미지원**(이 PC · 이 구성에서 불가) · **권한 필요** · **미확인**(시험하지 않았거나 뜻을 문서로 확인하지 못함).

## 0. 한눈에

1. **엔진은 하드웨어 칸을 이미 읽을 줄 안다. 빈칸은 수집기다.** 엔진의 스냅샷 규격(`engine/docs/snapshot_schema.md` v1.2)과 규칙(`engine/src/signals.cpp`)에는 온도 · 스로틀링 · GPU 전력 제한 사유 · 디스크 오류 이벤트 · 저장장치 건강(`storage.disks[]`) · 장치 연결 끊김 · 랜 링크가 있다.
   그런데 지금 수집기가 엔진에 넘기는 하드웨어 값은 **GPU 온도 · GPU 클럭 둘**과 이벤트 41 · 4101 · WHEA 17~20 · BugCheck 1001 · 프로세서 속도 제한(37)뿐이다(1절 표).
2. **드라이버를 깔지 않고, 관리자 없이** 이 PC 에서 값이 나온 것: CPU 성능 비율 · 주파수 카운터, NVML(GPU 스로틀 사유 비트 · 온도 · 전력 · 클럭 · PCIe), PCIe 링크 현재/최대(장치 속성), 메모리 정격/설정 속도, 디스크 건강 상태, 이벤트 로그의 디스크 · 전원 · WHEA, **PnP 설정 기록의 드라이버 변경 이력(장치 · inf · 버전 · 날짜)**, 모니터 연결 정보, 실시간 장치 알림 등록, BIOS 판.
3. **못 읽는 것**: 이 데스크톱의 CPU 온도(드라이버 없이는 출처가 없다 — 미지원), SMART 상세 · 디스크 온도 · 마모(권한 필요), 프레임 타임(ETW — 관리자 또는 Performance Log Users 필요).
4. **이 PC 에도 실제 하드웨어 흔적이 있다**(개발용 관찰 — 발표 숫자가 아니다): NVMe 한 개에 불량 블록 이벤트(disk 7) 26건이 11/16 02:58~02:59 에 몰려 있고, 지금은 없는 디스크의 페이징 오류(disk 51) 2건(11/24), Kernel-Power 41 1건(11/04, BugcheckCode 0 · PowerButtonTimestamp 0), 메모리가 정격 4800 보다 높은 6000 으로 설정(EXPO/XMP 로 보임). **수집기는 이 가운데 41 만 받는다.**

## 1. 지금 상태 — 엔진이 읽는 칸과 수집기가 채우는 칸

| 엔진이 읽는 칸 | 엔진 규칙(요약) | 수집기가 지금 채우나 |
|---|---|---|
| `sensors.samples[].gpu_temp` | 87 ℃ 이상이면 온도 근거 | 채움(LHM, 2초) |
| `sensors.samples[].cpu_temp` | 95 ℃ 이상 | **안 채움**(이 PC 미지원) |
| `sensors.samples[].throttling` · `gpu_power_limit_reason` | 참이거나 `thermal` 이면 온도 근거 | **안 채움** — LHM 0.9.7 에 스로틀 사유 센서가 없다(collector-status 4절) |
| `events[]` WHEA(`component` memory · pcie · cpu) | 부품별로 메모리 · 연결 후보에 근거 | 17~20 만 구독 — **47(정정된 메모리 오류 — 커뮤니티 자료 기준)은 빠진다** |
| `events[]` disk · Ntfs · storahci, id 7 · 11 · 51 · 153 | 저장장치 후보 근거 + 해결 후 검증 | **구독 안 함** |
| `storage.disks[]` health · 섹터 | warning/bad 면 경고 | **안 채움** |
| `events[]` usb · monitor · pnp 공급자 | 연결 끊김 근거 | **안 채움** |
| `events[]` 랜카드 링크 끊김 | 2번 이상이면 드라이버 근거 | **안 채움** |
| `events[]` 41 · 4101 · BugCheck 1001 | 전원 · GPU 드라이버 · 블루스크린 | 채움 |
| `change_history[]` kind `driver_update` | 시간 상관(변경 직후 증상) | 설치 프로그램 · Windows 업데이트 이력만 — **장치 드라이버 변경은 따로 없다** |

엔진의 예시 기록(`engine/data/samples/s5_thermal_fps_drop.json` · `s9_power_reboot.json` · `s10_memory_whea.json` · `s11_storage_freeze.json`)은 이 칸들을 채운 손으로 쓴 기록이다 — 실제 수집기 기록에서는 이 규칙들이 거의 켜질 수 없다.

## 2. 영역별 방법

각 항목: 출처 · 권한 · 범위 · 부담 · 넣을 자리(링버퍼 상시 / 표시 순간 / 이벤트 로그 되읽기) · 엔진 규칙의 모양 · 이 PC 결과 · 분류.

### 2.1 CPU 클럭 · 스로틀 · 온도

| 방법 | 이 PC 결과 | 분류 |
|---|---|---|
| 성능 카운터 `Processor Information(_Total)\% Processor Performance` · `% Processor Utility` · `% of Maximum Frequency` · `Processor Frequency` (영어 이름, .NET `PerformanceCounter`) | 유휴에서 93.19 · 2.85 · 76 · 4700 MHz. 한 번 읽기 약 0.4초(두 번 샘플) — 카테고리 첫 열기 4.5초 | 값 **검증됨**, 스로틀 판정에 쓰는 해석은 **미확인**(Microsoft 문서에서 정의를 찾지 못함. 부하 상태에서 재야 한다) |
| 이벤트 Kernel-Processor-Power **55**(부팅 때 프로세서 정보) | `NominalFrequency=4700 · MaximumPerformancePercent=112 · MinimumPerformancePercent=63 · MinimumThrottlePercent=12` (30일 288건 — 프로세서마다) | **검증됨** — 위 카운터를 해석할 기준값(이 CPU 는 정격의 112% 까지 오른다) |
| 이벤트 Kernel-Processor-Power **37**(펌웨어가 속도를 제한) | 30일 0건. 수집기가 이미 구독(버퍼만) | 구독은 검증됨 · 실제 사건 **미확인** |
| ACPI 열 영역: 카운터 `Thermal Zone Information` · WMI `root\wmi:MSAcpi_ThermalZoneTemperature` | 카테고리는 있으나 인스턴스 0개 · WMI "지원하지 않음" | **미지원(이 PC)** — 데스크톱 보드는 ACPI 열 영역을 내놓지 않는 경우가 많다. 노트북에서는 나올 수 있다(**미확인**) |
| `Win32_TemperatureProbe` | 0개 | 미지원(이 PC) |
| LibreHardwareMonitor + **PawnIO**(서명된 별도 드라이버) | 조사만. LHM 0.9.5~0.9.6 부터 WinRing0 대신 PawnIO 를 쓴다는 2차 자료가 일관되다. PawnIO 는 따로 설치해야 하고, **일부 커널 안티치트(예: FACEIT)가 막는다**는 보고가 있다 | **미확인**(공식 저장소 문서를 직접 확인하지 못함). 설치는 사용자 결정 — 수집기는 드라이버를 깔지 않는다 |

- **넣을 자리**: 카운터 둘(`% Processor Performance`, `% Processor Utility`)을 링버퍼에 2~5초마다. 55 는 부팅 기록을 표시 순간에 한 번 되읽기.
- **엔진 규칙의 모양(제안)**: "Utility 가 높은(예: 80% 이상) 동안 Performance 가 55 의 `MaximumPerformancePercent` 보다 크게 낮으면(예: 70% 아래로 30초 이상) → CPU 성능 제한 의심(온도 또는 전력)". 기준값은 부하 실측으로 정해야 한다(**미확인**).
- **온도 자체**는 이 PC 에서 출처가 없다. 그래서 데스크톱은 "온도"가 아니라 "성능이 제한됐는가"로 판정하고, 온도는 GPU(NVML)만 쓴다.

### 2.2 GPU

| 방법 | 이 PC 결과 | 분류 |
|---|---|---|
| **NVML 직접 호출**(`nvml.dll`, NVIDIA 드라이버에 들어 있음) — `nvmlDeviceGetCurrentClocksEventReasons` · 온도 · 전력 · 클럭 · PCIe 세대/폭 | 비관리자로 됨. 초기화 14 ms, 한 번 읽기(여섯 호출) **0.25 ms**. 유휴: 51 ℃ · 50 W · 2610 MHz · 사유 `0x1`(GpuIdle) · Gen4 x16 | **검증됨**(`collector/spikes/HW-Probe`) |
| `nvidia-smi --query-gpu=…` | 같은 값. 한 번 띄우는 데 약 45 ms | 검증됨 — 표시 순간에만 쓸 만하다 |
| 이벤트 Display **4101**(드라이버 복구, TDR) | 90일 0건. 수집기가 이미 구독 | 구독 검증됨 |
| 이벤트 공급자 `nvlddmkm` | 90일 0건 | 미확인(사건 없음) |
| `C:\Windows\LiveKernelReports\WATCHDOG`(TDR 라이브 덤프) | 폴더 접근 거부 | **권한 필요** |
| LHM(지금 수집기) | GPU 온도 · 클럭 · 전력 · 팬 · 부하(collector-status 1절) | 검증됨(10/9). 스로틀 사유는 없음 |

- NVML 의 사유 비트(공식 문서): `0x1` GpuIdle · `0x4` SwPowerCap(전력 한도에 맞춰 클럭을 낮춤) · `0x8` HwSlowdown · `0x20` SwThermalSlowdown · `0x40` HwThermalSlowdown(온도로 클럭을 절반 이하로) · `0x80` HwPowerBrakeSlowdown(외부 전원 신호). 옛 이름 `…ThrottleReasons` 는 R535 부터 폐기 예정이고 이 PC 드라이버에서 새 이름이 동작했다.
- **넣을 자리**: 링버퍼(2초) — 지금 LHM 의 GPU 읽기와 같은 주기. **부담이 크게 준다**: 10/9 측정에서 수집기 평소 CPU 의 가장 큰 몫이 LHM 2초 폴링(1코어 1.82%)이었다. NVIDIA GPU 는 NVML 로 바꾸고, AMD · Intel GPU 는 LHM 을 그대로 두는 길이 있다.
- **엔진 규칙의 모양**: 이미 있다 — 스냅샷의 `throttling = (사유 & 0x68) != 0`, `gpu_power_limit_reason = "thermal"(0x20|0x40) | "power"(0x4|0x80) | "none"` 으로 채우면 `causeSignalsSince("thermal")` 가 그대로 쓴다. `power` 사유는 지금 엔진이 따로 쓰지 않는다 — 전력 제한(SwPowerCap)은 고부하에서 정상이라 "증상 시각 앞뒤에만 있다"는 시간 조건을 붙여야 한다(제안).

### 2.3 메모리

| 방법 | 이 PC 결과 | 분류 |
|---|---|---|
| `Win32_PhysicalMemory` 의 `Speed` · `ConfiguredClockSpeed` · `SMBIOSMemoryType` | 두 모듈 모두 4800 / **6000** / 34(DDR5) | 값 **검증됨**. "Speed = 정격(JEDEC), 설정이 더 높으면 EXPO/XMP" 라는 해석은 **추정**(문서로 확인하지 못함) |
| 이벤트 WHEA-Logger(전부) | 90일 0건 | 구독 경로 검증됨(17~20). **47 은 지금 필터 밖** |
| 이벤트 MemoryDiagnostics-Results(Windows 메모리 진단 결과) | 기록 없음 | 미확인(진단을 돌린 적 없음) |

- **넣을 자리**: 정격/설정 속도는 표시 순간(값이 바뀌지 않는다). WHEA 는 이벤트 구독의 XPath 를 `EventID>=17 and EventID<=20` 에서 WHEA 공급자 전체로 넓히면 된다.
- **엔진 규칙의 모양**: 엔진에 조치 `a_xmp_off`(BIOS 에서 XMP 끄기)가 이미 있다. "설정 > 정격이고, 서로 다른 프로그램들이 오류 모듈을 바꿔 가며 꺼진다(무작위 크래시) 또는 WHEA 메모리 오류"이면 메모리 후보에 근거를 붙인다. EXPO/XMP 만으로는 근거가 아니다(대부분 정상으로 쓴다).

### 2.4 저장장치

| 방법 | 이 PC 결과 | 분류 |
|---|---|---|
| `MSFT_PhysicalDisk`(`root\Microsoft\Windows\Storage`) HealthStatus · OperationalStatus · MediaType · BusType | 4개 모두 Healthy/OK. CIM 직접 호출 18 ms(두 번째 호출), `Get-PhysicalDisk` 는 1.7초 | **검증됨** |
| `Get-StorageReliabilityCounter`(온도 · 마모 · 오류 수 · 사용 시간) | "클라이언트에서 CIM 리소스에 대한 액세스를 사용할 수 없습니다" | **권한 필요** |
| `root\wmi:MSStorageDriver_FailurePredictStatus`(SMART 예측) | 액세스 거부 | **권한 필요** |
| 이벤트 disk 7(불량 블록) · 51(페이징 중 오류) · 153(입출력 재시도) · 129(장치 재설정) | **7 × 26(11/16 02:58~02:59, NVMe 한 개), 51 × 2(11/24, 지금 없는 디스크)** | **검증됨** — 수집기는 받지 않는다 |
| 이벤트 Ntfs · stornvme · volmgr | 90일 0건 | 구독은 같은 방식이라 검증된 것으로 본다. 실제 사건 미확인 |

- **넣을 자리**: 디스크 이벤트는 이벤트 구독(실시간)에 넣고 링버퍼로. 건강 상태는 표시 순간(18 ms). 관리자일 때만 신뢰성 카운터(온도 · 마모)를 더 읽고, 아니면 `unavailable` 로 적는다.
- **엔진 규칙의 모양**: 이미 있다(`isDiskEvent`, `storage.disks[]`). 더할 것은 **몰림**: "같은 디스크에 2분 안에 N건 이상"이 단건보다 강한 근거다. 증상이 멈춤 · 느려짐이면 "멈춘 시각 ±2분의 디스크 오류"를 1순위 근거로.
- 디스크 번호(`\Device\Harddisk2\DR2`)를 이름(`DeviceId=2` → 모델명)으로 바꿔 적어야 사용자가 알아본다 — `MSFT_PhysicalDisk.DeviceId` 와 맞춘다.

### 2.5 전원

| 방법 | 이 PC 결과 | 분류 |
|---|---|---|
| Kernel-Power 41 의 칸(`BugcheckCode` · `PowerButtonTimestamp` · `SleepInProgress` 등 20여 칸) | 11/04 1건: BugcheckCode 0 · PowerButtonTimestamp 0 · SleepInProgress 6 · LongPowerButtonPressDetected false | **검증됨**(수집기가 이미 BugcheckCode · SleepInProgress · PowerButtonTimestamp 를 읽는다) |
| EventLog 6008(예기치 않은 종료 시각) | 1건(41 과 같은 사건) | 검증됨 |
| 전원 계획 `powercfg /getactivescheme` | 균형 조정 | 검증됨(비관리자) |
| `Win32_Battery` | 0개(데스크톱) | 미지원(이 PC) — 노트북에서 미확인 |

- Microsoft 문서(Event ID 41 고급 문제 해결)의 판정: BugcheckCode ≠ 0 → 블루스크린, PowerButtonTimestamp ≠ 0 → 사용자가 전원 버튼을 눌러 끔, 모두 0 → 전원 공급 문제일 수 있음(volmgr 46 이 있으면 페이지 파일 설정 확인). 엔진의 "코드가 0이고 앞뒤 10분에 블루스크린이 없을 때만 전원 문제"는 이와 맞는다. **더할 것**: PowerButtonTimestamp ≠ 0 또는 LongPowerButtonPressDetected 이면 "사용자가 강제로 끔"으로 분리(전원 고장 아님) — 지금 수집기가 그 값을 읽고 있으므로 엔진 규칙만 고치면 된다.

### 2.6 PCIe 링크

| 방법 | 이 PC 결과 | 분류 |
|---|---|---|
| 장치 속성 `DEVPKEY_PciDevice_CurrentLinkSpeed/Width` · `MaxLinkSpeed/Width`(`CM_Get_DevNode_PropertyW`, 속성 번호 9 · 10 · 11 · 12) | RTX 4070 Ti SUPER 4/16 · 4/16, NVMe 3/4 · 3/4, 2.5GbE 2/1 · 2/1. 6개 장치 **1 ms**(장치 목록 WMI 119 ms) | **검증됨**(`HW-Probe`). NVMe 의 속도 3 · 폭 4 로 번호 순서를 맞췄다 |
| `Get-PnpDeviceProperty` | 같은 값, 클래스당 1.7~3.4초 | 검증됨 — 느려서 수집기에는 쓰지 않는다 |
| NVML · nvidia-smi 의 PCIe 세대/폭 | Gen4 · x16(위 값과 같다) | 검증됨 |

- 속도 값의 뜻: PCIe 링크 상태 레지스터 문서(1 = 2.5 GT/s … 4 = 16 GT/s, 5 = 32 GT/s)와 nvidia-smi 의 세대 4 가 같은 값이라 "값 = 세대"로 본다. 장치 속성 상수표 자체는 문서에서 찾지 못했다(**미확인**).
- **주의**: GPU 는 쉬는 동안 링크 속도를 낮추는 일이 흔하다(전원 절약). **폭(x16 → x8 · x4)이 최대보다 낮은 것**이 장착 · 슬롯 · 라이저 문제의 근거이고, 속도는 부하 중에 낮을 때만 의미가 있다.
- **넣을 자리**: 표시 순간(1 ms). 엔진 규칙: "현재 폭 < 최대 폭"이면 연결(connection) 후보에 근거.

### 2.7 USB · 모니터 연결 끊김

| 방법 | 이 PC 결과 | 분류 |
|---|---|---|
| **실시간 장치 알림** `CM_Register_Notification`(장치 인터페이스 도착/제거, 장치 인스턴스 시작/제거) | 비관리자로 두 등록 모두 성공(CR_SUCCESS). 5초 동안 꽂고 뽑은 것이 없어 0건 | 등록 **검증됨** · 실제 사건 수신은 **미확인**(사람이 꽂고 뽑아 봐야 한다) |
| 로그 `Microsoft-Windows-Kernel-PnP/Configuration`(400 · 410 · 420 · 430) | 30일: 410 × 110 · 400 × 119 · 420 × 23 · 430 × 12. 장치 접두어 SWD 105 · USB 34 · HID 33 · ROOT 18 · STORAGE 16 · BTH 9 | 검증됨 — 다만 "처음 연결 · 드라이버 설정" 기록이라 **매번의 뽑힘이 남는지는 미확인** |
| System 로그의 USB · 블루투스 공급자 | BTHUSB 18 × 3 · 31 × 3 | 검증됨(의미는 미확인) |
| `root\wmi:WmiMonitorConnectionParams`(모니터마다 켜짐 · 출력 방식) · `WmiMonitorID` | 모니터 2대, 둘 다 켜짐, 출력 방식 값 5 · 10 | **검증됨**. 값의 뜻(5 = HDMI, 10 = DisplayPort 로 보임)은 **미확인** |
| `Microsoft-Windows-DriverFrameworks-UserMode/Operational` | 기본 꺼짐 | 미지원(켜려면 설정 변경 — 수집기는 하지 않는다) |

- **넣을 자리**: 실시간 알림을 링버퍼에 — `device_arrival` / `device_removal` 을 장치 인스턴스 ID 와 클래스로(이름 · 시리얼 같은 식별 정보는 적지 않는다). 표시 순간에 모니터 연결 정보.
- **엔진 규칙의 모양**: 이미 있다(`isDisconnectEvent` — 공급자 이름에 usb · monitor · pnp). 수집기가 그 이름으로 적어 주면 된다. "증상 시각 ±10초에 같은 장치의 제거 → 도착"이 반복되면 케이블 · 포트(조치 `a_cable`).

### 2.8 프레임 타임(끊김 · 프레임 저하)

| 방법 | 이 PC 결과 | 분류 |
|---|---|---|
| ETW 의 Present 이벤트(Microsoft-Windows-DxgKrnl · DXGI 공급자 — PresentMon 이 쓰는 방식) | 공급자는 등록돼 있다. 이 사용자는 관리자도 Performance Log Users 도 아니다 | **권한 필요** — StartTrace 문서: 관리자 · Performance Log Users · 서비스 계정만 세션을 연다 |
| Intel PresentMon(MIT, GitHub) | 설치하지 않음. README 도 Performance Log Users(또는 관리자)를 요구한다 | 미확인 |
| NVIDIA FrameView SDK 안의 `PresentMon_x64.exe` | 파일이 있다(NVIDIA App 이 깔아 둠). 실행하지 않음 | 미확인 — 재배포 · 사용 조건을 모른다. 쓰지 않는다 |

- 수집기는 관리자일 때 이미 TraceEvent 로 커널 ETW 세션을 연다. 같은 방식으로 **사용자 모드 세션을 하나 더** 열어 Present 이벤트를 프로세스별 1초 묶음(초당 프레임 수 · 가장 긴 간격)만 링버퍼에 넣는 것이 가장 가볍다(이벤트 내용 · 화면은 적지 않는다). 부담은 144 fps 게임 하나에 초당 수백 건 — **미측정**.
- 엔진 규칙의 모양: "가장 긴 프레임 간격이 200 ms 를 넘은 초"가 증상(끊김)의 시각을 정확히 주고, 그 시각에 GPU 사유 비트 · 디스크 오류 · CPU 성능 비율을 맞춘다(3절).

### 2.9 펌웨어 · 드라이버 판

| 방법 | 이 PC 결과 | 분류 |
|---|---|---|
| `Win32_BIOS` · `Win32_BaseBoard` | BIOS 1022(2025-03-05) · ASUS TUF GAMING B850M-PLUS | 검증됨 |
| GPU VBIOS · 드라이버(NVML · nvidia-smi) | 95.03.45.40.aa · 621.40 | 검증됨 |
| CPU 마이크로코드(`HKLM\HARDWARE\DESCRIPTION\System\CentralProcessor\0` 의 `Update Revision`) | 값을 읽지 못함(빈 값) | 미확인 |
| **PnP 설정 기록 400 의 드라이버 칸** — `DeviceInstanceId · DriverName(oemNN.inf) · DriverDate · DriverVersion · DriverProvider · DriverInbox · DeviceUpdated · Status · DriverPackageId` | 예: 11/25 10:40 에 모니터 장치에 LG 의 `oem13.inf`(1.1.2024.1203, 기본 포함 아님)가 설정됨. 로그는 11/04 부터(약 한 달, 782건) | **검증됨**(비관리자) |

- 400 은 **장치 드라이버 변경의 시간표**다 — 엔진의 `change_history` 에 `kind: driver_update` · `subject`(장치) · `version` 으로 넣으면, 엔진의 시간 상관("변경 직후 증상")이 그대로 쓴다. 제안서의 시연 시나리오 2(모니터 유틸 설치 뒤 깜빡임)에 필요한 바로 그 사실이다.
- 같은 기록이 **드라이버 되돌리기의 원복 지점 · 검증**에도 쓰인다: 바꾸기 전 · 후의 inf · 버전이 Windows 자신의 기록으로 남는다(실행기 작업과 연결 — 이 문서 범위 밖).

## 3. 시간으로 엮는 법 (추적)

자리는 셋이다. 지금 수집기의 구조(상시 링버퍼 → 표시 → 앞 5분 · 뒤 30초 덤프)에 그대로 맞춘다.

| 자리 | 무엇을 | 왜 |
|---|---|---|
| **링버퍼(상시, 2~5초)** | NVML 사유 비트 · 온도 · 전력 · 클럭, CPU 성능 비율 · 사용률, (관리자) 프레임 묶음, 장치 도착/제거, 이벤트 구독(디스크 · WHEA 전체 · 41 · 4101 …) | 증상 직전의 변화가 필요하다. 표시 뒤에는 이미 늦다 |
| **표시 순간 스냅샷(한 번)** | PCIe 현재/최대, 메모리 정격/설정, 디스크 건강, (관리자) 신뢰성 카운터, 모니터 연결, BIOS · VBIOS · 드라이버 판, 55 의 기준값 | 바뀌지 않거나 천천히 바뀌는 값. 1~20 ms |
| **이벤트 로그 되읽기(과거)** | PnP 400 의 최근 30일 드라이버 변경, 부팅 직후 기록되는 41 · BugCheck · WHEA(수집기가 켜지기 전), 최근 디스크 오류 몰림 | 수집기가 꺼져 있던 동안의 일. 지금도 41 · BugCheck · WHEA 는 표시할 때 되읽는다(EventLogSource) |

엔진에 줄 시간 규칙(제안 — 기준값은 실측 전이라 **미확인**):

| 신호 | 증상과의 시간 관계 | 근거로 붙일 후보 |
|---|---|---|
| GPU 사유 `HwThermalSlowdown`/`SwThermalSlowdown` | 증상 앞 60초 안에 켜짐 | 온도(thermal) — 조치 `a_cooling` · `a_fan_curve` |
| GPU 사유 `SwPowerCap`/`HwPowerBrakeSlowdown` + 온도 정상 | 증상 앞 60초 | 전원(power) — `a_power` · `a_gpu_power_limit` |
| CPU 성능 비율이 사용률 높은 동안 크게 낮음 | 증상 앞 2분에 30초 이상 | 온도 또는 전력 — CPU 온도가 없으면 "제한됨"까지만 |
| 디스크 7 · 51 · 153 · 129 몰림 | 멈춤 · 느려짐 시각 ±2분 | 저장장치 — `a_storage_check` · `a_chkdsk_scan` · `a_backup` |
| 장치 제거 → 도착 | 증상 ±10초, 반복 | 연결 — `a_cable` |
| PCIe 현재 폭 < 최대 폭 | 시각 무관(상태) | 연결 · 장착 |
| WHEA 메모리 · 서로 다른 프로그램의 무작위 크래시 + 설정 > 정격 | 하루 · 일주일 단위 | 메모리 — `a_memory_test` · `a_xmp_off` |
| PnP 400 의 드라이버 변경 | 변경 뒤 첫 증상까지(엔진의 기존 시간 상관) | 그 장치의 드라이버 — `a_driver_rollback` |
| 41(코드 0, 전원 버튼 0) | 앞뒤 10분에 블루스크린 없음(엔진 그대로) | 전원 |

## 4. 넣을 때 지킬 것

- 수집기 원칙 그대로: 읽기 전용, 실패는 `{"status":"unavailable","reason":…}`, 관리자 항목은 권한 없을 때 건너뛰고 적는다. 측정할 수 없는 값은 **칸을 빼고**, 0 을 넣지 않는다(엔진 규격 "수집기 쪽에서 지켜야 할 약속" 3번 — LHM 0.9.7 이 없는 CPU 센서를 0 으로 주던 함정이 이미 있었다).
- **AI 입력의 칸 목록**: 시험용은 묶음 b4 로 동결돼 있다. 수집기가 새 칸을 적기 시작하면 묶음 글에 말없이 섞여 들어간다(7절 8번 · 12/3 에 실제로 있었음). 새 하드웨어 칸은 `eval/cases.py` 의 `HELD_BACK_B4` 와 `ui/wpf/CrashAnalyzer.Ai/EvidenceBundle.cs` 의 목록에 **같이** 더하고, AI 에 보여 주기로 하면 판을 올려 개발용을 다시 잰다.
- 개인정보: 장치는 인스턴스 ID · 클래스 · 모델까지. 디스크 시리얼 · 모니터 시리얼(`WmiMonitorID` 의 SerialNumberID)은 적지 않는다.
- PawnIO(CPU 온도)는 **설치가 필요한 드라이버**다. 수집기가 깔지 않는다. 사용자가 이미 깔아 둔 PC 에서만 읽고, 안티치트와 부딪힐 수 있다는 보고가 있으므로 게임 사용자에게 권하지 않는다.

## 5. 실험실에서 하드웨어 사례를 만드는 법 — 가상 머신의 한계

가상 머신의 장치는 가상이라 온도 · 스로틀 · WHEA · PCIe 링크 · 모니터는 나오지 않는다. 그래서 셋으로 나눈다. **아래 실험실 방법은 이번에 하나도 돌려 보지 않았다(미확인)** — 가상 머신은 같은 시각 실행기 시험에 쓰이고 있었다.

| 사례 | 가상 머신에서 | 방법(제안) |
|---|---|---|
| 전원 손실(41, 코드 0) | 될 것 | 게스트를 강제로 끄고(`Stop-VM -TurnOff`) 다시 켠 뒤 41 · 6008 이 남는지 |
| 블루스크린(BugCheck 1001 · 미니덤프) | 될 것 | 게스트에서 Sysinternals NotMyFault, 또는 `Debug-VM -InjectNonMaskableInterrupt`(NMI) |
| 저장장치 느림 | **됨**(11/12 실험실 `office-old` 의 500 IOPS 제한) | `Set-VMHardDiskDrive -MaximumIOPS` |
| 디스크 뽑힘 · 연결 끊김 | 될 것 | 실행 중인 게스트의 SCSI 데이터 디스크를 떼어 내고(`Remove-VMHardDiskDrive`) 디스크 · PnP 이벤트를 본다 |
| 온도 · GPU 스로틀 · WHEA · PCIe 폭 · 모니터 · USB | 안 됨 | 이 PC(실제 하드웨어)의 자연 발생 기록, 또는 엔진의 손으로 쓴 예시(`s5` · `s10` · `s11`). GPU 파티션 게스트에서 NVML 이 도는지는 미확인 |
| 드라이버 변경 → 증상 | 될 것 | 실행기의 드라이버 되돌리기 시험과 같은 장치를 쓰면 PnP 400 기록이 함께 생긴다 |

이 PC 의 실제 흔적(disk 7 몰림 · 41 · 51)은 **개발용으로만** 쓴다 — 이 PC 의 기록이라 발표 자료 · 시험용에 넣지 않는다.

## 6. 우선순위

**12/11 전에 넣을 만한 것**(코드는 작고, 관리자 · 설치가 필요 없고, 엔진 쪽 자리가 이미 있다):
1. **이벤트 구독 넓히기** — WHEA 전체(47 포함) · disk 7/51/153/129 · Ntfs · stornvme · volmgr 를 `EventLogSource` 의 XPath 에 더하고 `EngineSnapshotBuilder` 가 `events[]` 로 넘긴다. 엔진의 `isDiskEvent` · `wheaComponent` 가 그대로 쓴다. 이 PC 에 실제 흔적(disk 7 × 26)이 있어 개발용 확인이 바로 된다.
2. **NVML 의 사유 비트로 `throttling` · `gpu_power_limit_reason` 채우기** — 엔진의 온도 규칙 가운데 지금 켜질 수 있는 것은 GPU 87 ℃ 하나뿐이다. NVIDIA GPU 에서는 LHM 의 GPU 읽기보다 싸다(0.25 ms 대 LHM 1코어 1.82%).
3. **표시 순간의 하드웨어 사실 한 묶음** — PnP 400 의 최근 드라이버 변경(→ `change_history` `driver_update`), PCIe 현재/최대 폭, 디스크 건강, 메모리 정격/설정. 모두 비관리자 · 1~20 ms. 드라이버 변경 기록은 실행기의 드라이버 되돌리기와도 이어진다.

세 가지 모두 **수집기 칸이 늘어나므로 AI 입력 목록(`HELD_BACK_B4`)과 함께** 넣는다. 시험용 숫자는 바뀌지 않는다(동결된 기록은 그대로).

**그 뒤**:
- 장치 도착/제거 실시간 알림(사람이 꽂고 뽑는 확인이 먼저).
- CPU 성능 비율 링버퍼 + 부하 상태에서 기준값 측정(스로틀 판정).
- 프레임 묶음(관리자 ETW 세션 하나 더 — 부담 측정 먼저).
- 관리자일 때 신뢰성 카운터(디스크 온도 · 마모).
- PawnIO 가 이미 있는 PC 에서만 CPU 온도(사용자 결정).
- 실험실 하드웨어 사례(5절)와 엔진 규칙의 시간 조건(3절) — 사례가 생긴 뒤에 값으로 정한다.

## 7. 스파이크 기록 (다시 하는 법)

- C#: `collector/spikes/HW-Probe/` — `dotnet build -c Release` 뒤 `dotnet bin\Release\net8.0-windows\HW-Probe.dll`. NVML 5회 · PCIe 속성 · 장치 알림 5초. 결과는 JSON.
- PowerShell(스크래치패드에서 돌림 — 같은 명령을 여기 남긴다):
  - CPU: `New-Object Diagnostics.PerformanceCounter('Processor Information','% Processor Performance','_Total',$true)` 를 0.4초 간격 두 번 `NextValue()`. 55: `Get-WinEvent -FilterHashtable @{LogName='System'; ProviderName='Microsoft-Windows-Kernel-Processor-Power'; Id=55} -MaxEvents 1` 의 XML 칸.
  - 열 영역: `Get-CimInstance -Namespace root/wmi -ClassName MSAcpi_ThermalZoneTemperature`.
  - GPU: `nvidia-smi --query-gpu=temperature.gpu,power.draw,clocks.gr,clocks_event_reasons.active,pcie.link.gen.current,pcie.link.width.current --format=csv,noheader`.
  - 메모리: `Get-CimInstance Win32_PhysicalMemory | Select Speed, ConfiguredClockSpeed, SMBIOSMemoryType`.
  - 저장장치: `Get-CimInstance -Namespace root/Microsoft/Windows/Storage -ClassName MSFT_PhysicalDisk`(HealthStatus 0 = 정상), `Get-PhysicalDisk | Get-StorageReliabilityCounter`(관리자), 이벤트 `@{LogName='System'; ProviderName='disk'; Id=7,51,153,129}`.
  - 전원: 41 의 XML 칸, `powercfg /getactivescheme`.
  - 장치: `Get-WinEvent -LogName 'Microsoft-Windows-Kernel-PnP/Configuration'` 의 400 XML 칸, `Get-CimInstance -Namespace root/wmi -ClassName WmiMonitorConnectionParams`.

## 참고 자료 (확인한 것)

- NVML 클럭 사유: https://docs.nvidia.com/deploy/nvml-api/group__nvmlClocksEventReasons.html
- Event ID 41 고급 문제 해결: https://learn.microsoft.com/en-us/troubleshoot/windows-client/performance/event-id-41-restart
- StartTrace 권한(관리자 · Performance Log Users): https://learn.microsoft.com/en-us/windows/win32/api/evntrace/nf-evntrace-starttracea · https://learn.microsoft.com/en-us/windows/win32/etw/controlling-event-tracing-sessions
- PresentMon README: https://github.com/GameTechDev/PresentMon/blob/main/README.md
- CM_Register_Notification: https://learn.microsoft.com/en-us/windows/win32/api/cfgmgr32/nf-cfgmgr32-cm_register_notification · CM_NOTIFY_ACTION: https://learn.microsoft.com/en-us/windows/win32/api/cfgmgr32/ne-cfgmgr32-cm_notify_action
- PCIe 링크 상태 레지스터(속도 값): https://learn.microsoft.com/en-us/windows-hardware/drivers/ddi/ntddk/ns-ntddk-_pci_express_link_status_register
- MSFT_StorageReliabilityCounter: https://learn.microsoft.com/en-us/windows-hardware/drivers/storage/msft-storagereliabilitycounter · Get-StorageReliabilityCounter: https://learn.microsoft.com/en-us/powershell/module/storage/get-storagereliabilitycounter
- 커널 라이브 덤프 코드(TDR 0x117 등): https://learn.microsoft.com/en-us/windows-hardware/drivers/debugger/kernel-live-dump-code-reference
- PawnIO(2차 자료만 확인 — 공식 문서 미확인): https://github.com/namazso/PawnIO.Setup/releases · LHM 토론 https://github.com/LibreHardwareMonitor/LibreHardwareMonitor/discussions/2149
- WHEA 17 · 18 · 47 의 뜻: Microsoft Q&A 의 커뮤니티 답만 찾았다(공식 정의 미확인) — 예: https://learn.microsoft.com/en-us/answers/questions/4169632/whea-logger-event-id-47-5-000-errors-per-hour?forum=windows-all
