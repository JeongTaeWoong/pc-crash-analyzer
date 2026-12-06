// snapshot.hpp - 수집기(블랙박스)가 마킹 시점에 덤프하는 스냅샷의 메모리 표현
// 대응 스키마 문서: docs/snapshot_schema.md (제안서 5.2 수집 신호 표 기준)
//
// 수집기 MVP(10/9 목표)에서 먼저 잡히는 신호는 이벤트 1000/1001, UpperFilters, 로드된 DLL,
// 센서 가용 여부다. 나머지 필드는 없어도 되며, 없는 항목은 '확인 불가'로 처리해 신뢰도만 낮춘다.
#pragma once
#include <string>
#include <vector>

#include "ce/json.hpp"

namespace ce {

// 증상 유형 (제안서 7.1 크래시 유형)
enum class Symptom {
  Unknown,
  AppCrash,         // 프로그램 비정상 종료
  Freeze,           // 프리징
  FpsDrop,          // 프레임 저하
  Flicker,          // 화면 깜빡임·끊김
  InputLoss,        // 입력 누락
  LaunchFail,       // 실행 불가
  NetworkFail,      // 네트워크 접속 불가·끊김
  UnexpectedReboot, // 예고 없는 재부팅
  Slow              // 점점 느려짐(장시간 작업 중 체감 저하; 수집기 resource_trends 와 함께 판정) — 2026-10-29
};

// 증상이 나타나는 범위 - 층 판정의 1차 단서 (제안서 5.3)
enum class SymptomScope {
  Unknown,
  SingleApp,     // 특정 프로그램 하나
  MultipleApps,  // 무관한 여러 프로그램
  SystemWide     // 시스템 전체
};

enum class Layer { Unknown, Software, Driver, Hardware };

std::string toString(Layer l);
std::string toString(Symptom s);
std::string toString(SymptomScope s);
Symptom symptomFromString(const std::string& s);
Layer layerFromString(const std::string& s);
SymptomScope scopeFromString(const std::string& s);

struct ModuleInfo {
  std::string process;  // 어느 프로세스에 로드되었는가
  std::string name;     // overlay64.dll
  std::string path;
  std::string company;
  std::string signer;
  std::string version;
  bool microsoft_signed = false;
  long long loaded_at = 0;
};

struct DriverInfo {
  std::string name;     // vgk.sys
  std::string display;  // Riot Vanguard
  std::string type;     // kernel_filter | file_system | network | display ...
  std::string company;
  std::string version;
  long long started_at = 0;
};

struct ChangeItem {  // 설치·업데이트·설정 변경 이력 (시간 상관의 근거)
  long long time = 0;
  std::string kind;     // install | update | uninstall | driver_update | setting | os_update
  std::string subject;  // 프로그램/드라이버 이름
  std::string version;
};

struct EventItem {  // Windows 이벤트 로그 항목
  long long time = 0;
  std::string provider;  // Application Error, Display, Kernel-Power, WHEA-Logger ...
  int id = 0;            // 1000, 1001, 4101, 41 ...
  std::string subject;   // 대상 프로세스/장치 (BugCheck 이벤트면 버그체크 코드)
  std::string faulting_module;
  std::string component;  // WHEA 오류가 난 부품: memory | cpu | pcie | cache (WHEA 이벤트만)
  std::string waiting_on;  // 응답 없음 보고서(AppHangXProc…)가 적은 '기다리던 상대'의 실행 파일 이름 (수집기 2026-12-04~)
};

struct SensorSample {
  long long time = 0;
  double cpu_temp = -1;  // 음수 = 미지원(확인 불가)
  double gpu_temp = -1;
  double cpu_clock = -1;  // MHz
  double gpu_clock = -1;
  bool throttling = false;
  std::string gpu_power_limit_reason;  // thermal | power | voltage ...
};

struct FrameSample {
  long long time = 0;
  double frame_ms = 0;  // PresentMon 프레임타임
};

struct FirewallBlock {
  long long time = 0;
  std::string process;
  std::string direction;  // inbound | outbound
  std::string product;    // 차단한 보안 제품
};

// 보안 제품의 탐지·격리·차단 기록 (Defender 1116/1117, V3·알약 로그 등)
// 실행 불가(launch_fail) 증상에서 가장 직접적인 근거가 된다.
struct SecurityDetection {
  long long time = 0;
  std::string product;  // AhnLab V3, Microsoft Defender ...
  std::string target;   // 대상 파일·프로세스 이름
  std::string action;   // quarantine | block | kill | detect
  std::string threat;   // 탐지명(오탐 여부 판단용)
};

struct MiniDumpInfo {
  long long time = 0;
  std::string kind;      // app(앱 크래시 덤프) | kernel(블루스크린 커널 덤프)
  std::string process;
  std::string faulting_module;
  std::string bugcheck;  // 커널 덤프의 버그체크 코드와 이름 (예: "0x116 VIDEO_TDR_FAILURE")
  std::vector<std::string> third_party_in_stack;
};

// 저장장치 SMART 상태 (드라이브 1개)
struct DiskHealth {
  std::string name;              // Samsung SSD 970 EVO ...
  std::string health;            // good | warning | bad (도구가 판정한 값, 없으면 빈 값)
  int reallocated_sectors = 0;   // 재할당된 섹터 수
  int pending_sectors = 0;       // 재할당 대기 섹터 수
  int uncorrectable = 0;         // 고칠 수 없는 오류 수
  int media_errors = 0;          // NVMe 미디어 오류 수
};

struct DeviceFilters {
  std::vector<std::string> keyboard_upper;  // 키보드 클래스 UpperFilters
  std::vector<std::string> mouse_upper;     // 마우스 클래스 UpperFilters
  std::vector<std::string> ndis_filters;    // 네트워크 어댑터 필터 드라이버
};

// 프로세스 하나의 60분 자원 추세 (수집기 MinuteRollup 요약, docs/schema-extension-proposal.md D)
struct ProcTrend {
  int pid = 0;
  std::string name;
  int samples = 0;
  double priv_mb_now = -1;           // 음수 = 없음
  double priv_mb_start = -1;
  double priv_slope_mb_per_min = 0;  // 최소제곱 기울기
  double priv_r2 = -1;               // 결정계수(0~1). 낮으면 단조 증가가 아니다
  double handle_slope_per_min = 0;
  double cpu_avg = -1;               // 최근 60분 CPU 평균 %
};

// 수집기가 24시간 분 단위 롤업에서 뽑아 준 최근 60분 요약. 느려짐(slow) 증상의 핵심 입력.
struct ResourceTrends {
  bool available = false;
  int window_minutes = 0;
  int samples = 0;
  double commit_slope_pct_per_hour = 0;
  double commit_pct_now = -1;
  double avail_mb_slope_per_min = 0;
  double gpu_dedicated_mb_slope_per_min = 0;
  double gpu_temp_max = -1;
  double gpu_clock_min = -1;
  double gpu_clock_max = -1;
  std::string gpu_name;          // 주 GPU (메모리 총량 최대)
  double gpu_mem_total_mb = -1;  // LibreHardwareMonitor GPU Memory Total
  double gpu_mem_pct_max = -1;   // 최근 60분 최대 사용률 %
  bool has_focus = false;
  ProcTrend focus;                        // 크래시/전경 프로세스
  std::vector<ProcTrend> memory_growers;  // 메모리 증가 상위
  std::vector<ProcTrend> top_cpu;         // CPU 평균 상위
};

// 프로세스 하나의 '덤프 창'(마킹 전 5분~후 30초) 자원 사용 (수집기 RecentResources, 2026-11-12)
struct RecentProc {
  int pid = 0;
  std::string name;
  double cpu_avg = -1;       // 창 안 CPU 측정 전체의 평균 %(상위 목록에 없던 측정은 0 으로 센다)
  double cpu_max = -1;
  double cpu_last = -1;      // 창의 마지막 측정(마킹 무렵)에 상위 목록에 있었으면 그 값, 없었으면 -1 (수집기 2026-11-14~)
  double cpu_prev = -1;      // 그 바로 앞 측정에도 연달아 있었으면 그 값, 아니면 -1 (수집기 2026-12-03 오후~)
  int measurements = 0;      // 상위 목록에 든 측정 횟수 (측정 간격 30초)
  double io_mbps_avg = -1;   // 프로세스 I/O (MB/s) — 창 안 측정 전체의 평균(목록에 없던 측정은 0 으로 센다)
  double io_mbps_avg_active = -1;  // 목록에 잡힌 측정만의 평균 (수집기 2026-11-14~, 없으면 -1 — 엔진이 io_mbps_avg 에서 셈한다)
  double io_mbps_max = -1;
  double priv_mb_last = -1;  // Private Bytes: 창의 마지막 값
  double priv_mb_first = -1;
  double priv_mb_delta = 0;
  int seconds = 0;           // 처음 본 때부터 마지막까지
  bool started_in_window = false;  // 창 안에서 새로 켜진 프로세스
  // 이 프로세스가 무엇인가 (수집기 2026-12-04~, 모르면 비어 있다)
  std::string role;                  // 프로그램 안에서 맡은 일: "renderer", "renderer+extension", "gpu-process", "service/WSearch" ...
  std::string parent;                // 이 프로세스를 띄운 프로세스의 이름
  int started_sec_before_mark = -1;  // 마킹 몇 초 전에 켜졌나 (-1 = 모름)
};

// 같은 이름의 프로세스를 더한 메모리 (수집기 top_memory_by_name, 2026-12-03). 프로세스가 2개 이상인 이름만 온다.
// 브라우저처럼 프로세스 여럿으로 나뉜 프로그램은 프로세스별 목록(top_memory)으로는 보이지 않는다.
struct RecentProcGroup {
  std::string name;
  int processes = 0;
  double priv_mb_sum_last = -1;   // 창의 마지막 목록에서 그 이름의 Private Bytes 합계
  double priv_mb_sum_first = -1;  // 창의 첫 목록에서의 합계 (그때 없던 이름이면 0)
  double priv_mb_sum_delta = 0;
  double priv_mb_largest = -1;    // 그 이름의 프로세스 가운데 가장 큰 하나
};

// 디스크 하나의 덤프 창 요약 (PhysicalDisk 카운터). busy = 100 - 쉬는 시간 비율
struct RecentDisk {
  std::string name;  // "1 C:"
  int samples = 0;
  double busy_pct_avg = -1;
  double busy_pct_max = -1;
  int busy_ge90_samples = -1;  // 90% 이상 바빴던 표본 수 (10초 표본). 수집기 2026-11-14 추가 — 그 전 요약에는 없다(-1)
  double queue_avg = -1;
  double latency_ms_avg = -1;
  double latency_ms_max = -1;
  double mbps_avg = -1;     // 디스크 자체의 처리량(MB/s): 창 평균 (수집기 2026-11-12~. 엔진은 2026-12-06 부터 읽는다 — D2 (다))
  double mbps_recent = -1;  // 창의 마지막 표본 6개(약 1분, 마킹 무렵)의 평균 (수집기 2026-11-14~)
};

// 수집기가 덤프 창의 원시 표본에서 뽑은 요약. 60분 추세(ResourceTrends)는 프로세스가 10분 이상 살아야 채워지므로,
// 방금 켠 프로그램이 만든 느려짐은 여기에만 남는다.
struct ResourceRecent {
  bool available = false;
  int window_seconds = 0;
  int samples = 0;
  int cpu_measurements = 0;
  double cpu_total_pct_avg = -1;
  double cpu_total_pct_max = -1;
  double commit_pct_last = -1;  // 마킹 시점의 실제 값 (resource_trends.commit_pct_now 는 분 단위라 최대 1분 늦다)
  double commit_pct_max = -1;
  double commit_limit_mb = -1;
  double avail_mb_min = -1;
  double pages_per_sec_max = -1;
  std::vector<RecentProc> top_cpu;
  std::vector<RecentProc> top_io;
  std::vector<RecentProc> top_memory;         // 크기순
  std::vector<RecentProc> top_memory_growth;  // 창 안 증가량순 (50MB 이상만)
  std::vector<RecentProcGroup> top_memory_by_name;  // 이름별 합계순 (수집기 2026-12-03 추가 — 그 전 기록에는 없다)
  std::vector<RecentDisk> disks;              // 바쁜 순
};

// 덤프 창에서 끝난 프로세스의 종료 기록 (수집기 ProcessExits, 2026-11-15). 같은 이름·같은 종료 코드끼리 묶여 온다.
// Windows 크래시 이벤트 없이 꺼진 프로그램(자체 처리기가 예외를 잡고 종료 코드만 남긴 경우)은 여기에만 남는다:
// 마킹 시점의 프로세스 목록에는 이미 없고 이벤트 로그에도 없다.
struct ProcessExit {
  std::string name;
  unsigned int code = 0;       // 종료 코드(부호 없는 32비트). 0xC0000005 같은 Windows 예외 코드도 그대로 온다
  int count = 0;
  double sec_before_mark = 0;  // 마지막 종료가 마킹 몇 초 전에 기록됐는지 (기록이 1초쯤 늦게 도착해 0 근처 음수가 흔하다)
  double lived_sec = -1;       // 마지막으로 끝난 것이 켜져 있던 시간. -1 = 덤프 창 이전에 켜졌다
  bool is_target = false;      // 사용자가 마킹할 때 지목한 프로그램
};

// 브라우저에 설치된 확장 프로그램 하나 (스냅샷 browser_extensions.browsers[].profiles[].extensions[], 2026-12-04).
// 사용자가 허락했을 때 실행기가 수집기의 읽기 전용 모드로 읽어 더한다. 내장 확장은 수집기가 뺀다.
struct BrowserExtension {
  std::string browser;            // "edge"
  std::string profile;            // "Default"
  std::string id;
  std::string name;
  std::string location;           // store | unpacked | command_line | policy | external | other
  int enabled = -1;               // 1 켬 · 0 끔 · -1 모름
  double days_before_mark = -1e9; // 표시 며칠 전에 설치·갱신됐나(음수 = 표시 뒤). 모르면 -1e9
};

// 응답 없는 창과 그 창 스레드의 대기 사슬 (수집기 HungWindowSource · HangWaits, 2026-12-04).
// "멈췄다"는 사실만으로는 원인을 가릴 수 없다 — 계산하다 멈춘 것은 CPU 기록에 보이지만, 기다리며 선 것은 어디에도 흔적이 없다.
// 사슬은 Windows 의 Wait Chain Traversal 이 읽어 준 그대로다: 첫 칸은 창의 스레드, 그 뒤로 잠금·대기 대상과 그것을 쥔 스레드가
// 번갈아 온다. 칸이 하나뿐이면 무엇을 기다리는지 Windows 가 알려 주지 못한 것이다(.NET 대기, 파일·네트워크 응답 등).
struct WaitNode {
  std::string kind;     // "thread" | "mutex" | "process-wait" | "send-message" | "critical-section" | "alpc" | "com" | ...
  std::string status;   // "blocked" | "running" | "owned" | "pid-only" | "no-access" | ...
  int pid = 0;          // kind == thread 일 때
  std::string process;  // kind == thread 일 때 그 프로세스의 이름 (확장자 없음)
  std::string object;   // 잠금의 이름 (있을 때만)
};

struct HungWindow {
  std::string process;
  int pid = 0;
  int first_seen_sec_before_mark = 0;  // 응답 없음을 처음 본 때 (실제 멈춤은 그보다 5~7초 앞)
  int last_seen_sec_before_mark = 0;   // 마지막으로 본 때 (음수 = 마킹 뒤)
  int hung_sec = 0;
  int observations = 0;                // 응답 없음으로 읽은 횟수
  int chains_seen = 1;                 // 서로 다른 사슬의 수 (바뀌지 않았으면 1)
  std::string state;                   // "hung"(창 끝까지 멈춤) | "recovered" | "gone"(프로세스가 사라짐)
  bool has_chain = false;              // 사슬을 읽었는가 (권한 등으로 못 읽으면 false)
  bool cycle = false;                  // 서로 기다리는 고리(교착)
  std::vector<WaitNode> chain;
  // 창 스레드의 상태를 읽은 횟수 (수집기 thread_seen, 2026-12-04 — 없던 기록은 전부 0).
  // 대기 사슬이 칸 하나뿐일 때 "스스로 잠든 것 / 계산 중인 것 / 그 밖의 대기"를 가른다.
  int thread_samples = 0;   // 읽은 횟수 전체
  int thread_running = 0;   // 실행 중이던 횟수 (Running · Ready · Standby)
  int thread_sleeping = 0;  // 스스로 잠들어 있던 횟수 (Wait / ExecutionDelay — Sleep)
  std::string thread_other; // 그 밖의 대기 이유 가운데 가장 많이 본 것 ("UserRequest" 등, 없으면 빈 문자열)
};

struct BaselineDiff {  // 베이스라인 스냅샷 대비 변화 (제안서 5.1)
  bool available = false;
  std::vector<std::string> added;
  std::vector<std::string> removed;
  std::vector<std::string> changed;
};

// 수집 항목별 가용성. 값이 없으면 '확인 불가'로 표시하고 신뢰도를 낮춘다.
struct Availability {
  bool modules = false;
  bool drivers = false;
  bool device_filters = false;
  bool events = false;
  bool sensors = false;
  bool frametime = false;
  bool change_history = false;
  bool baseline = false;
  bool minidump = false;
  bool firewall = false;
  bool detections = false;
  bool processes = false;
  bool storage = false;
  bool trends = false;  // resource_trends (핵심 7항목에는 넣지 않는다)

