// signals.cpp - 층 판정(layer.cpp)과 후보 점수(candidates.cpp)가 함께 쓰는 '신호 판별' 함수 모음.
//   [팀원용] "이 이벤트가 크래시 이벤트인가?", "증상 직전에 설치됐나?(시간 상관)", "센서에서 과열이 보였나?"
//   같은 질문에 답하는 작은 함수들이다. 새 신호를 추가할 때는 여기에 판별 함수를 만들고
//   layer.cpp / candidates.cpp 에서 불러 쓰면 된다.

#include "ce/signals.hpp"

#include <algorithm>
#include <cctype>
#include <cmath>

namespace ce {
namespace signals {

long long referenceTime(const Snapshot& s) {
  if (s.symptom_started_at != 0) return s.symptom_started_at;
  return s.marked_at;
}

double timeCorrelation(long long changeTime, long long symptomTime, const Rules& r) {
  if (changeTime == 0 || symptomTime == 0) return 0.0;
  const double deltaMin = (symptomTime - changeTime) / 60.0;  // 양수 = 변경이 먼저
  if (deltaMin < 0) {
    // 증상보다 나중에 생긴 변경은 원인이 아니다. 다만 시계 오차를 감안해 30분까지만 관용.
    if (deltaMin > -30.0) return 0.2;
    return 0.0;
  }
  if (deltaMin <= r.time_full_credit_minutes) return 1.0;
  if (deltaMin >= r.time_window_minutes) return 0.0;
  const double span = r.time_window_minutes - r.time_full_credit_minutes;
  const double x = (deltaMin - r.time_full_credit_minutes) / span;  // 0~1
  return std::pow(1.0 - x, 1.5);  // 멀어질수록 완만하게 감소
}

bool isBugcheckEvent(const EventItem& e) {
  return containsNoCase(e.provider, "bugcheck") || containsNoCase(e.provider, "systemerrorreporting");
}

bool isLiveKernelEvent(const EventItem& e) { return containsNoCase(e.subject, "livekernelevent"); }

bool isAppCrashEvent(const EventItem& e) {
  if (isBugcheckEvent(e)) return false;  // 1001 이라도 블루스크린 기록이면 앱 크래시가 아니다
  if (isLiveKernelEvent(e)) return false;  // 커널 라이브 덤프 보고도 앱 크래시가 아니다 (10/29 실기록: 0x141 12건)
  return e.id == 1000 || e.id == 1001 || containsNoCase(e.provider, "application error");
}

bool isDisplayEvent(const EventItem& e) {
  // 라이브 덤프 0x141(VIDEO_ENGINE_TIMEOUT_DETECTED)·0x117(VIDEO_TDR_TIMEOUT_DETECTED)는 TDR 계열 — 이 PC 에서 4101 과 같은 시각에 기록됨
  if (isLiveKernelEvent(e) && (containsNoCase(e.subject, "0x141") || containsNoCase(e.subject, "0x117"))) return true;
  return e.id == 4101 || containsNoCase(e.provider, "display") ||
         containsNoCase(e.provider, "nvlddmkm") || containsNoCase(e.provider, "amdkmdag");
}

bool isKernelPower41(const EventItem& e) {
  return e.id == 41 && containsNoCase(e.provider, "kernel-power");
}

bool isWheaEvent(const EventItem& e) { return containsNoCase(e.provider, "whea"); }

bool isDiskEvent(const EventItem& e) {
  if (containsNoCase(e.provider, "disk") || containsNoCase(e.provider, "ntfs") ||
      containsNoCase(e.provider, "storahci")) {
    return true;
  }
  return e.id == 7 || e.id == 11 || e.id == 51 || e.id == 153;
}

bool isDisconnectEvent(const EventItem& e) {
  if (isNetworkLinkEvent(e)) return false;  // 랜 링크 끊김은 장치 연결 해제가 아니라 네트워크 쪽 신호
  return containsNoCase(e.provider, "usb") || containsNoCase(e.provider, "monitor") ||
         containsNoCase(e.provider, "pnp") || containsNoCase(e.subject, "disconnect");
}

bool isMemoryEvent(const EventItem& e) {
  if (isWheaEvent(e)) return wheaComponent(e) == "memory";
  return containsNoCase(e.provider, "memorydiagnostics") || containsNoCase(e.provider, "memory-diagnostic");
}

bool isNetworkLinkEvent(const EventItem& e) {
  if (containsNoCase(e.provider, "ndis") || containsNoCase(e.provider, "rt640") ||
      containsNoCase(e.provider, "netwtw") || containsNoCase(e.provider, "e1d") ||
      containsNoCase(e.provider, "e1r")) {
    return true;
  }
  return containsNoCase(e.subject, "link is disconnected") || containsNoCase(e.subject, "link down");
}

std::string wheaComponent(const EventItem& e) {
  if (!isWheaEvent(e)) return "";
  if (!e.component.empty()) return toLower(e.component);
  if (containsNoCase(e.subject, "memory")) return "memory";
  if (containsNoCase(e.subject, "pci")) return "pcie";
  if (containsNoCase(e.subject, "cache") || containsNoCase(e.subject, "processor")) return "cpu";
  return "";
}

bool isKernelDump(const MiniDumpInfo& d) {
  return equalsNoCase(d.kind, "kernel") || equalsNoCase(d.process, "system") || !d.bugcheck.empty();
}

int kernelDumpCount(const Snapshot& s) {
  int n = 0;
  for (std::size_t i = 0; i < s.minidumps.size(); i++) {
    if (isKernelDump(s.minidumps[i])) n++;
  }
  return n;
}

bool isHardwareBugcheck(const std::string& bugcheck) {
  return containsNoCase(bugcheck, "0x124") || containsNoCase(bugcheck, "whea") ||
         containsNoCase(bugcheck, "machine_check");
}

long long bugcheckCodeOf(const std::string& subject) {
  const std::string key = "bugcheckcode";
  const std::string low = toLower(subject);
  const std::size_t at = low.find(key);
  if (at == std::string::npos) return 0;
  long long v = 0;
  bool any = false;
  for (std::size_t i = at + key.size(); i < low.size(); i++) {
    const char c = low[i];
    if (!any && (c == ' ' || c == ':' || c == '=')) continue;
    if (c < '0' || c > '9') break;
    v = v * 10 + (c - '0');
    any = true;
    if (v > 0xFFFFFFFFLL) return 0;
  }
  return v;
}

std::string bugcheckFamily(long long code) {
  switch (code) {
    case 0x124: case 0x9C: case 0x101: case 0x12B:
      return "hw";
    case 0xD1: case 0x0A: case 0x3B: case 0x50: case 0x7E: case 0xC4: case 0xD5:
    case 0x116: case 0x119: case 0x133: case 0x139:
      return "driver";
    default:
      return "";
  }
}

std::string bugcheckName(long long code) {
  switch (code) {
    case 0x124: return "WHEA_UNCORRECTABLE_ERROR";
    case 0x9C: return "MACHINE_CHECK_EXCEPTION";
    case 0x101: return "CLOCK_WATCHDOG_TIMEOUT";
    case 0x12B: return "FAULTY_HARDWARE_CORRUPTED_PAGE";
    case 0xD1: return "DRIVER_IRQL_NOT_LESS_OR_EQUAL";
    case 0x0A: return "IRQL_NOT_LESS_OR_EQUAL";
    case 0x3B: return "SYSTEM_SERVICE_EXCEPTION";
    case 0x50: return "PAGE_FAULT_IN_NONPAGED_AREA";
    case 0x7E: return "SYSTEM_THREAD_EXCEPTION_NOT_HANDLED";
    case 0xC4: return "DRIVER_VERIFIER_DETECTED_VIOLATION";
    case 0xD5: return "DRIVER_PAGE_FAULT_IN_FREED_SPECIAL_POOL";
    case 0x116: return "VIDEO_TDR_FAILURE";
    case 0x119: return "VIDEO_SCHEDULER_INTERNAL_ERROR";
    case 0x133: return "DPC_WATCHDOG_VIOLATION";
    case 0x139: return "KERNEL_SECURITY_CHECK_FAILURE";
    default: return "";
  }
}

// 41 이벤트의 subject 에 "BugcheckCode 278" 처럼 0이 아닌 코드가 있으면 블루스크린 뒤 재부팅이다.
bool hasNonZeroBugcheckCode(const std::string& subject) {
  const std::string key = "bugcheckcode";
  const std::string low = toLower(subject);
  const std::size_t at = low.find(key);
  if (at == std::string::npos) return false;
  for (std::size_t i = at + key.size(); i < low.size(); i++) {
    const char c = low[i];
    if (c == ' ' || c == ':' || c == '=') continue;
    return c >= '1' && c <= '9';  // 첫 숫자가 0 이면 코드 0 (전원 손실)
  }
  return false;
}

bool isPowerLossEvent(const Snapshot& s, const EventItem& e) {
  if (!isKernelPower41(e)) return false;
  if (hasNonZeroBugcheckCode(e.subject)) return false;
  if (e.time == 0) return true;  // 시각이 없으면 앞뒤 비교를 할 수 없어 코드만 본다
  const long long window = 600;  // 10분
  for (std::size_t i = 0; i < s.events.size(); i++) {
    const EventItem& o = s.events[i];
    if (!isBugcheckEvent(o) || o.time == 0) continue;
    long long diff = o.time - e.time;
    if (diff < 0) diff = -diff;
    if (diff <= window) return false;
  }
  for (std::size_t i = 0; i < s.minidumps.size(); i++) {
    if (!isKernelDump(s.minidumps[i]) || s.minidumps[i].time == 0) continue;
    long long diff = s.minidumps[i].time - e.time;
    if (diff < 0) diff = -diff;
    if (diff <= window) return false;
  }
  return true;
}

bool diskHasWarning(const DiskHealth& d) {
  if (equalsNoCase(d.health, "warning") || equalsNoCase(d.health, "bad")) return true;
  return d.reallocated_sectors > 0 || d.pending_sectors > 0 || d.uncorrectable > 0 || d.media_errors > 0;
}

int disksWithWarning(const Snapshot& s) {
  int n = 0;
  for (std::size_t i = 0; i < s.disks.size(); i++) {
    if (diskHasWarning(s.disks[i])) n++;
  }
  return n;
}

namespace {
void addUnique(std::vector<std::string>* list, const std::string& value) {
  if (value.empty()) return;
  const std::string v = toLower(value);
  for (std::size_t i = 0; i < list->size(); i++) {
    if ((*list)[i] == v) return;
  }
  list->push_back(v);
}
}  // namespace

bool looksLikeModuleName(const std::string& name) {
  const std::size_t dot = name.rfind('.');
  if (dot == std::string::npos || dot == 0) return false;
  const std::size_t extLen = name.size() - dot - 1;
  if (extLen < 2 || extLen > 5) return false;
  bool hasLetter = false;
  for (std::size_t i = dot + 1; i < name.size(); i++) {
    const unsigned char c = static_cast<unsigned char>(name[i]);
    if (!std::isalnum(c)) return false;
    if (std::isalpha(c)) hasLetter = true;
  }
  return hasLetter;
}

std::vector<std::string> distinctFaultingModules(const Snapshot& s) {
  // 2026-11-17: 모듈 이름처럼 생긴 값만 센다. 참여자 기록 56건 중 55건에서, 크래시가 아닌 WER 1001 보고의
  // 다른 칸("506d7054")이 오류 모듈로 섞여 '오류 모듈이 매번 다르다'(하드웨어 근거)로 잘못 읽혔다.
  std::vector<std::string> out;
  for (std::size_t i = 0; i < s.faulting_modules.size(); i++) {
    if (looksLikeModuleName(s.faulting_modules[i])) addUnique(&out, s.faulting_modules[i]);
  }
  for (std::size_t i = 0; i < s.events.size(); i++) {
    if (isAppCrashEvent(s.events[i]) && looksLikeModuleName(s.events[i].faulting_module)) {
      addUnique(&out, s.events[i].faulting_module);
    }
  }
  for (std::size_t i = 0; i < s.minidumps.size(); i++) {
    if (looksLikeModuleName(s.minidumps[i].faulting_module)) addUnique(&out, s.minidumps[i].faulting_module);
  }
  std::sort(out.begin(), out.end());
  return out;
}

bool isTargetProgram(const Snapshot& s, const std::string& name) {
  if (s.target_process.empty() || name.empty()) return false;
  if (equalsNoCase(name, s.target_process)) return true;
  // 확장자만 다른 표기는 같은 프로그램으로 본다: "godot" / "godot.exe", 그리고 "App.exe" 옆의 "App.dll"
  // (.NET 프로그램의 본체는 실행 파일과 이름이 같은 DLL 이다 — 2026-11-17 리허설에서 CrashDummy.dll 이
  // '종료해 볼 의심 프로그램'으로 따로 나왔다). 부분 일치는 쓰지 않는다: "app.exe" 와 "apphelper.dll" 은 다른 것.
  if (isDriverModuleName(name)) return false;
  const std::string a = normalizeName(name);
  return !a.empty() && a == normalizeName(s.target_process);
}

namespace {
// 경로의 폴더 부분(소문자, 구분자는 '\'), 끝에 '\' 포함. 구분자가 없으면 "".
std::string folderOf(const std::string& path) {
  std::string p = toLower(path);
  for (std::size_t i = 0; i < p.size(); i++) {
    if (p[i] == '/') p[i] = '\\';
  }
  const std::size_t cut = p.find_last_of('\\');
  return cut == std::string::npos ? "" : p.substr(0, cut + 1);
}

// 회사 이름의 첫 낱말(소문자, 글자·숫자만). "Mozilla Corporation" → "mozilla"
std::string firstWord(const std::string& company) {
  std::string w;
  for (std::size_t i = 0; i < company.size(); i++) {
    const unsigned char c = static_cast<unsigned char>(company[i]);
    if (std::isalnum(c) || c >= 0x80) {
      w += static_cast<char>(std::tolower(c));
    } else if (!w.empty()) {
      break;
    }
  }
  return w;
}

// 같은 제작사인가. 이름이 같거나, 첫 낱말이 같다(4글자 이상, 흔한 낱말 제외).
//   2026-12-03 웹 사례: firefox.exe 는 "Mozilla Corporation", 같은 폴더의 xul.dll·nss3.dll 등 7개는 "Mozilla Foundation" 이라
//   이름 전체 비교로는 자기 부품으로 묶이지 않았고, 본체와 부품 12개가 8% 씩 나눠 가졌다.
bool sameVendor(const std::string& a, const std::string& b) {
  if (equalsNoCase(a, b)) return true;
  const std::string wa = firstWord(a);
  if (wa.size() < 4 || wa != firstWord(b)) return false;
  return wa != "open" && wa != "free" && wa != "software" && wa != "team";
}
}  // namespace

bool isOwnComponent(const Snapshot& s, const ModuleInfo& m) {
  if (s.target_process.empty() || m.path.empty()) return false;
  if (m.company.empty() && m.signer.empty()) return false;  // 누구 것인지 알려 주는 것이 없다
  if (!equalsNoCase(m.process, s.target_process)) return false;
  if (isTargetProgram(s, m.name)) return false;  // 본체 자신은 '부품'이 아니라 대상 그 자체다
  for (std::size_t i = 0; i < s.modules.size(); i++) {
    const ModuleInfo& main = s.modules[i];
    if (!equalsNoCase(main.process, s.target_process) || !isTargetProgram(s, main.name)) continue;
    if (main.path.empty()) return false;
    if (!m.company.empty()) {
      if (main.company.empty() || !sameVendor(main.company, m.company)) return false;
    } else {
      // 버전 정보가 없는 DLL (2026-12-03 낮): 제조사 이름 대신 파일에 박힌 서명의 서명자 이름을 본체의 것과 견준다.
      // 글자 그대로 같을 때만 — 서명자 이름은 제조사 이름처럼 표기가 흔들리지 않는다. 수집기는 서명을 검증하지 않고
      // 이름만 적으므로(ModuleSigner) 이것은 '같은 곳에서 나온 파일로 보인다'는 단서이지 보증이 아니다.
      if (main.signer.empty() || !equalsNoCase(main.signer, m.signer)) return false;
    }
    const std::string dir = folderOf(main.path);
    if (dir.empty()) return false;
    std::string p = toLower(m.path);
    for (std::size_t k = 0; k < p.size(); k++) {
      if (p[k] == '/') p[k] = '\\';
    }
    return p.size() > dir.size() && p.compare(0, dir.size(), dir) == 0;
  }
  return false;
}

namespace {
// "5.41.429.8" 처럼 숫자와 점만으로 된 버전인가: 마디 3개 이상, 그중 하나는 두 자리 이상 ("1.0.0" 은 아니다).
bool distinctiveVersion(const std::string& v) {
  int parts = 0;
  int digits = 0;
  bool longPart = false;
  for (std::size_t i = 0; i < v.size(); i++) {
    const char c = v[i];
    if (c >= '0' && c <= '9') {
      if (++digits >= 2) longPart = true;
    } else if (c == '.') {
      if (digits == 0) return false;
      parts++;
      digits = 0;
    } else {
      return false;
    }
  }
  if (digits == 0) return false;
  return parts + 1 >= 3 && longPart;
}
}  // namespace

bool isTargetOwnChange(const Snapshot& s, const ChangeItem& ch) {
  if (s.target_process.empty()) return false;
  if (sameSubject(ch.subject, s.target_process)) return true;
  if (!distinctiveVersion(ch.version)) return false;
  for (std::size_t i = 0; i < s.modules.size(); i++) {
    const ModuleInfo& main = s.modules[i];
    if (!equalsNoCase(main.process, s.target_process) || !isTargetProgram(s, main.name)) continue;
    return main.version == ch.version;
  }
  return false;
}

std::string targetFaultModule(const Snapshot& s) {
  std::vector<std::string> mods;
  for (std::size_t i = 0; i < s.faulting_modules.size(); i++) {
    if (looksLikeModuleName(s.faulting_modules[i])) addUnique(&mods, s.faulting_modules[i]);
  }
  if (!s.target_process.empty()) {
    for (std::size_t i = 0; i < s.events.size(); i++) {
      const EventItem& e = s.events[i];
      if (!isAppCrashEvent(e) || !equalsNoCase(e.subject, s.target_process)) continue;
      if (looksLikeModuleName(e.faulting_module)) addUnique(&mods, e.faulting_module);
    }
    for (std::size_t i = 0; i < s.minidumps.size(); i++) {
      const MiniDumpInfo& d = s.minidumps[i];
      if (isKernelDump(d) || !equalsNoCase(d.process, s.target_process)) continue;
      if (looksLikeModuleName(d.faulting_module)) addUnique(&mods, d.faulting_module);
    }
  }
  std::string only;
  for (std::size_t i = 0; i < mods.size(); i++) {
    if (isDriverModuleName(mods[i])) continue;
    if (!only.empty()) return "";  // 두 가지 이상이면 한 모듈을 짚을 수 없다
    only = mods[i];
  }
  return only;
}

bool targetHasCrashRecord(const Snapshot& s) {
  if (s.target_process.empty()) return !distinctFaultingModules(s).empty();
  for (std::size_t i = 0; i < s.faulting_modules.size(); i++) {
    if (looksLikeModuleName(s.faulting_modules[i])) return true;
  }
  for (std::size_t i = 0; i < s.events.size(); i++) {
    const EventItem& e = s.events[i];
    if (isAppCrashEvent(e) && equalsNoCase(e.subject, s.target_process) && looksLikeModuleName(e.faulting_module)) {
      return true;
    }
  }
  for (std::size_t i = 0; i < s.minidumps.size(); i++) {
    const MiniDumpInfo& d = s.minidumps[i];
    if (!isKernelDump(d) && equalsNoCase(d.process, s.target_process) && looksLikeModuleName(d.faulting_module)) {
      return true;
    }
  }
  return false;
}

bool isWindowsInboxDriver(const DriverInfo& d) {
  if (containsNoCase(d.company, "microsoft")) return true;
  // 이름 목록: 2026-11-17 Windows 11 (빌드 26300) 한 대에서 드라이버 파일의 서명자가 "Microsoft Windows"(운영체제
  // 구성요소 서명)인 것을 하나씩 확인한 것만 넣었다 — 파일 시스템 필터로 등록된 서비스 전부와, 수집기가 '표준 경로 밖
  // 드라이버'로 올리는 cdd. 다른 Windows 판에만 있는 기본 드라이버는 여기 없다: 수집기가 드라이버 제조사를 함께
  // 보내면(위의 company) 목록 없이도 걸러진다. WdFilter 는 Defender 의 필터다: Defender 는 실시간 감시 목록
  // (security.realtime_av)으로 후보가 되므로, 같은 사실을 드라이버 상주로 한 번 더 세지 않는다.
  static const char* const kInbox[] = {
      "applockerfltr", "appvstrm", "appvvemgr", "appvvfs",        "bfs",       "bindflt", "cdd",      "cldflt",
      "filecrypt",     "fileinfo", "filetrace", "fltmgr",         "fsdepends", "luafv",   "mssecflt", "npsvctrig",
      "peauth",        "storqosflt", "ucpd",    "uevagentdriver", "unionfs",   "wcifs",   "wdfilter", "wimmount",
      "wof",           "wtd"};
  const std::string n = normalizeName(d.name);
  for (std::size_t i = 0; i < sizeof(kInbox) / sizeof(kInbox[0]); i++) {
    if (n == kInbox[i]) return true;
  }
  return false;
}

double maxCpuTemp(const Snapshot& s) {
  double t = -1;
  for (std::size_t i = 0; i < s.sensors.size(); i++) {
    if (s.sensors[i].cpu_temp > t) t = s.sensors[i].cpu_temp;
  }
  return t;
}

double maxGpuTemp(const Snapshot& s) {
  double t = -1;
  for (std::size_t i = 0; i < s.sensors.size(); i++) {
    if (s.sensors[i].gpu_temp > t) t = s.sensors[i].gpu_temp;
  }
  return t;
}

bool throttlingSeen(const Snapshot& s) {
  for (std::size_t i = 0; i < s.sensors.size(); i++) {
    if (s.sensors[i].throttling) return true;
    if (equalsNoCase(s.sensors[i].gpu_power_limit_reason, "thermal")) return true;
  }
  return false;
}

bool clockDropMatchesFrameDrop(const Snapshot& s, long long* whenOut) {
  if (s.sensors.size() < 3 || s.frames.size() < 3) return false;

  // 프레임타임이 중앙값의 1.8배를 넘는 첫 구간을 찾는다.
  std::vector<double> sorted;
  for (std::size_t i = 0; i < s.frames.size(); i++) sorted.push_back(s.frames[i].frame_ms);
  std::sort(sorted.begin(), sorted.end());
  const double median = sorted[sorted.size() / 2];

  long long dropAt = 0;
  for (std::size_t i = 0; i < s.frames.size(); i++) {
    if (s.frames[i].frame_ms > median * 1.8) {
      dropAt = s.frames[i].time;
      break;
    }
  }
  if (dropAt == 0) return false;

  // 같은 시각(±20초) 부근에서 클럭이 처음 값보다 15% 이상 떨어졌는가
  double firstClock = -1;
  double dropClock = -1;
  for (std::size_t i = 0; i < s.sensors.size(); i++) {
    const SensorSample& x = s.sensors[i];
    const double clock = x.gpu_clock > 0 ? x.gpu_clock : x.cpu_clock;
    if (clock <= 0) continue;
    if (firstClock < 0) firstClock = clock;
    long long diff = x.time - dropAt;
    if (diff < 0) diff = -diff;
    if (diff <= 20) dropClock = clock;
  }
  if (firstClock <= 0 || dropClock <= 0) return false;
  if (dropClock >= firstClock * 0.85) return false;
  if (whenOut) *whenOut = dropAt;
  return true;
}

bool isMicrosoftModule(const Snapshot& s, const std::string& moduleName) {
  for (std::size_t i = 0; i < s.modules.size(); i++) {
    if (equalsNoCase(s.modules[i].name, moduleName)) return s.modules[i].microsoft_signed;
  }
  // 모듈 목록에 없으면 윈도우 기본 모듈 이름만 예외 처리한다.
  const char* systemModules[] = {"ntdll.dll",  "kernelbase.dll", "kernel32.dll",
                                 "user32.dll", "win32u.dll",     "ucrtbase.dll"};
  for (int i = 0; i < 6; i++) {
    if (equalsNoCase(moduleName, systemModules[i])) return true;
  }
  return false;
}

bool isDriverModuleName(const std::string& moduleName) {
  const std::string n = toLower(moduleName);
  return n.size() > 4 && n.compare(n.size() - 4, 4, ".sys") == 0;
}

bool isWindowsClassFilter(const std::string& name) {
  const std::string n = normalizeName(name);
  return n == "kbdclass" || n == "mouclass";
}

int thirdPartyInputFilterCount(const Snapshot& s) {
  int n = 0;
  for (std::size_t i = 0; i < s.device_filters.keyboard_upper.size(); i++) {
    if (!isWindowsClassFilter(s.device_filters.keyboard_upper[i])) n++;
  }
  for (std::size_t i = 0; i < s.device_filters.mouse_upper.size(); i++) {
    if (!isWindowsClassFilter(s.device_filters.mouse_upper[i])) n++;
  }
  return n;
}

std::vector<int> detectionsOnTarget(const Snapshot& s) {
  std::vector<int> out;
  for (std::size_t i = 0; i < s.detections.size(); i++) {
    const SecurityDetection& d = s.detections[i];
    if (s.target_process.empty() || sameSubject(d.target, s.target_process) ||
        containsNoCase(d.target, normalizeName(s.target_process))) {
      out.push_back(static_cast<int>(i));
    }
  }
  return out;
}

int causeSignalsSince(const Snapshot& s, const std::string& category, long long since) {
  int n = 0;
  if (category == "thermal") {
    if (!s.available.sensors) return -1;
    for (std::size_t i = 0; i < s.sensors.size(); i++) {
      const SensorSample& x = s.sensors[i];
      if (x.time != 0 && x.time < since) continue;
      if (x.throttling || equalsNoCase(x.gpu_power_limit_reason, "thermal") || x.cpu_temp >= 95 ||
          x.gpu_temp >= 87) {
        n++;
      }
    }
    return n;
  }
  if (category == "power") {
    if (!s.available.events) return -1;
    for (std::size_t i = 0; i < s.events.size(); i++) {
      if (s.events[i].time >= since && isPowerLossEvent(s, s.events[i])) n++;
    }
    return n;
  }
  if (category == "memory") {
    if (!s.available.events) return -1;
    for (std::size_t i = 0; i < s.events.size(); i++) {
      if (s.events[i].time >= since && isMemoryEvent(s.events[i])) n++;
    }
    return n;
  }
  if (category == "storage") {
    if (!s.available.events) return -1;
    for (std::size_t i = 0; i < s.events.size(); i++) {
      if (s.events[i].time >= since && isDiskEvent(s.events[i])) n++;
    }
    return n;
  }
  if (category == "connection") {
    if (!s.available.events) return -1;
    for (std::size_t i = 0; i < s.events.size(); i++) {
      const EventItem& e = s.events[i];
      if (e.time < since) continue;
      if (isDisconnectEvent(e) || wheaComponent(e) == "pcie") n++;
    }
    return n;
  }
  if (category == "gpu_driver" || category == "display_util" || category == "other_driver" ||
      category == "os_update" || category == "peripheral_driver") {
    if (!s.available.events && !s.available.minidump) return -1;
    for (std::size_t i = 0; i < s.events.size(); i++) {
      const EventItem& e = s.events[i];
      if (e.time >= since && (isDisplayEvent(e) || isBugcheckEvent(e))) n++;
    }
    for (std::size_t i = 0; i < s.minidumps.size(); i++) {
      if (s.minidumps[i].time >= since && isKernelDump(s.minidumps[i])) n++;
    }
    return n;
  }
  if (category == "network_driver") {
    if (!s.available.events) return -1;
    for (std::size_t i = 0; i < s.events.size(); i++) {
      if (s.events[i].time >= since && isNetworkLinkEvent(s.events[i])) n++;
    }
    return n;
  }
  return -1;
}

int crashEventsSince(const Snapshot& s, long long since) {
  int n = 0;
  for (std::size_t i = 0; i < s.events.size(); i++) {
    const EventItem& e = s.events[i];
    if (!isAppCrashEvent(e) && e.id != 1002) continue;  // 1002 = 응답 없음(프리징)
    if (e.time != 0 && e.time < since) continue;
    if (!s.target_process.empty() && !e.subject.empty() &&
        !equalsNoCase(e.subject, s.target_process)) {
      continue;
    }
    n++;
  }
  return n;
}

}  // namespace signals
}  // namespace ce