  int countCore() const;  // 신뢰도 계산에 쓰는 핵심 7항목 중 받은 개수
};

struct Snapshot {
  std::string schema_version;
  std::string snapshot_id;
  long long marked_at = 0;    // 마킹 시점
  int tz_offset_minutes = 0;  // 수집 시각 표기에 쓰인 시간대(한국이면 540)
  std::string trigger_kind;   // hotkey | auto_app_crash | auto_frametime | auto_system | verify
  std::string os_version;
  int logical_cpus = 0;  // 논리 프로세서 수 (수집기 host.logical_cpus, 2026-12-03 추가). 0 = 모름(그 전 기록)
  long long observed_from = 0;  // 이 스냅샷이 관찰한 구간의 시작(검증용 사후 스냅샷에서 사용)

  Symptom symptom = Symptom::Unknown;
  SymptomScope scope = SymptomScope::Unknown;
  std::string target_process;
  long long symptom_started_at = 0;           // 사용자가 기억하는 증상 시작 시점(없으면 0)
  std::vector<std::string> faulting_modules;  // 여러 번의 크래시에서 모인 오류 모듈

  std::vector<std::string> processes;  // 실행 중인 프로세스 이름
  std::vector<ModuleInfo> modules;
  std::vector<DriverInfo> drivers;
  DeviceFilters device_filters;
  std::vector<std::string> realtime_av;  // 실시간 감시 중인 백신
  std::vector<FirewallBlock> firewall_blocks;
  std::vector<SecurityDetection> detections;
  std::vector<ChangeItem> changes;
  std::vector<EventItem> events;
  // 예전 보고서를 Windows 가 다시 보낸 기록(events[].stale_report, 수집기 2026-12-04~)의 수. 이번 일이 아니므로 events 에 넣지 않고 수만 센다.
  int stale_reports = 0;
  std::vector<SensorSample> sensors;
  std::vector<FrameSample> frames;
  std::vector<MiniDumpInfo> minidumps;
  std::vector<DiskHealth> disks;
  BaselineDiff baseline;
  ResourceTrends trends;
  ResourceRecent recent;
  std::vector<ProcessExit> process_exits;  // 0 이 아닌 코드로 끝난 것 + 지목된 프로그램 (선택 필드)
  std::vector<HungWindow> hang_waits;      // 덤프 창에서 응답이 없던 창, 마킹에 가까운 순 (선택 필드)
  // 표시한 순간 화면 맨 앞에 있던 프로그램 (수집기 foreground.at_mark, 2026-12-04~). 프로세스 이름(확장자 없음). 없으면 빈 문자열 · -1.
  std::string foreground_process;
  int foreground_sec = -1;       // 표시 전 그 프로그램이 계속 앞에 있던 시간(초 — 측정이 10초 간격이라 ±10초)
  int foreground_read_sec = -1;  // 마지막으로 읽은 때가 표시 몇 초 전인가
  // 브라우저에 설치된 확장 프로그램 (실행기 ce-exec 의 관찰 browser_extensions, 2026-12-04~). 수집기가 상시 적는 값이 아니다 —
  // 사용자가 허락했을 때만 실행기가 읽어 스냅샷 사본에 더한다. 있으면 has_browser_extensions = true(목록이 비어 있어도).
  bool has_browser_extensions = false;
  std::vector<BrowserExtension> browser_extensions;
  Availability available;

  // 벤치마크 전용. 실측 스냅샷에는 없고 실험용 시나리오 파일에만 들어간다.
  bool has_ground_truth = false;
  Layer truth_layer = Layer::Unknown;
  std::string truth_category;
  std::string truth_subject;

  // 편의 조회
  std::vector<int> moduleIndexesOf(const std::string& process) const;  // 빈 문자열이면 전체
  bool hasEvent(int id) const;
  int countEvents(int id) const;
  bool processRunning(const std::string& name) const;
};

// JSON -> Snapshot. 누락 필드는 경고에 남기고 계속 진행한다(부분 수집 허용).
Snapshot parseSnapshot(const json::Value& v, std::vector<std::string>* warnings);
bool loadSnapshotFile(const std::string& path, Snapshot* out, std::vector<std::string>* warnings,
                      std::string* error);

// 문자열 도우미 (여러 모듈에서 공통으로 사용)
std::string toLower(const std::string& s);
bool containsNoCase(const std::string& haystack, const std::string& needle);
bool equalsNoCase(const std::string& a, const std::string& b);

}  // namespace ce
