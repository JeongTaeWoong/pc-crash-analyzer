#include "ce/candidates.hpp"

#include <algorithm>
#include <cmath>
#include <cstdio>
#include <map>

#include "ce/signals.hpp"

namespace ce {

namespace {

// ─────────────────────────────────────────────────────────────────────────────
// [2단계] 원인 후보 만들기와 점수 매기기
//
// 흐름:
//   (1) 스냅샷의 여러 곳(로드된 DLL, 드라이버, 필터, 백신, 방화벽, 설치 이력, 크래시 덤프 ...)을 돌면서
//       "이게 범인일 수 있다"는 후보를 CandidateBag 에 넣고, 왜 그런지(근거, Evidence)를 붙인다.
//       같은 대상이 여러 곳에서 나오면 하나로 합친다. (vgk.sys 드라이버 + Riot Vanguard 설치 이력 = 한 후보)
//   (2) buildCandidates() 에서 근거들을 합쳐 점수를 계산한다.
//
//       점수 = (사전 비중 + 시간 상관 + 공존 상관 + 사례 DB + 직접 근거) × 층 보정 × 정황 보정
//
//       - 사전 비중 : 이 증상에서 이 종류가 원인인 경우가 원래 얼마나 많은가 (rules.json priors)
//       - 시간 상관 : 증상이 시작되기 직전에 설치·변경되었는가 (가까울수록 1에 가까움)
//       - 공존 상관 : 문제 순간에 그 자리에 있었는가 (대상 프로그램에 로드됨, 실시간 감시 중 등)
//       - 사례 DB   : 예전에 같은 증상에서 실제로 범인이었던 비율
//       - 직접 근거 : 사고 기록이 이 대상을 짚었는가 (크래시의 오류 모듈, 덤프 스택, 블루스크린 원인 드라이버,
//                     크래시 기록 없이 오류 코드로 끝남). 근거 종류 "fault". 공존 합과 따로 더한다.
//       - 층 보정   : 1단계에서 확률이 낮은 층의 후보는 점수를 깎는다
//       - 정황 보정 : 직접 근거를 가진 후보가 하나라도 있으면, '있었다 / 최근 설치됐다'뿐인 후보는 점수를 절반으로.
//                     기록이 오류 위치를 짚었는데 정황뿐인 후보가 그보다 앞서지 않게 한다 (2026-11-17).
//
//   (3) 모든 후보 점수의 합으로 나누어 확률로 만들고, 높은 순으로 정렬한다.
// ─────────────────────────────────────────────────────────────────────────────

// 후보 id 에 쓰는 이름: 소문자 + 공백은 '_' (명령줄에서 따옴표 없이 쓸 수 있게)
std::string idPart(const std::string& subject) {
  std::string out = toLower(subject);
  for (std::size_t i = 0; i < out.size(); i++) {
    if (out[i] == ' ') out[i] = '_';
  }
  return out;
}

// 표시명에서 제품 이름만 꺼낸다: "Riot Vanguard (커널 안티치트)" -> "Riot Vanguard"
std::string productOf(const std::string& label) {
  const std::size_t pos = label.find(" (");
  if (pos == std::string::npos) return label;
  return label.substr(0, pos);
}

// 후보를 id로 모으는 그릇. 같은 대상이 여러 경로(모듈·드라이버·이력)에서 나와도 한 건으로 합친다.
// 벡터가 늘어나면 참조가 무효가 되므로, 항상 '인덱스'로 주고받는다.
// [설명] CandidateBag 은 '후보를 담는 가방'이다.
//   get()         : (카테고리, 이름)으로 후보를 찾고, 없으면 새로 만들어 그 번호(인덱스)를 돌려준다.
//   addEvidence() : 그 후보에 근거 한 줄을 붙인다.
//   vector 에 원소가 추가되면 기존 참조(&)가 깨질 수 있어서, 참조 대신 '번호'로 주고받는다.
class CandidateBag {
 public:
  explicit CandidateBag(const Rules& r) : rules_(r) {}

  int get(const std::string& category, const std::string& subject, const std::string& label) {
    const std::string id = category + ":" + idPart(subject);
    std::map<std::string, int>::const_iterator it = index_.find(id);
    if (it != index_.end()) return it->second;

    // 같은 카테고리 안에서 이름이 사실상 같은 후보가 이미 있으면 그쪽에 합친다.
    const int similar = findSimilar(category, subject, label);
    if (similar >= 0) return similar;

    Candidate c;
    c.id = id;
    c.category = category;
    c.subject = subject;
    c.label = label.empty() ? subject : label;
    c.product = productOf(c.label);
    c.layer = layerOfCategory(category);
    c.stage = rules_.stageOf(category);
    c.in_focus = rules_.inFocus(category);
    items_.push_back(c);
    const int idx = static_cast<int>(items_.size()) - 1;
    index_[id] = idx;
    return idx;
  }

  void addEvidence(int idx, const std::string& kind, const std::string& detail, double contrib,
                   long long time) {
    Candidate& c = items_[idx];
    for (std::size_t i = 0; i < c.evidence.size(); i++) {
      if (c.evidence[i].kind == kind && c.evidence[i].detail == detail) return;  // 같은 근거는 한 번만
    }
    c.evidence.push_back(Evidence(kind, detail, contrib, time));
  }

  std::vector<Candidate>& items() { return items_; }

 private:
  int findSimilar(const std::string& category, const std::string& subject,
                  const std::string& label) const {
    if (normalizeName(subject).size() < 3) return -1;
    // 힌트로 제품을 알아낸 표시명은 "제품 (구성요소)" 꼴이다. 같은 제품의 드라이버·DLL 여러 개는 원인 하나로 본다
    // (10/29 Blender 실험: AhnLab Safe Transaction 커널 드라이버 5개가 각각 후보가 되어 확률을 나눠 가졌음).
    const std::string product = productOf(label);
    const bool hasProduct = product != label && normalizeName(product).size() >= 3;
    for (std::size_t i = 0; i < items_.size(); i++) {
      if (items_[i].category != category) continue;
      if (sameSubject(subject, items_[i].subject) || sameSubject(label, items_[i].label)) {
        return static_cast<int>(i);
      }
      if (hasProduct && items_[i].label != items_[i].product &&
          normalizeName(items_[i].product) == normalizeName(product)) {
        return static_cast<int>(i);
      }
    }
    return -1;
  }

  const Rules& rules_;
  std::vector<Candidate> items_;
  std::map<std::string, int> index_;
};

// 하드웨어 후보의 표시 이름 (카테고리마다 한 후보만 둔다)
std::string hardwareLabel(const std::string& category) {
  if (category == "thermal") return "냉각·온도 문제(스로틀링)";
  if (category == "power") return "전원·전력 공급 문제";
  if (category == "connection") return "케이블·장착 접촉 불량";
  if (category == "storage") return "저장장치 이상";
  if (category == "memory") return "메모리 이상";
  return category;
}

// ── 증상이 난 프로그램 '자신' (app_self, 2026-11-17) ──────────────────────────────────────────────
// 꺼진 프로그램은 충돌 '상대'가 아니다. 그 프로그램의 결함이라는 가설은 따로 둔다: 끌 상대가 없고, 처방은
// 업데이트·재설치다. 그 전에는 꺼진 프로그램이 '대상 프로세스에 로드된 모듈'로 우연히 후보에 들어가(other_sw)
// "의심 프로그램 종료"가 점검으로 나왔다. 지금은 앱 크래시(app_crash)에서만 만든다 — 응답 없음·느려짐은 그대로.
// 대상 이름이 파일 이름이 아니면(WER 1001 보고의 다른 칸이 대상으로 들어온 기록: "3b", "80073CF8") 만들지 않는다.
bool hasTargetCandidate(const Snapshot& s) {
  return s.symptom == Symptom::AppCrash && !s.target_process.empty() &&
         signals::looksLikeModuleName(s.target_process);
}

// 이름이 힌트 표에 걸리면(꺼진 것이 백신·안티치트 자신인 경우 등) 그 범주를 그대로 쓴다.
int targetCandidate(const std::string& name, const Rules& r, CandidateBag& bag) {
  std::string cat;
  std::string label;
  r.classifyName(name, name, "app_self", &cat, &label);
  if (cat == "app_self") label = name + " (프로그램 자체의 문제)";
  return bag.get(cat, name, label);
}

// 응답 없음에서 대상 프로그램 자신 (2026-12-04). 멈춘 프로그램도 충돌 '상대'가 아니다.
//   12/3 까지는 멈춘 프로그램이 '대상 프로세스에 로드된 모듈'로만 후보에 올랐다(other_sw, 0.6): 첫 점검이 "의심 프로그램 종료"였고,
//   같은 날 설치된 다른 프로그램(시간 상관뿐)에 밀린 기록이 있었다 — office1-hang 11/12: LibreOffice 25% · 멈춘 FaultLab 21%.
//   코어 하나를 계속 쓰며 멈춘 경우는 addFromBusyHang 이 app_busy 로 올린다. 여기는 그 밖의 멈춤(기다리며 서 있음)이다.
bool hasHangTarget(const Snapshot& s);
int busyHangRow(const Snapshot& s, bool* viaAverage, double* activeOut);

void addHungTargetItself(const Snapshot& s, const Rules& r, CandidateBag& bag) {
  if (!hasHangTarget(s) || busyHangRow(s, nullptr, nullptr) >= 0) return;
  const int idx = targetCandidate(s.target_process, r, bag);
  bag.addEvidence(idx, "coexist", "응답이 없던 프로그램 자신입니다.", 0.6, 0);
  if (s.trigger_kind != "auto_app_crash") return;
  // Windows 의 '응답 없음' 기록이 이 프로그램을 가리킨다. 이것은 '무엇이 멈췄나'의 기록이지 '왜 멈췄나'의 기록이 아니다:
  // 관측 근거(event·sensor)로 세지 않고 '그 자리에 있었다'(coexist)로 센다. 그래서 순위는 오르지만 weak_evidence 는 그대로
  // 참이다 — 원인을 가리키는 기록(무엇을 기다렸는지)이 생기기 전에는 "원인을 찾았다"고 말하지 않는다.
  // CPU 를 거의 쓰지 않았는지는 기록에 그 프로세스가 없을 때만 말한다.
  std::string detail = "Windows 가 이 프로그램을 '응답 없음'으로 기록했습니다.";
  if (s.recent.available && s.recent.cpu_measurements > 0) {
    bool seen = false;
    for (std::size_t i = 0; i < s.recent.top_cpu.size(); i++) {
      std::string stem = toLower(s.target_process);
      if (stem.size() > 4 && stem.compare(stem.size() - 4, 4, ".exe") == 0) stem.erase(stem.size() - 4);
      if (equalsNoCase(s.recent.top_cpu[i].name, stem)) seen = true;
    }
    if (!seen) {
      detail += " 그동안 이 프로그램은 CPU 를 많이 쓴 프로세스 목록에 한 번도 없었습니다 — 계산을 하다 멈춘 것이 아니라 "
                "무언가를 기다리며 서 있었다는 뜻입니다.";
    }
  }
  bag.addEvidence(idx, "coexist", detail, 0.4, 0);
}

void addTargetItself(const Snapshot& s, const Rules& r, CandidateBag& bag) {
  addHungTargetItself(s, r, bag);
  if (!hasTargetCandidate(s)) return;
  const int idx = targetCandidate(s.target_process, r, bag);
  bag.addEvidence(idx, "coexist", "꺼진 프로그램 자신입니다.", 0.6, 0);

  const std::string mod = signals::targetFaultModule(s);
  if (mod.empty()) return;
  if (signals::isTargetProgram(s, mod)) {
    // 오류 위치가 프로그램 자체 코드 안이다: 직접 근거
    bag.addEvidence(idx, "fault",
                    "크래시의 오류 모듈이 이 프로그램 자신입니다 (" + mod + ") — 오류가 프로그램 자체 코드 안에서 났습니다.",
                    0.9, 0);
  } else if (signals::isMicrosoftModule(s, mod)) {
    // Windows 구성요소 안에서 멈춘 경우: 그 코드를 부른 쪽은 이 프로그램이지만, 같은 프로세스에 끼어든 다른 모듈이
    // 원인일 수도 있어 위치를 짚은 것은 아니다. 근거로는 세되('event') 다른 후보를 낮추는 직접 근거로는 쓰지 않는다.
    bag.addEvidence(idx, "event",
                    "Windows 구성요소(" + mod + ") 안에서 멈췄습니다. 그 코드를 부른 쪽은 이 프로그램입니다.", 0.6, 0);
  }
}

// ── 프로그램 '안'에서 끝나지 않는 작업 (app_busy, 2026-12-04) ─────────────────────────────────────────
// 프로세스 하나가 코어 하나를 계속 다 쓰고 있으면, 그것은 '끼어든 다른 프로그램'이 아니라 그 프로그램 안에서 도는 무엇이다:
// 탭의 스크립트, 확장 프로그램, 플러그인, 자체 코드. 끌 상대는 프로그램 전체가 아니라 그 안의 그것이고, 첫 점검도 다르다
// ("의심 프로그램 종료"가 아니라 "그 프로그램의 작업 관리자에서 무엇이 CPU 를 쓰는지 본다").
// 12/3 까지는 이 근거를 other_sw 후보에 붙였다: 멈춘 브라우저의 첫 점검이 "의심 프로그램 종료"로 나왔고(E3), 느려짐에서는
// 사용자가 쓰던 프로그램이라는 이유로 아예 건너뛰었다(E2) — 12/4 실험실: 확장 프로그램이 코어 하나를 90초 동안 썼는데 Edge 는
// 후보에 없었고 백신이 45~52% 로 1순위였다.
// '계속'의 최소: 창의 마지막 두 번의 측정(약 1분)에 연달아 코어 하나의 70% 이상 (E3 의 (나)와 같은 눈금).
bool sustainedOneCore(const Snapshot& s, const RecentProc& p) {
  if (s.logical_cpus <= 0 || p.cpu_last < 0 || p.cpu_prev < 0) return false;
  const double one = 100.0 / s.logical_cpus;
  return p.cpu_last >= 0.7 * one && p.cpu_prev >= 0.7 * one;
}

// 프로세스 이름("msedge")이 대상 프로그램("msedge.exe")의 것인가. 부분 일치는 쓰지 않는다.
bool sameProgram(const std::string& procName, const std::string& target) {
  if (procName.empty() || target.empty()) return false;
  std::string stem = toLower(target);
  if (stem.size() > 4 && stem.compare(stem.size() - 4, 4, ".exe") == 0) stem.erase(stem.size() - 4);
  return equalsNoCase(procName, stem);
}

// 실행 파일 이름에서 ".exe" 를 뗀 것(소문자). 이벤트 기록의 이름에는 확장자가 있고 프로세스 목록의 이름에는 없다.
std::string exeStem(const std::string& name) {
  std::string stem = toLower(name);
  if (stem.size() > 4 && stem.compare(stem.size() - 4, 4, ".exe") == 0) stem.erase(stem.size() - 4);
  return stem;
}

// F1. 표시한 순간 화면 맨 앞에 있던 프로그램인가 (2026-12-04 — 잠정)
//   사용자가 프로그램을 지목하지 않고 표시하면 "무엇을 쓰다가 표시했는지"가 빠진다. 수집기는 10초마다 맨 앞 창의 프로세스를
//   적어 왔고(12/4 부터 스냅샷의 foreground 로 넘어온다), 표시 직전 한동안 앞에 있던 프로그램은 사용자가 그때 쓰던 프로그램이다.
//   조건: 지목이 없고, 마지막 측정이 표시 15초 안이며, 그 프로그램이 20초 이상(측정 두 번 이상) 계속 앞에 있었다.
//         방금 앞으로 온 창(알림·방금 켠 프로그램)은 '쓰던 프로그램'이라 하기 어려워 뺀다.
//   쓰임: 스스로 후보를 만들지 않는다. 다른 규칙이 관측으로 올린 후보(E4: 코어 하나를 계속 쓴 프로세스)가 그 프로그램일 때 정황을 하나 더한다.
//   본 것(12/4 실험실 기록 13건의 fgPid): 브라우저 사례 10건은 표시 전 50초 이상 그 브라우저가 앞에 있었다. 멈춤 사례 3건은 dwm 이었다
//         (응답 없는 창은 Windows 가 dwm 의 대역 창으로 바꿔 보여 준다) — 그래서 멈춤에는 이 규칙을 쓰지 않는다(H1 이 창을 직접 읽는다).
bool inFrontAtMark(const Snapshot& s, const std::string& procName) {
  if (!s.target_process.empty() || s.foreground_process.empty() || procName.empty()) return false;
  if (s.foreground_sec < 20 || s.foreground_read_sec < 0 || s.foreground_read_sec > 15) return false;
  return exeStem(s.foreground_process) == exeStem(procName);
}

// 종류 표시(수집기 ProcessRole)가 '프로그램이 제 안의 일을 맡긴 자식 프로세스'인가. 서비스·COM 대리 프로세스는
// 여러 프로그램이 함께 쓰는 그릇이라 여기에 넣지 않는다.
bool insideRole(const std::string& role) {
  if (role.empty()) return false;
  return role.compare(0, 7, "service") != 0 && role.compare(0, 13, "com-surrogate") != 0;
}

// 종류 표시를 사람이 읽는 말로. 모르는 표시는 그대로 보여 준다(지어내지 않는다).
std::string roleWords(const std::string& role) {
  if (role.empty()) return "";
  if (role.find("+extension") != std::string::npos || role == "contentproc/extension") return "확장 프로그램";
  if (role.compare(0, 8, "renderer") == 0 || role == "contentproc/tab" || role == "contentproc/web" ||
      role == "contentproc/webIsolated") {
    return "탭(페이지)";
  }
  if (role == "gpu-process" || role == "contentproc/gpu") return "그래픽(GPU) 처리";
  if (role.compare(0, 8, "utility/") == 0) return "보조 프로세스(" + role.substr(8) + ")";
  if (role.compare(0, 8, "service/") == 0) return "서비스 " + role.substr(8);
  if (role == "contentproc") return "자식 프로세스(탭·확장 등 — 종류는 기록에 없음)";
  return role;
}

// E3 의 조건: 응답 없음 + 대상과 이름이 같은 프로세스가 코어 하나를 계속 씀. 맞는 top_cpu 행의 번호, 없으면 -1.
// viaAverage 에는 (가) 잡힌 동안의 평균으로 맞았는지를 적어 준다 — 근거 글이 본 만큼만 말하게.
int busyHangRow(const Snapshot& s, bool* viaAverage, double* activeOut) {
  const ResourceRecent& t = s.recent;
  if (s.symptom != Symptom::Freeze || !t.available || s.logical_cpus <= 0 || s.target_process.empty()) return -1;
  const double one = 100.0 / s.logical_cpus;
  for (std::size_t i = 0; i < t.top_cpu.size(); i++) {
    const RecentProc& p = t.top_cpu[i];
    if (!sameProgram(p.name, s.target_process) || p.measurements < 2 || p.cpu_avg < 0 || p.cpu_last < 0) continue;
    const double active = (t.cpu_measurements > p.measurements) ? p.cpu_avg * t.cpu_measurements / p.measurements : p.cpu_avg;
    const bool lastIn = p.cpu_last >= 0.7 * one && p.cpu_last <= 1.3 * one;
    const bool activeIn = active >= 0.7 * one && active <= 1.3 * one;
    const bool prevIn = p.cpu_prev >= 0.7 * one && p.cpu_prev <= 1.3 * one;
    if (!lastIn || (!activeIn && !prevIn)) continue;
    if (viaAverage) *viaAverage = activeIn;
    if (activeOut) *activeOut = active;
    return static_cast<int>(i);
  }
  return -1;
}

bool hasHangTarget(const Snapshot& s) {
  return s.symptom == Symptom::Freeze && !s.target_process.empty() && signals::looksLikeModuleName(s.target_process);
}

// E4 의 조건: 느려짐 + 프로세스 하나가 코어 하나 이상을 계속 씀 + 그것이 (가) 사용자가 지목한 프로그램의 프로세스이거나
// (나) 종류 표시가 '프로그램 안의 자식 프로세스'다. 상한은 두지 않는다 — 느려짐에서는 여러 코어를 쓰는 쪽이 더 무겁다.
bool busySlowRow(const Snapshot& s, const RecentProc& p) {
  if (s.symptom != Symptom::Slow || !sustainedOneCore(s, p)) return false;
  return sameProgram(p.name, s.target_process) || insideRole(p.role);
}

// 대상 프로그램에 app_busy 후보가 생기는가 — 그때는 '대상 프로세스에 로드된 모듈'로서의 본체를 따로 후보에 올리지 않는다.
bool targetIsBusyInside(const Snapshot& s) {
  if (s.target_process.empty()) return false;
  if (busyHangRow(s, nullptr, nullptr) >= 0) return true;
  for (std::size_t i = 0; i < s.recent.top_cpu.size(); i++) {
    if (busySlowRow(s, s.recent.top_cpu[i]) && sameProgram(s.recent.top_cpu[i].name, s.target_process)) return true;
  }
  return false;
}

// app_busy 후보. 이름이 힌트 표에 걸리면(바쁜 것이 백신·안티치트 자신인 경우 등) 그 범주를 그대로 쓴다.
int busyCandidate(const std::string& subject, const std::string& hint, const std::string& role, const Rules& r,
                  CandidateBag& bag) {
  std::string cat;
  std::string label;
  r.classifyName(hint, subject, "app_busy", &cat, &label);
  if (cat == "app_busy") {
    const std::string words = roleWords(role);
    label = subject + (words.empty() ? "" : " 의 " + words) + " (프로그램 안에서 끝나지 않는 작업)";
  }
  return bag.get(cat, subject, label);
}

void addFromModules(const Snapshot& s, const Rules& r, CandidateBag& bag) {
  // 본체를 따로 다루는 경우: 꺼진 프로그램(addTargetItself), 안에서 바쁜 프로그램(addFromBusyHang · addFromBusySlow)
  const bool targetHandled = hasTargetCandidate(s) || hasHangTarget(s) || targetIsBusyInside(s);
  for (std::size_t i = 0; i < s.modules.size(); i++) {
    const ModuleInfo& m = s.modules[i];
    if (m.microsoft_signed) continue;
    if (targetHandled && signals::isTargetProgram(s, m.name)) continue;  // 대상 프로그램 자신은 위의 규칙들이 다룬다
    // 프로그램의 자기 부품(같은 제조사, 본체 폴더 아래)은 '끼어든 다른 것'이 아니다: 로드되어 있었다는 것만으로
    // 따로 후보에 올리지 않는다. 2026-12-03 웹 사례에서 Chrome 탭이 멈췄을 때 chrome.exe 와 Chrome 의
    // optimization_guide_internal.dll 이 33% 로 같은 순위였다. 크래시 기록이 그 부품을 오류 모듈로 짚은 경우는
    // addFromCrashModules 가 그대로 다룬다(여기서는 '있었다'는 근거만 뺀다).
    if (signals::isOwnComponent(s, m)) continue;
    std::string cat;
    std::string label;
    r.classifyName(m.name + " " + m.company, m.name, "other_sw", &cat, &label);
    const int idx = bag.get(cat, m.name, label);
    const bool inTarget = s.target_process.empty() || equalsNoCase(m.process, s.target_process);
    if (inTarget) {
      bag.addEvidence(idx, "coexist",
                      "문제 시점에 대상 프로세스(" + m.process + ")에 로드되어 있었습니다.", 0.6,
                      m.loaded_at);
    } else {
      bag.addEvidence(idx, "coexist", "문제 시점에 시스템에 로드되어 있었습니다(" + m.process + ").",
                      0.2, m.loaded_at);
    }
  }
}

void addFromDrivers(const Snapshot& s, const Rules& r, CandidateBag& bag) {
  for (std::size_t i = 0; i < s.drivers.size(); i++) {
    const DriverInfo& d = s.drivers[i];
    // Windows 에 들어 있는 드라이버는 어느 PC 에나 상주한다 — '상주 중'은 근거가 아니다 (2026-11-17).
    // 그 전에는 bindflt·CldFlt·luafv 등 14개가 각각 후보가 되어 꺼진 프로그램의 몫을 13% 로 묽혔고, 아무 문제 없는
    // PC 에서도 1순위로 나왔다. 이런 드라이버가 블루스크린의 원인으로 '기록'되면 그쪽 규칙(addFromCrashModules)이
    // 다룬다. Defender 의 WdFilter 도 여기서 빠진다 — 실시간 감시 근거(addFromSecurity)와 같은 사실이다.
    if (signals::isWindowsInboxDriver(d)) continue;
    std::string fallback = "other_sw";
    if (containsNoCase(d.type, "display")) {
      fallback = "gpu_driver";
    } else if (containsNoCase(d.type, "network")) {
      fallback = "network_driver";
    } else if (!containsNoCase(d.type, "kernel")) {
      fallback = "other_driver";
    }
    std::string cat;
    std::string label;
    r.classifyName(d.name + " " + d.display + " " + d.company, d.display.empty() ? d.name : d.display,
                   fallback, &cat, &label);
    const int idx = bag.get(cat, d.name, label);
    const std::string type = d.type.empty() ? "kernel" : d.type;
    bag.addEvidence(idx, "coexist", "커널 드라이버로 상주 중입니다 (" + type + ").", 0.5,
                    d.started_at);
  }
}

void addFilterList(const std::vector<std::string>& list, const std::string& where,
                   const std::string& fallback, double weight, const Rules& r, CandidateBag& bag) {
  for (std::size_t i = 0; i < list.size(); i++) {
    if (signals::isWindowsClassFilter(list[i])) continue;  // Windows 기본 클래스 드라이버
    std::string cat;
    std::string label;
    r.classifyName(list[i], list[i], fallback, &cat, &label);
    const int idx = bag.get(cat, list[i], label);
    bag.addEvidence(idx, "coexist", where + "에 필터 드라이버로 등록되어 있습니다.", weight, 0);
  }
}

void addFromDeviceFilters(const Snapshot& s, const Rules& r, CandidateBag& bag) {
  const double inputWeight = (s.symptom == Symptom::InputLoss) ? 0.7 : 0.25;
  addFilterList(s.device_filters.keyboard_upper, "키보드 클래스(UpperFilters)", "input_util",
                inputWeight, r, bag);
  addFilterList(s.device_filters.mouse_upper, "마우스 클래스(UpperFilters)", "input_util",
                inputWeight, r, bag);
  const double netWeight = (s.symptom == Symptom::NetworkFail) ? 0.7 : 0.25;
  addFilterList(s.device_filters.ndis_filters, "네트워크 어댑터(NDIS 필터)", "network_driver",
                netWeight, r, bag);
}

void addFromSecurity(const Snapshot& s, const Rules& r, CandidateBag& bag) {
  // 실시간 백신
  for (std::size_t i = 0; i < s.realtime_av.size(); i++) {
    std::string cat;
    std::string label;
    r.classifyName(s.realtime_av[i], s.realtime_av[i], "antivirus", &cat, &label);
    const int idx = bag.get(cat, s.realtime_av[i], label);
    const bool duplicate = s.realtime_av.size() > 1;
    bag.addEvidence(idx, "coexist", "실시간 감시가 켜져 있습니다.", duplicate ? 0.5 : 0.35, 0);
    if (duplicate) {
      bag.addEvidence(idx, "coexist", "실시간 감시 백신이 2개 이상 동시에 동작 중입니다.", 0.3, 0);
    }
  }

  // 방화벽 차단 기록
  for (std::size_t i = 0; i < s.firewall_blocks.size(); i++) {
    const FirewallBlock& f = s.firewall_blocks[i];
    if (!s.target_process.empty() && !equalsNoCase(f.process, s.target_process)) continue;
    const std::string name = f.product.empty() ? "보안 방화벽" : f.product;
    std::string cat;
    std::string label;
    // 방화벽 기록은 '그 제품의 방화벽 기능'이 원인이므로 security_firewall 로 묶는다.
    r.classifyName(name + " firewall", name, "security_firewall", &cat, &label);
    if (cat != "security_firewall") {
      cat = "security_firewall";
      label = name + " 방화벽";
    }
    const int idx = bag.get(cat, name, label);
    bag.addEvidence(idx, "coexist",
                    "대상 프로그램의 통신(" + f.direction + ")을 차단한 기록이 있습니다.", 0.8,
                    f.time);
  }

  // 탐지·격리 기록: 실행 불가(launch_fail)에서 가장 직접적인 근거
  const std::vector<int> dets = signals::detectionsOnTarget(s);
  for (std::size_t i = 0; i < dets.size(); i++) {
    const SecurityDetection& d = s.detections[dets[i]];
    std::string cat;
    std::string label;
    r.classifyName(d.product, d.product, "antivirus", &cat, &label);
    const int idx = bag.get(cat, d.product, label);
    std::string text = "대상 파일(" + d.target + ")을 " + d.action + " 처리했습니다";
    if (!d.threat.empty()) text += " (탐지명 " + d.threat + ")";
    bag.addEvidence(idx, "detection", text + ".", 0.95, d.time);
  }
}

void addFromChanges(const Snapshot& s, const Rules& r, CandidateBag& bag) {
  const long long ref = signals::referenceTime(s);
  for (std::size_t i = 0; i < s.changes.size(); i++) {
    const ChangeItem& ch = s.changes[i];
    double corr = signals::timeCorrelation(ch.time, ref, r);
    if (corr <= 0.05) continue;
    // 대상 프로그램 자신의 업데이트는 충돌 '상대'가 아니다(엔진 노트로 따로 안내한다).
    // 앱 크래시에서는 '프로그램 자체의 문제' 후보의 시간 근거가 된다: 바뀐 직후부터 꺼진다면 새 버전의 결함일 수 있다.
    // 이름이 달라도 버전이 본체 실행 파일과 같으면 같은 프로그램이다("네이버 웨일" 과 whale.exe — 2026-12-03 웨일 사례에서
    // 꺼진 프로그램이 '최근 설치된 다른 프로그램'으로 한 번 더 후보에 올라 첫 점검이 "네이버 웨일을 종료하고 재현"이었다).
    if (signals::isTargetOwnChange(s, ch)) {
      if (hasTargetCandidate(s)) {
        const std::string when0 =
            ch.time != 0 ? json::formatIso8601(ch.time, s.tz_offset_minutes) : "시각 미상";
        std::string d0 = "이 프로그램 자신이 증상 직전에 설치·변경되었습니다 (" + when0;
        if (!ch.version.empty()) d0 += ", " + ch.version;
        bag.addEvidence(targetCandidate(s.target_process, r, bag), "time_corr", d0 + ").", corr, ch.time);
      }
      continue;
    }
    // 브라우저·런처처럼 스스로 업데이트되는 프로그램의 '설치' 기록은 사용자 행동이 아닐 가능성이 커 가중을 1/4 로
    const bool autoNoise = r.isAutoUpdateNoise(ch.subject);
    if (autoNoise) corr *= 0.25;
    std::string fallback = "other_sw";
    if (ch.kind == "os_update") {
      fallback = "os_update";
    } else if (ch.kind == "driver_update") {
      fallback = "other_driver";
    }
    std::string cat;
    std::string label;
    r.classifyName(ch.subject, ch.subject, fallback, &cat, &label);
    // 하드웨어 설정 변경(예: 메모리 XMP)은 그 하드웨어 후보 하나로 합친다.
    std::string subject = ch.subject;
    if (layerOfCategory(cat) == Layer::Hardware) {
      subject = cat;
      label = hardwareLabel(cat);
    }
    const int idx = bag.get(cat, subject, label);
    const std::string when =
        ch.time != 0 ? json::formatIso8601(ch.time, s.tz_offset_minutes) : "시각 미상";
    const std::string verb = ch.kind == "install" ? "설치" : "변경";
    std::string detail = "증상 시작 직전에 " + verb + "되었습니다 (" + when;
    if (!ch.version.empty()) detail += ", " + ch.version;
    detail += ").";
    if (autoNoise) detail += " 자동 업데이트 프로그램이라 시간 상관 가중을 낮췄습니다.";
    bag.addEvidence(idx, "time_corr", detail, corr, ch.time);
  }
  // 베이스라인 대비 추가된 항목도 동일하게 다룬다(설치 이력 레지스트리 누락 대비).
  for (std::size_t i = 0; i < s.baseline.added.size(); i++) {
    const std::string& added = s.baseline.added[i];
    std::string cat;
    std::string label;
    r.classifyName(added, added, "other_sw", &cat, &label);
    const int idx = bag.get(cat, added, label);
    bag.addEvidence(idx, "time_corr", "설치 직후 베이스라인에는 없던 항목입니다(이후 추가됨).",
                    0.55, 0);
  }
}

// 모듈 이름으로 스냅샷 모듈 목록에서 제조사를 찾는다(오류 모듈 분류를 모듈 목록과 일치시키기 위해).
std::string companyOfModule(const Snapshot& s, const std::string& name) {
  for (std::size_t i = 0; i < s.modules.size(); i++) {
    if (equalsNoCase(s.modules[i].name, name)) return s.modules[i].company;
  }
  return "";
}

void addFromCrashModules(const Snapshot& s, const Rules& r, CandidateBag& bag) {
  // (1) 앱 크래시의 오류 모듈: 매번 다르면 특정 모듈을 지목할 수 없으므로 1종일 때만 후보로 올린다.
  //     .sys(커널 드라이버)는 아래 (3) 블루스크린 쪽에서 따로 다룬다.
  //     지목된 프로그램이 있으면 '그 프로그램의' 크래시 기록만 본다 (2026-11-17). 그 전에는 같은 5분 창에 다른 기록이
  //     하나만 섞여도 '1종이 아니다'가 되어, 오류 모듈이 분명한 크래시에서 이 근거가 통째로 빠졌다(참여자 기록 56건 중 55건).
  //     오류 모듈이 꺼진 프로그램 자신이면 addTargetItself 가 다룬다.
  std::string faultMod = signals::targetFaultModule(s);
  if (s.target_process.empty()) {
    const std::vector<std::string> all = signals::distinctFaultingModules(s);
    std::vector<std::string> faulting;
    for (std::size_t i = 0; i < all.size(); i++) {
      if (!signals::isDriverModuleName(all[i])) faulting.push_back(all[i]);
    }
    faultMod = faulting.size() == 1 ? faulting[0] : "";
  }
  if (!faultMod.empty() && !signals::isMicrosoftModule(s, faultMod) &&
      !(hasTargetCandidate(s) && signals::isTargetProgram(s, faultMod))) {
    std::string cat;
    std::string label;
    r.classifyName(faultMod + " " + companyOfModule(s, faultMod), faultMod, "other_sw", &cat, &label);
    const int idx = bag.get(cat, faultMod, label);
    bag.addEvidence(idx, "fault", "크래시의 오류 모듈로 기록되었습니다.", 0.9, 0);
  }

  // (2) 미니덤프 스택에 남은 서드파티 모듈. 오류 모듈이 ntdll 처럼 시스템 모듈이어도
  //     실제로 호출 경로에 끼어든 모듈을 짚어낼 수 있다.
  for (std::size_t i = 0; i < s.minidumps.size(); i++) {
    const MiniDumpInfo& d = s.minidumps[i];
    for (std::size_t k = 0; k < d.third_party_in_stack.size(); k++) {
      const std::string& mod = d.third_party_in_stack[k];
      if (mod.empty() || signals::isMicrosoftModule(s, mod)) continue;
      std::string cat;
      std::string label;
      r.classifyName(mod + " " + companyOfModule(s, mod), mod, "other_sw", &cat, &label);
      const int idx = bag.get(cat, mod, label);
      bag.addEvidence(idx, "fault", "크래시 덤프의 호출 스택에 이 모듈이 있습니다 (" + mod + ").",
                      0.75, d.time);
    }
  }

  bool sawCulprit = false;   // 2026-12-09: 원인 드라이버를 미니덤프에서 읽었는가
  // (3) 블루스크린 커널 덤프의 원인 드라이버. 하드웨어 버그체크(0x124 등)는 드라이버 탓이 아니므로
  //     여기서 제외하고 하드웨어 후보 쪽 근거로 쓴다.
  for (std::size_t i = 0; i < s.minidumps.size(); i++) {
    const MiniDumpInfo& d = s.minidumps[i];
    if (!signals::isKernelDump(d) || signals::isHardwareBugcheck(d.bugcheck)) continue;
    if (d.faulting_module.empty() || signals::isMicrosoftModule(s, d.faulting_module)) continue;
    std::string display = d.faulting_module;
    std::string company;
    for (std::size_t k = 0; k < s.drivers.size(); k++) {
      if (equalsNoCase(s.drivers[k].name, d.faulting_module)) {
        display = s.drivers[k].display.empty() ? s.drivers[k].name : s.drivers[k].display;
        company = s.drivers[k].company;
      }
    }
    std::string cat;
    std::string label;
    r.classifyName(d.faulting_module + " " + display + " " + company, display, "other_driver", &cat, &label);
    const int idx = bag.get(cat, d.faulting_module, label);
    bag.addEvidence(idx, "fault", "블루스크린(" + d.bugcheck + ")의 원인 드라이버로 기록되었습니다.", 0.95,
                    d.time);
    sawCulprit = true;
  }

  // (3-1) 2026-12-09: 원인 드라이버를 읽지 못했지만 Kernel-Power 41 의 블루스크린 코드가 커널 드라이버 오류 계열이면(0xD1 등),
  //       이름 모를 '커널 드라이버' 후보 하나를 둔다 — 점검은 other_driver 의 것(최근 설치 · 업데이트한 드라이버 되돌리기).
  //       실험실 가상 PC 의 NotMyFault 블루스크린(0xD1)이 이 후보 없이 '전원'(사전 비중)을 1순위로 내던 것을 고친다.
  if (!sawCulprit) {
    for (std::size_t i = 0; i < s.events.size(); i++) {
      const EventItem& e = s.events[i];
      if (!signals::isKernelPower41(e)) continue;
      const long long code = signals::bugcheckCodeOf(e.subject);
      if (signals::bugcheckFamily(code) != "driver") continue;
      char hex[16];
      std::snprintf(hex, sizeof(hex), "0x%llX", code);
      const int idx = bag.get("other_driver", "kernel-driver-bugcheck", "커널 드라이버(블루스크린의 원인 — 이름은 미니덤프에)");
      bag.addEvidence(idx, "fault", std::string("블루스크린 코드 ") + hex + " " + signals::bugcheckName(code) +
                      " 은(는) 커널 드라이버가 잘못된 메모리에 접근할 때 나는 오류 계열입니다.", 0.9, e.time);
      break;
    }
  }
}

// 수치 표시용 (소수 1자리)
std::string fmt1(double v) {
  char buf[32];
  std::snprintf(buf, sizeof(buf), "%.1f", v);
  return buf;
}
std::string fmt2(double v) {
  char buf[32];
  std::snprintf(buf, sizeof(buf), "%.2f", v);
  return buf;
}

// 수집기 v0.6 의 60분 자원 추세(resource_trends)로 느려짐 메커니즘 후보를 만든다 (docs/slowdown-mechanisms.md 2절 분기표).
//   A 앱 메모리 증가 : 초점 프로세스의 Private Bytes 가 분당 5MB 이상 단조 증가(R² ≥ 0.7) → 그 프로그램 자체(other_sw 등)
//   C 열 스로틀     : GPU 최고 온도 83℃ 이상이면서 최저 클럭이 최고의 75% 미만 → thermal
//   E 외부 간섭     : 초점이 아닌 프로세스가 60분 평균 CPU 10% 이상 → 그 프로세스(hints 로 백신·금융보안 분류)
// 느려짐(slow)이 아닌 증상에서도 근거는 붙이되 기여도를 절반으로 — 크래시 직전 메모리 폭증은 참고 정보다.
void addFromResourceTrends(const Snapshot& s, const Rules& r, CandidateBag& bag) {
  const ResourceTrends& t = s.trends;
  if (!t.available) return;
  const double scale = (s.symptom == Symptom::Slow) ? 1.0 : 0.5;

  // A. 초점 프로세스 메모리 증가
  if (t.has_focus && t.focus.samples >= 10 && t.focus.priv_slope_mb_per_min >= 5.0 && t.focus.priv_r2 >= 0.7) {
    // 프로그램 '자체'의 메모리 누적은 충돌 상대가 아니라 app_memory 범주(저장 후 재시작·캐시 비우기 처방)
    const int idx = bag.get("app_memory", t.focus.name, t.focus.name + " (프로그램 자체의 메모리 누적)");
    bag.addEvidence(idx, "sensor",
                    "최근 " + std::to_string(t.window_minutes) + "분 동안 메모리가 분당 " +
                        fmt1(t.focus.priv_slope_mb_per_min) + "MB 씩 꾸준히 늘었습니다 (" +
                        fmt1(t.focus.priv_mb_start) + "→" + fmt1(t.focus.priv_mb_now) + "MB, R² " +
                        fmt2(t.focus.priv_r2) + ").",
                    0.8 * scale, 0);
    if (t.commit_pct_now >= 85) {
      bag.addEvidence(idx, "sensor",
                      "시스템 커밋 메모리가 " + fmt1(t.commit_pct_now) + "% 로 한계에 가깝습니다.", 0.5 * scale, 0);
    }
    if (t.focus.handle_slope_per_min >= 2.0) {
      bag.addEvidence(idx, "sensor", "핸들 수도 분당 " + fmt1(t.focus.handle_slope_per_min) + "개씩 늘고 있습니다 (누수 의심).",
                      0.3 * scale, 0);
    }
  }
  // 초점이 아닌 프로세스가 강하게 늘어나는 경우 (지정 대상이 틀렸거나 배경 프로그램이 원인) — 10/29 Blender 실험에서 필요
  for (std::size_t i = 0; i < t.memory_growers.size(); i++) {
    const ProcTrend& g = t.memory_growers[i];
    if (t.has_focus && (g.pid == t.focus.pid || sameSubject(g.name, t.focus.name))) continue;
    if (g.samples < 10 || g.priv_slope_mb_per_min < 10.0 || g.priv_r2 < 0.8) continue;
    const int idx = bag.get("app_memory", g.name, g.name + " (프로그램 자체의 메모리 누적)");
    bag.addEvidence(idx, "sensor",
                    "최근 " + std::to_string(t.window_minutes) + "분 동안 이 프로세스의 메모리가 분당 " +
                        fmt1(g.priv_slope_mb_per_min) + "MB 씩 늘었습니다 (R² " + fmt2(g.priv_r2) + ", 초점 프로그램 아님).",
                    0.6 * scale, 0);
  }
  if (!t.has_focus && t.commit_pct_now >= 85 && !t.memory_growers.empty() &&
             t.memory_growers[0].priv_slope_mb_per_min >= 5.0) {
    // 초점이 없을 때(수동 마킹에서 전경을 못 잡은 경우) 가장 빨리 늘어난 프로세스를 올린다
    const ProcTrend& g = t.memory_growers[0];
    const int idx = bag.get("app_memory", g.name, g.name + " (프로그램 자체의 메모리 누적)");
    bag.addEvidence(idx, "sensor",
                    "커밋 메모리 " + fmt1(t.commit_pct_now) + "% 상태에서 이 프로세스의 메모리가 분당 " +
                        fmt1(g.priv_slope_mb_per_min) + "MB 씩 늘었습니다.",
                    0.6 * scale, 0);
  }

  // B. GPU 메모리(VRAM) 압박: 최근 60분 최대 사용률 90% 이상 — 초점 프로그램(없으면 GPU) 에 근거를 단다
  if (t.gpu_mem_pct_max >= 90.0 && t.gpu_mem_total_mb > 0) {
    const std::string detail = "GPU 메모리가 총량 " + fmt1(t.gpu_mem_total_mb / 1024.0) + "GB 의 " +
                               fmt1(t.gpu_mem_pct_max) + "% 까지 찼습니다" +
                               (t.gpu_name.empty() ? "" : " (" + t.gpu_name + ")") +
                               ". 넘치면 시스템 메모리로 밀려나 급격히 느려집니다.";
    if (t.has_focus) {
      const int idx = bag.get("app_memory", t.focus.name, t.focus.name + " (프로그램 자체의 메모리 누적)");
      bag.addEvidence(idx, "sensor", detail, 0.6 * scale, 0);
    } else {
      std::string cat;
      std::string label;
      r.classifyName(t.gpu_name, t.gpu_name.empty() ? "GPU" : t.gpu_name, "gpu_driver", &cat, &label);
      const int idx = bag.get(cat, t.gpu_name.empty() ? "gpu" : t.gpu_name, label);
      bag.addEvidence(idx, "sensor", detail, 0.4 * scale, 0);
    }
  }

  // C. GPU 열 스로틀 (온도↑ 클럭↓ 공존)
  if (t.gpu_temp_max >= 83 && t.gpu_clock_max > 0 && t.gpu_clock_min >= 0 &&
      t.gpu_clock_min < 0.75 * t.gpu_clock_max) {
    const int idx = bag.get("thermal", "thermal", hardwareLabel("thermal"));
    bag.addEvidence(idx, "sensor",
                    "최근 " + std::to_string(t.window_minutes) + "분 GPU 최고 " + fmt1(t.gpu_temp_max) +
                        "℃, 클럭이 " + fmt1(t.gpu_clock_max) + "→" + fmt1(t.gpu_clock_min) + "MHz 로 떨어졌습니다.",
                    0.7 * scale, 0);
  }

  // E. 외부 간섭: 초점이 아닌 상주 프로세스의 CPU 점유
  for (std::size_t i = 0; i < t.top_cpu.size(); i++) {
    const ProcTrend& p = t.top_cpu[i];
    if (p.cpu_avg < 10.0 || p.samples < 10) continue;
    if (t.has_focus && (p.pid == t.focus.pid || sameSubject(p.name, t.focus.name))) continue;
    if (!s.target_process.empty() && sameSubject(p.name, s.target_process)) continue;
    std::string cat;
    std::string label;
    r.classifyName(p.name, p.name, "other_sw", &cat, &label);
    const int idx = bag.get(cat, p.name, label);
    bag.addEvidence(idx, "coexist",
                    "배경에서 최근 " + std::to_string(t.window_minutes) + "분 평균 CPU " + fmt1(p.cpu_avg) +
                        "% 를 계속 점유했습니다.",
                    0.6 * scale, 0);
  }

  // CPU 속도 제한 이벤트(Kernel-Processor-Power 37): Microsoft 는 펌웨어·전원 정책 원인을 들므로 power 쪽에 둔다
  int limited = 0;
  for (std::size_t i = 0; i < s.events.size(); i++) {
    if (s.events[i].id == 37 && containsNoCase(s.events[i].provider, "Processor-Power")) limited++;
  }
  if (limited > 0) {
    const int idx = bag.get("power", "power", hardwareLabel("power"));
    bag.addEvidence(idx, "event",
                    "프로세서 속도가 시스템 펌웨어에 의해 제한된 기록이 " + std::to_string(limited) + "건 있습니다 (이벤트 37).",
                    0.5 * scale, 0);
  }
}

// 수집기의 '덤프 창' 자원 요약(resource_recent, 마킹 전 5분~후 30초)으로 후보를 만든다.
// 60분 추세(addFromResourceTrends)는 프로세스가 10분 이상 살아야 행이 생기므로, 방금 켠 프로그램이 몇 분 동안
// CPU·메모리·디스크를 차지해 느려진 경우는 여기서만 잡힌다 (2026-11-12 가상 머신 사례 13개에서 추세 항목이 전부 비어 있었다).
//   E2 짧은 CPU 점유 : 창 안에서 2회 이상 측정(1분 이상)에 걸쳐 최대 50% 이상, 잡힌 동안 평균 25% 이상 → 그 프로세스
//                      (세기는 가장 많이 쓴 프로세스 대비 비율. 2026-11-13 두 번째 세션 뒤 고침)
//   A2 메모리 압박   : 마킹 시점 커밋 85% 이상 + 가장 큰 프로세스가 커밋 한도의 30% 이상 → 그 프로그램(app_memory)
//   D2 디스크 포화   : 가장 바쁜 디스크가 창 평균 80% 이상 바쁨(또는 90% 이상인 표본이 3개 이상) + 입출력 1위 프로세스
//                      평균 1MB/s 이상 → 그 프로세스
//                      (다) 포화는 아니어도 그 프로세스가 잡힌 동안 평균 300MB/s 이상을 읽고 썼고 디스크의 처리량도
//                      그만큼이었으면 약한 근거로 올린다 (2026-12-06)
// 기준값은 잠정값이다. 근거: 주입 사례(전 코어 점유 99%·평균 31.8%, 4GB 중 3.5GB 점유로 커밋 87~96%)와
// 기존 60분 규칙(평균 10%, 커밋 85%)의 눈금. 실제 프로그램 사례가 쌓이면 다시 맞춘다 (docs/rules_rationale.md).
// 측정이 한 번뿐인 까닭이 '방금 켜졌기 때문'인 프로세스 (2026-12-04, 수집기의 started_sec_before_mark 가 있어야 안다).
//   CPU 는 30초마다 재고, 새 프로세스는 두 번째 읽기부터 값이 나온다 — 켜진 지 90초가 안 된 프로세스는 많아야 한두 번 잡힌다.
//   E2 는 '2회 이상'을 요구해 왔다(한 번의 튐을 거르려고). 그래서 켜자마자 전 코어를 쓴 프로그램을 45초 만에 표시한 기록에서
//   그 프로그램이 후보에 없었다 — video1-cpu-hog 11/12: 마킹 44초 전에 켜져 99.2%, 측정 1회, 1순위는 같은 날 설치된 다른 프로그램.
//   조건: 측정 1회 + 그 값이 마킹 무렵의 것(cpu_last) + 50% 이상 + 마킹 전 90초 안에 켜짐.
bool justStartedHog(const RecentProc& p) {
  return p.measurements == 1 && p.cpu_last >= 50.0 && p.started_sec_before_mark >= 0 && p.started_sec_before_mark <= 90;
}

void addFromResourceRecent(const Snapshot& s, const Rules& r, CandidateBag& bag) {
  const ResourceRecent& t = s.recent;
  if (!t.available) return;
  const double scale = (s.symptom == Symptom::Slow) ? 1.0 : 0.5;
  const std::string span = t.window_seconds >= 90 ? "약 " + std::to_string((t.window_seconds + 30) / 60) + "분"
                                                   : std::to_string(t.window_seconds) + "초";

  // E2. 짧은 CPU 점유
  //   평균은 '그 프로세스가 측정에 잡힌 동안'의 평균(activeAvg)으로 본다. 창 전체 평균(cpu_avg)은 마킹 45초 전에 켜진
  //   프로그램을 5분 창으로 나눠 기준 언저리까지 묽힌다 (2026-11-13 office2 cpu-hog: 창 평균 15.9%, 잡힌 3회 평균 63.6%).
  //   근거 세기는 가장 많이 쓴 프로세스 대비 비율로 줄인다. 범인이 평균 65% 를 쓰는 동안 23% 를 쓴 백신이 같은 세기를
  //   받아, 사전 가중치 차이만으로 1순위가 된 일이 있었다 (같은 날 office1 cpu-hog-long).
  std::vector<double> activeAvg(t.top_cpu.size(), 0.0);
  double heaviest = 0;
  for (std::size_t i = 0; i < t.top_cpu.size(); i++) {
    const RecentProc& p = t.top_cpu[i];
    if (p.measurements <= 0 || p.cpu_avg < 0) continue;
    activeAvg[i] = (t.cpu_measurements > p.measurements) ? p.cpu_avg * t.cpu_measurements / p.measurements : p.cpu_avg;
    if (p.cpu_max >= 50.0 && (p.measurements >= 2 || justStartedHog(p)) && activeAvg[i] > heaviest) heaviest = activeAvg[i];
  }
  for (std::size_t i = 0; i < t.top_cpu.size(); i++) {
    const RecentProc& p = t.top_cpu[i];
    const bool fresh = justStartedHog(p);
    if (p.cpu_max < 50.0 || (p.measurements < 2 && !fresh) || activeAvg[i] < 25.0) continue;
    if (!s.target_process.empty() && sameSubject(p.name, s.target_process)) continue;  // 사용자가 쓰던 프로그램 자체의 작업
    if (busySlowRow(s, p)) continue;  // 프로그램 안의 자식 프로세스가 코어를 계속 쓰는 경우는 E4(addFromBusySlow)가 다룬다
    std::string cat;
    std::string label;
    r.classifyName(p.name, p.name, "other_sw", &cat, &label);
    const int idx = bag.get(cat, p.name, label);
    std::string detail = "마킹 직전 " + span + " 가운데 측정 " + std::to_string(p.measurements) + "회(약 " +
                         std::to_string(p.measurements * 30) + "초)에 걸쳐 CPU 를 평균 " + fmt1(activeAvg[i]) +
                         "%, 최대 " + fmt1(p.cpu_max) + "% 썼습니다";
    if (fresh && p.measurements < 2) {
      detail = "마킹 " + std::to_string(p.started_sec_before_mark) + "초 전에 켜진 프로세스이고, 그 뒤 한 번뿐인 측정에서 CPU 를 " +
               fmt1(p.cpu_last) + "% 쓰고 있었습니다(측정은 30초마다라 방금 켜진 프로세스는 한 번만 잡힙니다)";
    }
    if (t.cpu_total_pct_max >= 0) detail += " (같은 구간 PC 전체 최대 " + fmt1(t.cpu_total_pct_max) + "%)";
    const double share = heaviest > 0 ? activeAvg[i] / heaviest : 1.0;
    bag.addEvidence(idx, "coexist", detail + ".", (t.cpu_total_pct_max >= 90 ? 0.7 : 0.5) * share * scale, 0);
  }

  // A2. 메모리 압박 + 큰 프로세스
  //   (가) 마킹 시점 커밋 85% 이상이고 가장 큰 프로세스가 커밋 한도의 30% 이상.
  //   (나) 2026-12-03 추가: 프로세스 하나가 혼자서 커밋 한도의 절반 이상을 쓰면 85% 에 못 미쳐도 올린다.
  //        Windows 10 게스트(배경 프로그램 없음, 한도 11.1GB)에서 넣은 문제가 7.1GB(63.8%)를 잡았는데 전체는 83.5% 라
  //        (가)의 85% 에 1.5%p 모자라 후보에 없었다. 전체 비율은 그 PC 에 다른 것이 얼마나 켜져 있느냐에 달렸고,
  //        '이 프로세스가 혼자 절반'은 그와 무관하다. 기준 50% 도 잠정값이다 (docs/rules_rationale.md).
  const bool memPressured = t.commit_pct_last >= 85 && !t.top_memory.empty() &&
                            t.top_memory[0].priv_mb_last >= 0.3 * t.commit_limit_mb;
  const bool memAlone = !t.top_memory.empty() && t.top_memory[0].priv_mb_last >= 0.5 * t.commit_limit_mb;
  if (t.commit_limit_mb > 0 && (memPressured || memAlone)) {
    const RecentProc& p = t.top_memory[0];
    {
      const int idx = bag.get("app_memory", p.name, p.name + " (프로그램 자체의 메모리 누적)");
      bag.addEvidence(idx, "sensor",
                      (t.commit_pct_last >= 0 ? "커밋 메모리가 " + fmt1(t.commit_pct_last) + "% 인 상태에서 " : std::string()) +
                          "이 프로세스가 " + fmt1(p.priv_mb_last) + "MB(커밋 한도의 " +
                          fmt1(100.0 * p.priv_mb_last / t.commit_limit_mb) + "%)를 쓰고 있습니다.",
                      0.8 * scale, 0);
      if (p.started_in_window) {
        bag.addEvidence(idx, "sensor", "이 프로세스는 마킹 직전 " + span + " 안에 새로 켜졌습니다.", 0.4 * scale, 0);
      } else if (p.priv_mb_delta >= 500) {
        bag.addEvidence(idx, "sensor",
                        "최근 " + std::to_string(p.seconds) + "초 사이 메모리가 " + fmt1(p.priv_mb_delta) + "MB 늘었습니다.",
                        0.4 * scale, 0);
      }
    }
  }

  //   (다) 2026-12-03 추가: 같은 이름의 프로세스를 더한 값(top_memory_by_name, 수집기가 같은 날부터 싣는다).
  //        브라우저는 탭마다 프로세스를 따로 둔다. 탭 20개를 연 Chrome 사례에서 커밋은 95.5% 였는데 프로세스 하나하나는
  //        176MB 라 (가)(나)에 걸리지 않았고, 근거 없는 사전 가중치만으로 백신이 1순위(45%)가 됐다.
  //        조건은 (가)와 같은 눈금: 커밋 85% 이상 + 그 이름의 합계가 커밋 한도의 30% 이상.
  //        (가)(나)가 이미 같은 이름을 올렸으면 더하지 않는다(같은 사실을 두 번 세지 않는다). 다른 이름의 큰 프로세스가
  //        따로 있으면 둘 다 후보가 되고, 세기는 둘 가운데 큰 쪽 대비 비율로 줄인다(E2 와 같은 약속).
  if (t.commit_limit_mb > 0 && t.commit_pct_last >= 85 && !t.top_memory_by_name.empty()) {
    const RecentProcGroup& g = t.top_memory_by_name[0];
    const bool singleFired = memPressured || memAlone;
    const double single = t.top_memory.empty() ? 0.0 : t.top_memory[0].priv_mb_last;
    const bool sameAsSingle = singleFired && equalsNoCase(g.name, t.top_memory[0].name);
    if (g.priv_mb_sum_last >= 0.3 * t.commit_limit_mb && !sameAsSingle) {
      const int idx = bag.get("app_memory", g.name, g.name + " (여러 프로세스가 합쳐서 메모리를 많이 씀)");
      const double share = (singleFired && single > g.priv_mb_sum_last) ? g.priv_mb_sum_last / single : 1.0;
      std::string detail = "커밋 메모리가 " + fmt1(t.commit_pct_last) + "% 인 상태에서 이 프로그램의 프로세스 " +
                           std::to_string(g.processes) + "개가 합쳐서 " + fmt1(g.priv_mb_sum_last) + "MB(커밋 한도의 " +
                           fmt1(100.0 * g.priv_mb_sum_last / t.commit_limit_mb) + "%)를 쓰고 있습니다.";
      if (g.priv_mb_largest >= 0) {
        detail += " 가장 큰 하나는 " + fmt1(g.priv_mb_largest) + "MB 라 프로세스별 순위로는 드러나지 않습니다.";
      }
      bag.addEvidence(idx, "sensor", detail, 0.8 * share * scale, 0);
      if (g.priv_mb_sum_first >= 0 && g.priv_mb_sum_delta >= 500) {
        bag.addEvidence(idx, "sensor",
                        "마킹 직전 " + span + " 사이 이 프로그램의 합계가 " + fmt1(g.priv_mb_sum_delta) + "MB 늘었습니다.",
                        0.4 * share * scale, 0);
      }
    }
  }

  // D2. 디스크 포화 + 입출력 1위 프로세스 (디스크 신호는 수집기 2026-11-12 추가분부터 있다)
  //   (가) 구간 내내: 창 평균 80% 이상.
  //   (나) 구간의 일부: 90% 이상 바빴던 표본이 3개(약 30초) 이상이고 그 프로세스가 2회 이상 측정에 잡힘 (2026-11-14).
  //        창 평균은 마킹 직전 1분의 포화를 5분으로 나눠 묽힌다 — 11/14 office2 disk-hog 는 표본 24개 중 9개가 93~100%,
  //        응답이 최대 6.3초까지 늦어졌는데 창 평균은 44.1% 라 (가)에 걸리지 않았다. E2 를 11/13 에 고친 것과 같은 이유.
  //        아무 문제 없는 같은 PC 는 90% 이상 표본이 1개(프로그램 하나 여는 순간)였다.
  if (!t.disks.empty() && t.disks[0].samples >= 6 && !t.top_io.empty() && t.top_io[0].io_mbps_avg >= 1.0) {
    const RecentDisk& d = t.disks[0];
    const RecentProc& p = t.top_io[0];
    const bool whole = d.busy_pct_avg >= 80;
    const bool part = !whole && d.busy_ge90_samples >= 3 && p.measurements >= 2;
    if (whole || part) {
      std::string cat;
      std::string label;
      r.classifyName(p.name, p.name, "other_sw", &cat, &label);
      const int idx = bag.get(cat, p.name, label);
      std::string detail = "디스크 " + d.name + " 가 마킹 직전 " + span;
      if (whole) {
        detail += " 평균 " + fmt1(d.busy_pct_avg) + "% 바빴고(응답 평균 " + fmt1(d.latency_ms_avg) + "ms)";
      } else {
        detail += " 가운데 약 " + std::to_string(d.busy_ge90_samples * 10) + "초 동안 거의 쉬지 못했고(90% 이상 바쁨, 응답 평균 " +
                  fmt1(d.latency_ms_avg) + "ms, 최대 " + fmt1(d.latency_ms_max) + "ms)";
      }
      detail += ", 이 프로세스가 디스크 입출력을 가장 많이 썼습니다(평균 " + fmt1(p.io_mbps_avg) + "MB/s).";
      // 세기는 (가)(나) 같게 둔다 — 둘을 다르게 줄 근거(사례)가 아직 없다
      bag.addEvidence(idx, "sensor", detail, 0.6 * scale, 0);
    }
    //   (다) 2026-12-06 추가: 디스크는 포화되지 않았는데 한 프로세스가 디스크를 초당 수백 MB 씩 읽고 씀.
    //        세 방식 실험의 video1 disk-hog(12/6 07:05): 1GB 파일을 100초 동안 되풀이해 쓰고 읽은 프로그램이 잡힌 두 번의
    //        측정에서 평균 1,678MB/s 였는데, 가상 디스크가 빨라 바쁨은 창 평균 22.7%(최대 63%, 90% 이상 표본 0)라 (가)(나)에
    //        걸리지 않았다. 엔진에는 관측 근거가 하나도 없어 사전 가중치만으로 백신이 1순위(46%)였고, 그 프로그램은 후보에 없었다.
    //        같은 기록을 읽은 모델은 top_io 로 그 프로그램을 짚었다 — 엔진이 가진 값을 쓰지 않은 것이다.
    //        조건: (가)(나)가 아님 + 입출력 1위 프로세스가 2회 이상 측정에 잡혔고 잡힌 동안의 평균이 300MB/s 이상
    //              + 디스크 자체의 처리량(창 평균 또는 마킹 무렵 1분)도 300MB/s 이상.
    //        뒤 조건의 이유: 프로세스 입출력 카운터는 디스크만 세지 않는다(네트워크 · 파이프 · 이미 캐시에 있는 파일 읽기도 든다).
    //              그 입출력이 실제로 이 디스크에 닿았는지를 디스크 쪽 값으로 확인한다.
    //        300 의 근거: 개발용 195건(프로세스 행 538개)에서 이 사례 말고 잡힌 동안의 평균이 가장 큰 것은 130MB/s(검사 중인
    //              Defender), 한 번의 측정으로는 292MB/s 였다. 디스크 처리량은 창 평균 118 · 마킹 무렵 193MB/s 가 가장 컸다.
    //              300 은 그 모두의 위, 이 사례(1,678 · 338 · 904)의 아래다. 사례 1개에 맞춘 잠정값이다.
    //        세기 0.55: 순서로 정했다 — 포화((가)(나) 0.6)보다는 아래(디스크가 쉬는 시간이 있었으므로 다른 프로그램이 디스크를
    //              기다렸다는 직접 근거는 아니다), 관측이 하나도 없는 상주 프로그램(실시간 감시 0.35 + 느려짐 사전 0.15 = 0.5)보다는 위
    //              (이번 구간에서 실제로 본 것이 '켜져 있다'는 사실보다 아래일 수는 없다). 0.3 으로 두면 이 사례에서 여전히 백신이
    //              1순위다(33% 대 27%). 둘 사이의 가운데 값이고, 사례 1개로는 더 좁힐 근거가 없다.
    //              (가)(나)를 넣을 때의 판단("빠른 디스크에서는 1GB/s 를 써도 후보가 아니다")은 '디스크가 한가하면 느려짐의 원인이
    //              아니다'였다. 그 결과 관측된 것이 사전 가중치보다 아래에 놓였던 것을 고친다 (engine/docs/rules_rationale.md 9절 D2).
    if (!(whole || part) && p.measurements >= 2) {
      const double active = p.io_mbps_avg_active >= 0
                                ? p.io_mbps_avg_active
                                : (t.cpu_measurements > p.measurements ? p.io_mbps_avg * t.cpu_measurements / p.measurements
                                                                       : p.io_mbps_avg);
      const double diskMbps = std::max(d.mbps_avg, d.mbps_recent);
      if (active >= 300.0 && diskMbps >= 300.0) {
        std::string cat;
        std::string label;
        r.classifyName(p.name, p.name, "other_sw", &cat, &label);
        const int idx = bag.get(cat, p.name, label);
        std::string detail = "이 프로세스가 마킹 직전 " + span + " 가운데 측정 " + std::to_string(p.measurements) + "회(약 " +
                             std::to_string(p.measurements * 30) + "초)에 걸쳐 디스크를 평균 " + fmt1(active) +
                             "MB/s 로 읽고 썼습니다(디스크 " + d.name + " 의 처리량 " +
                             (d.mbps_recent >= d.mbps_avg ? "마킹 무렵 1분 평균 " : "구간 평균 ") + fmt1(diskMbps) + "MB/s). ";
        detail += "디스크는 포화되지 않았습니다(바쁨 평균 " + fmt1(d.busy_pct_avg) + "%";
        if (d.busy_pct_max >= 0) detail += ", 최대 " + fmt1(d.busy_pct_max) + "%";
        detail += ") — 다른 프로그램의 입출력이 이 작업 뒤로 밀렸을 수 있지만, 포화일 때보다 약한 근거입니다.";
        bag.addEvidence(idx, "sensor", detail, 0.55 * scale, 0);
      }
    }
  }
}

// E3. 응답 없음 + 그 프로그램의 프로세스 하나가 코어 하나를 계속 씀 (2026-12-03 — 잠정)
//   멈춘 프로그램은 둘 중 하나다: 무언가를 기다리며 서 있거나(CPU 를 거의 쓰지 않는다), 끝나지 않는 계산을 하고 있다
//   (스레드 하나가 코어 하나를 다 쓴다). 뒤쪽이면 원인은 그 프로그램 안에 있다 — 자체 코드, 그 안에서 도는 스크립트
//   (브라우저 탭), 그 안에 로드된 플러그인. 밖의 것(드라이버·디스크·다른 프로그램)을 기다리는 멈춤과 갈린다.
//   조건: 증상 freeze + 대상 있음 + 코어 수를 앎(host.logical_cpus, 수집기 2026-12-03~) + 대상과 이름이 같은 프로세스가
//         2회 이상 측정에 잡혔고, 창의 마지막 측정에도 있었으며(cpu_last), 마지막 값이 코어 하나의 70~130% 이고,
//         (가) 잡힌 동안의 평균도 그 범위이거나 (나) 바로 앞 측정(cpu_prev)도 그 범위다.
//   (나)를 더한 이유(12/3 오후): 평균은 멈추기 전의 조용한 측정에 묽어진다. 실험실 Firefox 탭 멈춤 2회차는 탭 프로세스가
//         멈추기 전부터 잡혀 있어 0.4 · 22.2 · 48.5 · 48.9% → 평균 30.0%(코어 하나의 60%)로 (가)에 못 미쳤다. 실제 사용에서는
//         오래 열어 둔 탭이 멈추는 쪽이 보통이라 (가)만으로는 거의 켜지지 않는다. 연달아 두 번(약 1분)이면 '계속'이라 부를 최소다.
//   본 것: Chrome 탭 멈춤(2코어) 평균 42.6%·마지막 49.3% = 코어 하나의 85~99%, Firefox 40.0%·42.7% = 80~85%.
//          대상이 지정된 멈춤 기록은 개발용에 12건이고, 나머지 10건(실험실의 '기다리는 멈춤')에서는 대상 프로세스가 CPU 목록에 아예 없었다.
//   '하나'에 맞춘 이유: 코어 여럿을 쓰던 프로그램(게임)이 다른 것을 기다리며 멈춘 경우를 이 근거로 읽지 않으려는 것.
//   코어가 많은 PC 에서는 코어 하나가 전체의 몇 %에 불과해 우연히 맞을 여지가 커진다 — 세기를 낮게 둔 이유다.
void addFromBusyHang(const Snapshot& s, const Rules& r, CandidateBag& bag) {
  bool viaAverage = false;
  double active = 0;
  const int row = busyHangRow(s, &viaAverage, &active);
  if (row < 0) return;
  const RecentProc& p = s.recent.top_cpu[row];
  const double one = 100.0 / s.logical_cpus;
  // 2026-12-04: 후보를 other_sw("의심 프로그램 종료")가 아니라 app_busy 로 둔다 — 멈춘 것은 사용자가 쓰던 프로그램이고,
  // 할 일은 그 안의 무엇이 도는지 찾는 것이다. 점수는 그대로다: 전에는 '대상 프로세스에 로드된 본체'(0.6)에 이 근거(0.5)를
  // 더했고, 지금은 본체를 여기서 직접 올리며 같은 0.6 을 준다.
  std::string hint = s.target_process;
  for (std::size_t k = 0; k < s.modules.size(); k++) {
    const ModuleInfo& m = s.modules[k];
    if (equalsNoCase(m.process, s.target_process) && signals::isTargetProgram(s, m.name)) {
      hint = m.name + " " + m.company;
      break;
    }
  }
  const int idx = busyCandidate(s.target_process, hint, p.role, r, bag);
  bag.addEvidence(idx, "coexist", "응답이 없던 프로그램 자신입니다.", 0.6, 0);
  // 얼마 동안·얼마나: (가)면 잡힌 동안 전체, (나)뿐이면 마지막 두 번의 측정만 말한다 — 본 만큼만 적는다
  const std::string span = viaAverage ? "약 " + std::to_string(p.measurements * 30) + "초, 평균 " + fmt1(active) + "%"
                                      : "마지막 두 번의 측정 약 1분, " + fmt1(p.cpu_prev) + "% · " + fmt1(p.cpu_last) + "%";
  const std::string words = roleWords(p.role);
  const std::string which = words.empty() ? "이 프로그램의 프로세스 하나가"
                                          : "이 프로그램의 " + words + " 프로세스(pid " + std::to_string(p.pid) + ")가";
  bag.addEvidence(idx, "sensor",
                  "응답이 없던 동안 " + which + " 코어 하나를 계속 쓰고 있었습니다(" + span + " — 코어 " +
                      std::to_string(s.logical_cpus) + "개 중 하나는 " + fmt1(one) +
                      "%). 다른 것을 기다리며 멈춘 것이 아니라 끝나지 않는 작업을 하고 있었다는 뜻이라, 원인이 이 프로그램 안"
                      "(자체 코드·그 안에서 도는 스크립트·플러그인)에 있을 가능성이 높습니다.",
                  0.5, 0);
}

// E4. 느려짐 + 프로그램 안의 프로세스 하나가 코어 하나 이상을 계속 씀 (2026-12-04 — 잠정)
//   E2 는 PC 전체의 50% 이상을 쓴 프로세스만 보고(코어가 많을수록 걸리지 않는다: 8코어에서 코어 하나는 12.5%),
//   사용자가 지목한 프로그램은 건너뛴다. 그래서 "쓰던 프로그램 안의 무엇이 계속 돈다"는 가장 흔한 느려짐이 빠져 있었다.
//   조건은 busySlowRow. 종류 표시(role)는 수집기 12/4 판부터 온다 — 그 전 기록은 지목한 프로그램일 때만 걸린다.
//   세기: 지목한 프로그램이면 0.6(E3 의 본체 0.6 과 같은 눈금) + 아래 근거. 근거는 PC 전체에서 차지한 몫으로 정한다:
//         전체의 절반(2코어에서 코어 하나)이면 0.75, 8분의 1(8코어에서 코어 하나)이면 0.375, 그 사이는 비례.
//         코어가 많은 PC 에서 코어 하나는 PC 전체를 느리게 하지 못한다 — 그 프로그램만 느리다. 지목이 없으면 낮게 둔다.
//   본 것(12/4 실험실, 2코어): 확장 프로그램 프로세스 15.3 · 44.1 · 47.9 · 46.1% — 마지막 두 번이 코어 하나의 92~96%.
void addFromBusySlow(const Snapshot& s, const Rules& r, CandidateBag& bag) {
  const ResourceRecent& t = s.recent;
  if (s.symptom != Symptom::Slow || !t.available || s.logical_cpus <= 0) return;
  const double one = 100.0 / s.logical_cpus;
  for (std::size_t i = 0; i < t.top_cpu.size(); i++) {
    const RecentProc& p = t.top_cpu[i];
    if (!busySlowRow(s, p)) continue;
    const bool named = sameProgram(p.name, s.target_process);
    const std::string subject = named ? s.target_process : p.name;
    const int idx = busyCandidate(subject, subject, p.role, r, bag);
    if (named) {
      bag.addEvidence(idx, "coexist", "느려졌다고 지목한 프로그램 자신입니다.", 0.6, 0);
    } else if (inFrontAtMark(s, p.name)) {
      // 지목(0.6)보다 낮게: 앞에 있었다는 것은 사용자가 그렇게 말한 것과 같지 않다
      bag.addEvidence(idx, "coexist",
                      "프로그램을 지목하지는 않았지만, 표시한 순간 화면 맨 앞에 있던 프로그램입니다(표시 전 약 " +
                          std::to_string(s.foreground_sec) + "초 동안 계속 앞에 있었습니다) — 그때 쓰고 있던 프로그램으로 봅니다.",
                      0.4, 0);
    }
    const std::string words = roleWords(p.role);
    std::string detail = "이 프로그램의 ";
    detail += words.empty() ? "프로세스 하나" : words + " 프로세스";
    detail += "(pid " + std::to_string(p.pid);
    if (p.started_sec_before_mark >= 0) detail += ", 마킹 " + std::to_string(p.started_sec_before_mark) + "초 전에 켜짐";
    detail += ")가 마킹 무렵 연달아 두 번의 측정(약 1분) 동안 코어 " + fmt1(p.cpu_last / one) + "개 분량을 계속 썼습니다(" +
              fmt1(p.cpu_prev) + "% · " + fmt1(p.cpu_last) + "% — 이 PC 는 코어 " + std::to_string(s.logical_cpus) +
              "개라 하나가 " + fmt1(one) + "%).";
    if (words == "확장 프로그램") {
      detail += " 열어 둔 페이지가 아니라 브라우저에 설치된 확장 프로그램이 돌리는 작업입니다.";
    } else if (words == "탭(페이지)") {
      detail += " 열어 둔 페이지 하나의 스크립트가 끝나지 않고 도는 모습입니다.";
    }
    const double share = std::min(1.0, (p.cpu_last / 100.0) / 0.5);
    bag.addEvidence(idx, "sensor", detail, 0.25 + 0.5 * share, 0);
  }
}

// ── H1. 응답 없는 창의 대기 사슬 (2026-12-04) ─────────────────────────────────────────────────────
// 멈춘 프로그램이 '계산하다' 멈춘 것은 E3 가 CPU 기록으로 잡는다. '기다리며' 선 것은 CPU·메모리·디스크 어디에도 흔적이 없어
// 12/3 까지는 "멈춘 프로그램 자신"이라는 정황뿐이었다(weak_evidence 참). 수집기가 멈춘 창의 스레드에 대해 Windows 의
// 대기 사슬을 읽어 두면(hang_waits) 그 스레드가 무엇을 기다렸는지가 기록으로 남는다:
//   (가) 사슬의 끝이 '다른 프로그램'의 스레드 → 원인 후보는 그 상대다(wait_other). 멈춘 프로그램은 피해자다.
//        근거는 직접 근거("fault")로 센다: 이번 멈춤에서 창 스레드가 서 있던 자리를 기록이 짚은 것이다.
//   (나) 사슬이 같은 프로그램 안에서 끝남(다른 스레드가 쥔 잠금) → 프로그램 자체. 고리(교착)면 직접 근거, 아니면 관측 근거.
//   (다) 칸이 하나뿐 → 무엇을 기다렸는지 Windows 가 알려 주지 않았다. 아무것도 주장하지 않는다.
// 어느 창을 보는가: 지목한 프로그램의 창. 지목이 없는 멈춤이면 마킹에 가장 가까운 창(수집기가 그 순서로 준다).
// 멈춤이 아닌 증상에서는 지목한 프로그램의 창이 10초 이상 응답이 없었을 때만 본다(잠깐 굳는 창은 흔하다).
// 본 것(12/4, 이 PC 에서 FaultLab 의 hang-wait 세 종류): 메시지·잠금·프로세스 대기 모두 상대의 PID(잠금·메시지는 스레드까지)가
// 실제와 일치. .NET 의 WaitOne·WaitForExit 는 (다)가 된다. 세기 0.85 / 0.7 은 잠정 — 실험실 사례로 다시 본다.
int hungRowFor(const Snapshot& s) {
  for (std::size_t i = 0; i < s.hang_waits.size(); i++) {
    const HungWindow& w = s.hang_waits[i];
    if (w.last_seen_sec_before_mark > 90) continue;  // 마킹보다 한참 전에 끝난 멈춤은 이번 일이 아니다
    if (!s.target_process.empty()) {
      if (!sameProgram(w.process, s.target_process)) continue;
      if (s.symptom != Symptom::Freeze && w.hung_sec < 10) continue;
      return static_cast<int>(i);
    }
    if (s.symptom == Symptom::Freeze) return static_cast<int>(i);
  }
  return -1;
}

// 사슬에서 '멈춘 프로그램이 아닌' 프로세스의 스레드 가운데 맨 뒤의 것(맨 끝에서 막고 있는 쪽). 없으면 -1.
int waitPartnerNode(const HungWindow& w) {
  if (!w.has_chain) return -1;
  for (int k = static_cast<int>(w.chain.size()) - 1; k >= 1; k--) {
    const WaitNode& n = w.chain[k];
    if (n.kind == "thread" && !n.process.empty() && !equalsNoCase(n.process, w.process)) return k;
  }
  return -1;
}

// 끝내면 Windows 가 멈추거나 로그아웃되는 프로세스 — 상대가 이것이면 '끝내 보기'를 권하지 않는다.
bool isCriticalSystemProcess(const std::string& name) {
  const char* list[] = {"system", "csrss", "wininit", "winlogon", "lsass", "services", "smss", "svchost", "dwm", "registry",
                        "fontdrvhost", "memory compression"};
  for (std::size_t i = 0; i < sizeof(list) / sizeof(list[0]); i++) {
    if (equalsNoCase(name, list[i])) return true;
  }
  return false;
}

// 대기의 종류를 사람이 읽는 말로: "<상대> 의 ... 기다리고 있었습니다"의 가운데 부분
std::string waitWords(const WaitNode& link, const std::string& partner) {
  if (link.kind == "process-wait") return partner + " 프로세스가 끝나기를";
  if (link.kind == "thread-wait") return partner + " 의 스레드가 끝나기를";
  if (link.kind == "send-message") return partner + " 의 창에 보낸 메시지의 답을";
  if (link.kind == "mutex" || link.kind == "critical-section") {
    return partner + " 가 쥐고 있는 잠금" + (link.object.empty() ? "" : "(" + link.object + ")") + "이 풀리기를";
  }
  if (link.kind == "alpc" || link.kind == "com" || link.kind == "com-activation") return partner + " 에 보낸 호출의 답을";
  if (link.kind == "socket-io" || link.kind == "smb-io") return partner + " 쪽의 네트워크 응답을";
  return partner + " 을(를)";
}

bool hasWaitPartner(const Snapshot& s) {
  const int row = hungRowFor(s);
  return row >= 0 && waitPartnerNode(s.hang_waits[row]) >= 0;
}

// ── H3. Windows 의 응답 없음 보고서가 적은 '기다리던 상대' (2026-12-04) ──────────────────────────────────────────────
// 응답 없는 창이 닫히면 Windows 는 응답 없음 보고서(WER 1001)를 남긴다. 그 프로그램이 다른 프로세스를 기다리다 멈췄다고 Windows 가
// 본 경우 보고서 유형이 AppHangXProcB1 이고 문제 서명 여섯째 칸에 그 상대의 실행 파일 이름이 온다 — 수집기가 events[].waiting_on 으로 넘긴다.
// H1(수집기가 직접 읽은 대기 사슬)과 같은 사실을 Windows 가 따로 적은 것이다. 창 감시가 꺼져 있던 기록(참가자용 수집기)이나
// 사슬을 한 번도 읽기 전에 닫힌 창에서도 남는다는 점이 다르다.
// 본 것(12/4 실험실의 응답 없음 보고 19건): AppHangXProcB1 5건(메시지 답·잠금·프로세스 종료 대기 / 게스트 3대)은 다섯 번 모두 실제로
//   기다리게 한 프로그램을 적었고, 혼자 멈춘 14건(AppHangB1)은 이 칸이 비어 있었다.
// 세기 0.8: H1 의 '두 번 이상 읽은 사슬'(0.85)보다 한 칸 낮다 — 보고서는 창이 닫히는 순간 한 번의 판정이다. 같은 상대를 H1 도 짚으면
//   큰 쪽이 남는다(직접 근거는 최댓값이라 겹쳐 세지 않는다).
// 어느 보고서를 보는가: 지목한 프로그램의 것. 지목이 없으면 멈춤 증상일 때만(그 구간에 멈춘 프로그램이 곧 사용자가 본 것이다).
void addFromHangReport(const Snapshot& s, const Rules& r, CandidateBag& bag) {
  for (std::size_t i = 0; i < s.events.size(); i++) {
    const EventItem& e = s.events[i];
    if (e.waiting_on.empty() || e.subject.empty()) continue;
    if (exeStem(e.waiting_on) == exeStem(e.subject)) continue;
    if (!s.target_process.empty()) {
      if (exeStem(e.subject) != exeStem(s.target_process)) continue;
    } else if (s.symptom != Symptom::Freeze) {
      continue;
    }
    // 지목이 없는 멈춤이고 창 기록(H1)도 없으면: 무엇이 멈췄는지를 이 보고서가 알려 준다(정황)
    if (s.target_process.empty() && hungRowFor(s) < 0) {
      const int self = targetCandidate(e.subject, r, bag);
      bag.addEvidence(self, "coexist", "마킹 무렵 Windows 가 이 프로그램의 응답 없음을 보고했습니다.", 0.6, 0);
    }
    // 후보 이름은 H1 과 같은 꼴(확장자 없는 프로세스 이름)로 맞춘다 — 같은 상대면 한 후보로 모인다
    std::string exe = e.waiting_on;
    if (exe.size() > 4 && equalsNoCase(exe.substr(exe.size() - 4), ".exe")) exe = exe.substr(0, exe.size() - 4);
    std::string cat;
    std::string label;
    r.classifyName(exe, exe, "wait_other", &cat, &label);
    if (cat == "wait_other") label = exe + " (멈춘 프로그램이 기다리던 상대)";
    const int idx = bag.get(cat, exe, label);
    std::string detail = e.subject + " 이(가) 응답 없음으로 닫힐 때 Windows 가 남긴 보고서에 '기다리던 상대'로 " + e.waiting_on +
                         " 이(가) 적혀 있습니다(보고서 유형: 다른 프로세스를 기다리다 멈춤). 스스로 멈춘 것이 아니라 " + exe +
                         " 의 답이나 잠금을 기다리며 서 있었다는 Windows 의 판정입니다.";
    if (isCriticalSystemProcess(exe)) {
      detail += " 상대는 Windows 의 핵심 프로세스라 끝내면 안 됩니다 — 다시 시작(재부팅)한 뒤 같은 작업에서 또 멈추는지 보세요.";
    } else {
      detail += " 같은 멈춤이 다시 오면, 멈춘 프로그램을 강제로 끄기 전에 상대를 먼저 끝내면 하던 작업을 잃지 않고 풀릴 수 있습니다.";
    }
    bag.addEvidence(idx, "fault", detail, 0.8, 0);
    return;  // 한 사건에 보고서는 하나다
  }
}

void addFromHangWaits(const Snapshot& s, const Rules& r, CandidateBag& bag) {
  const int row = hungRowFor(s);
  if (row < 0) return;
  const HungWindow& w = s.hang_waits[row];
  const std::string hung = s.target_process.empty() ? w.process : s.target_process;
  const std::string span = "응답이 없던 " + std::to_string(w.hung_sec) + "초 동안 " + std::to_string(w.observations) + "번 읽었고" +
                           (w.chains_seen > 1 ? " 사슬이 " + std::to_string(w.chains_seen) + "가지로 바뀌었습니다(아래는 마지막 것)."
                                              : " 매번 같았습니다.");

  // 지목이 없는 멈춤: 무엇이 멈췄는지는 기록이 안다. '무엇이 멈췄나'일 뿐 '왜'가 아니므로 정황(coexist)으로 센다.
  if (s.target_process.empty()) {
    const int self = targetCandidate(w.process, r, bag);
    bag.addEvidence(self, "coexist",
                    "마킹 무렵 이 프로그램의 창이 " + std::to_string(w.hung_sec) + "초 동안 응답이 없었습니다(Windows 의 판정).",
                    0.6, 0);
  }

  const int k = waitPartnerNode(w);
  if (k >= 0) {
    // (가) 다른 프로그램을 기다렸다
    const WaitNode& partner = w.chain[k];
    const WaitNode& link = w.chain[k - 1];
    std::string cat;
    std::string label;
    r.classifyName(partner.process, partner.process, "wait_other", &cat, &label);
    if (cat == "wait_other") label = partner.process + " (멈춘 프로그램이 기다리던 상대)";
    const int idx = bag.get(cat, partner.process, label);
    std::string detail = hung + " 의 창 스레드는 " + waitWords(link, partner.process + "(pid " + std::to_string(partner.pid) + ")") +
                         " 기다리며 서 있었습니다 — Windows 의 대기 사슬 기록입니다. " + span;
    if (partner.status == "blocked") {
      detail += " 그동안 상대 스레드도 무언가를 기다리며 서 있었습니다.";
    } else if (partner.status == "running") {
      detail += " 그동안 상대 스레드는 일을 하고 있었습니다(바쁨).";
    }
    for (std::size_t i = 0; i < s.hang_waits.size(); i++) {
      if (static_cast<int>(i) != row && equalsNoCase(s.hang_waits[i].process, partner.process)) {
        detail += " " + partner.process + " 의 창도 그때 " + std::to_string(s.hang_waits[i].hung_sec) + "초 동안 응답이 없었습니다.";
        break;
      }
    }
    if (w.cycle) detail += " 서로가 서로를 기다리는 고리(교착)였습니다.";
    if (isCriticalSystemProcess(partner.process)) {
      detail += " 상대는 Windows 의 핵심 프로세스라 끝내면 안 됩니다 — 다시 시작(재부팅)한 뒤 같은 작업에서 또 멈추는지 보세요.";
    } else {
      detail += " 멈춘 프로그램을 강제로 끄기 전에 상대를 먼저 끝내면, 하던 작업을 잃지 않고 풀릴 수 있습니다.";
    }
    bag.addEvidence(idx, "fault", detail, w.observations >= 2 ? 0.85 : 0.7, 0);
    return;
  }

  if (!w.has_chain || w.chain.size() < 2) {
    // (다) 사슬에 대기 대상이 없다(칸 하나) 또는 사슬을 읽지 못했다 → 창 스레드의 상태를 본다 (규칙 H2, 2026-12-04).
    //   대기 사슬은 잠금·보낸 메시지·프로세스 대기만 따라간다. 스스로 잠든 것과 계산 중인 것은 사슬로는 가릴 수 없지만
    //   스레드의 상태로는 갈린다 — 둘 다 "다른 프로그램을 기다린 것이 아니라 이 프로그램의 코드가 한 일"이다.
    //   그 밖의 대기 이유(UserRequest 등)는 무엇을 기다렸는지 말해 주지 않으므로 주장하지 않는다(정황으로만 적는다).
    if (w.thread_samples <= 0) return;
    const int self = targetCandidate(hung, r, bag);
    const std::string read = "응답이 없던 " + std::to_string(w.hung_sec) + "초 동안 창 스레드의 상태를 " + std::to_string(w.thread_samples) + "번 읽었습니다.";
    if (w.thread_sleeping * 2 > w.thread_samples) {
      bag.addEvidence(self, "event",
                      "창 스레드는 스스로 잠들어 있었습니다(시간 지연 호출, " + std::to_string(w.thread_sleeping) + "번) — " + read +
                          " 다른 프로그램의 답·잠금·파일을 기다린 것이 아니라, 이 프로그램의 코드가 창을 그리는 스레드에서 기다리는 동작을 "
                          "한 것입니다. 프로그램 자체의 결함입니다.",
                      0.6, 0);
    } else if (w.thread_running * 2 > w.thread_samples) {
      bag.addEvidence(self, "event",
                      "창 스레드는 기다리지 않고 계속 실행 중이었습니다(" + std::to_string(w.thread_running) + "번) — " + read +
                          " 무엇을 기다리다 멈춘 것이 아니라, 이 프로그램이 창을 그리는 스레드에서 긴 계산이나 끝나지 않는 반복을 "
                          "하고 있었습니다.",
                      0.6, 0);
    } else if (w.has_chain && !w.thread_other.empty()) {
      bag.addEvidence(self, "coexist",
                      "창 스레드는 무언가를 기다리며 서 있었습니다(대기 이유 " + w.thread_other + "). " + read +
                          " Windows 가 따라갈 수 있는 대기(다른 프로그램의 창에 보낸 메시지·잠금·프로세스 종료)에는 걸려 있지 않았습니다 — "
                          "남는 것은 이 프로그램 안의 대기나 파일·네트워크 응답 대기입니다.",
                      0.3, 0);
    }
    return;
  }

  // (나) 같은 프로그램 안의 잠금
  const int self = targetCandidate(hung, r, bag);
  std::string lock;
  for (std::size_t i = 1; i < w.chain.size(); i++) {
    if (w.chain[i].kind != "thread") {
      lock = w.chain[i].kind + (w.chain[i].object.empty() ? "" : " " + w.chain[i].object);
      break;
    }
  }
  if (w.cycle) {
    bag.addEvidence(self, "fault",
                    "창 스레드와 같은 프로그램의 다른 스레드가 서로가 쥔 잠금을 기다리는 고리(교착)였습니다(" + lock +
                        ") — Windows 의 대기 사슬 기록입니다. " + span + " 기다려도 풀리지 않는 상태이고, 프로그램 자체의 결함입니다.",
                    0.8, 0);
  } else {
    bag.addEvidence(self, "event",
                    "창 스레드는 같은 프로그램의 다른 스레드가 쥔 잠금(" + lock + ")이 풀리기를 기다리며 서 있었습니다 — Windows 의 "
                    "대기 사슬 기록입니다. " + span + " 다른 프로그램이 끼어든 것이 아니라 이 프로그램 안의 작업이 끝나지 않은 것입니다.",
                    0.5, 0);
  }
}

// 조건(pred)에 맞는 이벤트 수. firstTime 이 있으면 처음 나온 이벤트 시각을 적어 준다.
int countEvents(const Snapshot& s, bool (*pred)(const EventItem&), long long* firstTime) {
  int n = 0;
  for (std::size_t i = 0; i < s.events.size(); i++) {
    if (!pred(s.events[i])) continue;
    if (n == 0 && firstTime) *firstTime = s.events[i].time;
    n++;
  }
  return n;
}

// [설명] 하드웨어 후보 5종(냉각·전원·연결·저장장치·메모리)
//   카테고리마다 후보를 하나씩 두고, 스냅샷에 그 부품을 가리키는 신호가 있을 때만 공존 근거를 붙인다.
//   신호가 없으면 근거 없이 사전 가중치(priors)만 남아 확률이 낮게 나온다.
//   근거 값(0.4~0.95)은 '얼마나 그 부품을 직접 가리키는가' 순서다. 예) 메모리 WHEA 0.9 > 매번 다른 오류 모듈 0.4
// 수집기의 종료 기록(process_exits)으로 후보를 만든다 (2026-11-15).
//   사용자가 지목한 프로그램이 0 이 아닌 코드로 끝났는데 Windows 크래시 기록(오류 모듈)이 없는 경우만 다룬다:
//   프로그램이 자체 처리기로 예외를 잡고 스스로 끝낸 것이라 이벤트 로그만 보면 아무 일도 없었다
//   (2026-11-14~15 실험실 Blender 5.1.0: 종료 코드 11, Windows 이벤트 없음 3/3 — 이 규칙 전에는 후보에 Blender 가 없었다).
//   - 오류 모듈이 기록된 크래시는 그쪽(addFromCrashModules)이 더 구체적이다. 여기서 프로그램 본체를 또 올리면
//     플러그인 DLL 이 원인인 사례에서 본체가 DLL 과 경쟁하게 된다.
//   - 지목되지 않은 프로그램의 0 아닌 종료는 근거로 쓰지 않는다. 평소에도 덤프 창마다 중앙값 12건이 있다
//     (개발용 덤프 124개: 대부분 backgroundTaskHost.exe 의 1).
// 종료 코드가 무엇을 뜻하는지 한 마디 (2026-12-03). 모르는 코드는 "" — 지어내지 않는다.
//   0xC…, 0x8… : Windows SDK 10.0.26100 의 ntstatus.h 에 적힌 이름을 옮긴 것.
//   0xE0000008 : Windows 의 코드가 아니라 Chromium 이 메모리 부족으로 프로세스를 끝낼 때 쓰는 코드다. 실험실에서
//                Chrome 과 Edge 의 탭이 "Out of Memory" 화면을 낼 때 그 탭 프로세스가 이 코드로 끝나는 것을 쟀다
//                (2026-12-03, docs/web-programs-study.md). 같은 엔진을 쓰는 다른 프로그램(Whale, Electron 앱)은 재지 않았다
//                — 그래서 근거 글에는 확인한 두 브라우저만 적는다.
std::string exitCodeMeaning(unsigned int code) {
  switch (code) {
    case 0xC0000005u: return "접근 위반 — 쓰면 안 되는 메모리를 건드림";
    case 0xC0000409u: return "스택 버퍼 넘침 감지 또는 프로그램이 스스로 즉시 종료(fail fast)";
    case 0xC000001Du: return "잘못된 명령 실행";
    case 0xC0000094u: return "0 으로 나눔";
    case 0xC00000FDu: return "스택 넘침";
    case 0xC0000374u: return "힙 손상";
    case 0xC000041Du: return "창 메시지 처리 중 처리되지 않은 예외";
    case 0xC0000006u: return "파일에서 메모리로 읽어 오다 실패(디스크·네트워크 드라이브)";
    case 0xC0000017u: return "메모리 할당 실패";
    case 0xC000012Du: return "커밋 한도 초과 — 시스템 메모리 부족";
    case 0xC0000135u: return "필요한 DLL 을 찾지 못함";
    case 0xC0000142u: return "DLL 초기화 실패";
    case 0xC0000428u: return "파일의 서명·무결성 검사 실패";
    case 0x80000003u: return "중단점 — 프로그램이 스스로 멈춤 지점을 밟음";
    case 0xE0000008u: return "Chromium 계열 브라우저(Chrome·Edge 에서 확인)가 메모리 부족(Out of Memory)으로 프로세스를 끝낼 때 쓰는 코드";
    default: return "";
  }
}

void addFromProcessExits(const Snapshot& s, const Rules& r, CandidateBag& bag) {
  if (s.target_process.empty() || s.process_exits.empty()) return;
  if (s.symptom != Symptom::AppCrash && s.symptom != Symptom::LaunchFail && s.symptom != Symptom::Unknown) return;
  if (signals::targetHasCrashRecord(s)) return;

  for (std::size_t i = 0; i < s.process_exits.size(); i++) {
    const ProcessExit& e = s.process_exits[i];
    if (!e.is_target || e.code == 0) continue;
    if (e.sec_before_mark > 120) continue;  // 마킹 2분보다 전에 끝난 것은 이번 일로 묶지 않는다

    char hex[16];
    std::snprintf(hex, sizeof(hex), "0x%08X", e.code);
    // 0xC0000000 이상 = Windows 가 '오류' 등급으로 매긴 상태 코드(접근 위반 0xC0000005 등): 처리되지 않은 예외로 끝났다
    const bool exception = e.code >= 0xC0000000u;
    const std::string meaning = exitCodeMeaning(e.code);
    const bool chromiumOom = (e.code == 0xE0000008u);
    std::string detail = "Windows 크래시 기록 없이 종료 코드 " + std::string(hex);
    if (chromiumOom) {
      detail += "(" + meaning + ")";
    } else if (exception) {
      detail += meaning.empty() ? "(Windows 예외 코드)" : "(Windows 예외 코드: " + meaning + ")";
    } else if (!meaning.empty()) {
      detail += "(" + meaning + ")";
    } else if (e.code < 256) {
      detail += "(" + std::to_string(e.code) + ")";
    }
    detail += "로 끝났습니다";
    if (e.lived_sec >= 0) {
      detail += " — 켜진 지 " + std::to_string(static_cast<int>(e.lived_sec + 0.5)) + "초 만입니다";
    }
    detail += ".";
    if (chromiumOom && s.recent.available) {
      // 같은 이름의 프로세스 가운데 창 안에서 가장 크게 잡힌 것(끝난 탭 프로세스일 가능성이 높다)을 함께 적는다
      double biggest = -1;
      const std::vector<RecentProc>* lists[] = {&s.recent.top_cpu, &s.recent.top_memory, &s.recent.top_memory_growth};
      for (std::size_t li = 0; li < 3; li++) {
        for (std::size_t k = 0; k < lists[li]->size(); k++) {
          const RecentProc& p = (*lists[li])[k];
          if (sameSubject(p.name, e.name) && p.priv_mb_last > biggest) biggest = p.priv_mb_last;
        }
      }
      if (biggest >= 1000) {
        detail += " 같은 구간에 이 프로그램의 프로세스 하나가 메모리 " + fmt1(biggest / 1024.0) + "GB 를 쓰고 있었습니다.";
      }
    }

    // 스스로 끝난 것이므로 '프로그램 자체의 문제' 후보에 단다 (이름이 파일 이름이 아니면 예전처럼 other_sw)
    int idx = -1;
    if (signals::looksLikeModuleName(e.name)) {
      idx = targetCandidate(e.name, r, bag);
    } else {
      std::string cat;
      std::string label;
      r.classifyName(e.name, e.name, "other_sw", &cat, &label);
      idx = bag.get(cat, e.name, label);
    }
    bag.addEvidence(idx, "fault", detail, exception ? 0.9 : 0.7, 0);
  }
}

void addHardwareCandidates(const Snapshot& s, CandidateBag& bag) {
  const bool sensorsOk = s.available.sensors;
  const double cpu = signals::maxCpuTemp(s);
  const double gpu = signals::maxGpuTemp(s);

  // 온도
  {
    const int idx = bag.get("thermal", "thermal", hardwareLabel("thermal"));
    if (sensorsOk && signals::throttlingSeen(s)) {
      bag.addEvidence(idx, "sensor", "스로틀링(온도·전력 제한) 구간이 관측되었습니다.", 0.9, 0);
    }
    if (sensorsOk && (cpu >= 90 || gpu >= 84)) {
      bag.addEvidence(idx, "sensor",
                      "최고 온도 CPU " + std::to_string(static_cast<int>(cpu)) + "℃ / GPU " +
                          std::to_string(static_cast<int>(gpu)) + "℃.",
                      0.6, 0);
    }
    long long when = 0;
    if (sensorsOk && signals::clockDropMatchesFrameDrop(s, &when)) {
      bag.addEvidence(idx, "sensor", "프레임 저하와 클럭 하락 시각이 일치합니다.", 0.95, when);
    }
    if (!sensorsOk) {
      bag.addEvidence(idx, "sensor", "센서 값을 읽을 수 없어 온도는 확인 불가입니다.", 0.0, 0);
    }
  }
  // 전원: 블루스크린 뒤 재부팅이 아닌 '진짜' 갑작스러운 전원 끊김만 센다.
  {
    const int idx = bag.get("power", "power", hardwareLabel("power"));
    int losses = 0;
    long long first = 0;
    for (std::size_t i = 0; i < s.events.size(); i++) {
      if (!signals::isPowerLossEvent(s, s.events[i])) continue;
      if (losses == 0) first = s.events[i].time;
      losses++;
    }
    if (losses > 0) {
      bag.addEvidence(idx, "event",
                      "블루스크린 없이 갑자기 꺼진 기록(Kernel-Power 41)이 " + std::to_string(losses) +
                          "번 있습니다.",
                      losses >= 2 ? 0.95 : 0.85, first);
    }
    for (std::size_t i = 0; i < s.sensors.size(); i++) {
      if (equalsNoCase(s.sensors[i].gpu_power_limit_reason, "power")) {
        bag.addEvidence(idx, "sensor", "GPU가 전력 제한에 걸린 구간이 있습니다.", 0.6, s.sensors[i].time);
        break;
      }
    }
  }
  // 연결·장착: 장치 연결 해제, PCIe 버스 WHEA 오류
  {
    const int idx = bag.get("connection", "connection", hardwareLabel("connection"));
    long long first = 0;
    const int n = countEvents(s, signals::isDisconnectEvent, &first);
    if (n > 0) {
      bag.addEvidence(idx, "event", "장치 연결 해제·재연결이 " + std::to_string(n) + "번 기록되었습니다.",
                      0.8, first);
    }
    for (std::size_t i = 0; i < s.events.size(); i++) {
      if (signals::wheaComponent(s.events[i]) == "pcie") {
        bag.addEvidence(idx, "event", "PCIe 버스 WHEA 오류가 기록되었습니다(그래픽카드 장착·라이저 케이블 의심).",
                        0.6, s.events[i].time);
        break;
      }
    }
  }
  // 저장장치: SMART 경고, 디스크 I/O 오류
  {
    const int idx = bag.get("storage", "storage", hardwareLabel("storage"));
    for (std::size_t i = 0; i < s.disks.size(); i++) {
      const DiskHealth& d = s.disks[i];
      if (!signals::diskHasWarning(d)) continue;
      bag.addEvidence(idx, "sensor",
                      "SMART 경고: " + d.name + " (재할당 " + std::to_string(d.reallocated_sectors) +
                          ", 대기 " + std::to_string(d.pending_sectors) + ", 복구 불가 " +
                          std::to_string(d.uncorrectable) + ").",
                      0.9, 0);
    }
    long long first = 0;
    const int n = countEvents(s, signals::isDiskEvent, &first);
    if (n > 0) {
      bag.addEvidence(idx, "event", "저장장치 I/O 오류가 " + std::to_string(n) + "번 기록되었습니다.",
                      n >= 3 ? 0.9 : 0.8, first);
    }
  }
  // 메모리: 메모리 WHEA, 하드웨어 버그체크, 여러 프로그램에서 오류 모듈이 매번 다름
  {
    const int idx = bag.get("memory", "memory", hardwareLabel("memory"));
    long long first = 0;
    const int memWhea = countEvents(s, signals::isMemoryEvent, &first);
    if (memWhea > 0) {
      bag.addEvidence(idx, "event", "메모리 영역 WHEA 오류가 " + std::to_string(memWhea) + "번 기록되었습니다.",
                      0.9, first);
    } else {
      for (std::size_t i = 0; i < s.events.size(); i++) {
        const std::string comp = signals::wheaComponent(s.events[i]);
        if (signals::isWheaEvent(s.events[i]) && comp != "pcie") {
          bag.addEvidence(idx, "event", "부품을 특정하지 못한 WHEA 하드웨어 오류가 기록되었습니다.", 0.5,
                          s.events[i].time);
          break;
        }
      }
    }
    for (std::size_t i = 0; i < s.minidumps.size(); i++) {
      if (signals::isKernelDump(s.minidumps[i]) && signals::isHardwareBugcheck(s.minidumps[i].bugcheck)) {
        bag.addEvidence(idx, "event", "하드웨어 오류 블루스크린(" + s.minidumps[i].bugcheck + ")이 있습니다.",
                        0.6, s.minidumps[i].time);
        break;
      }
    }
    const std::vector<std::string> faulting = signals::distinctFaultingModules(s);
    if (faulting.size() >= 3 && s.scope != SymptomScope::SingleApp) {
      bag.addEvidence(idx, "event",
                      "여러 프로그램에서 오류 모듈이 매번 다릅니다(" + std::to_string(faulting.size()) + "종).",
                      0.4, 0);
    }
  }
}

// 드라이버 관련 이벤트를 해당 드라이버 후보에 붙인다 (디스플레이 복구, 네트워크 링크 끊김).
void addDriverEventEvidence(const Snapshot& s, const Rules& r, CandidateBag& bag) {
  long long firstDisplay = 0;
  const int display = countEvents(s, signals::isDisplayEvent, &firstDisplay);
  long long firstLink = 0;
  const int link = countEvents(s, signals::isNetworkLinkEvent, &firstLink);
  if (display == 0 && link == 0) return;
  for (std::size_t i = 0; i < s.drivers.size(); i++) {
    const DriverInfo& d = s.drivers[i];
    const bool isDisplay = containsNoCase(d.type, "display");
    const bool isNet = containsNoCase(d.type, "network");
    if (!(isDisplay && display > 0) && !(isNet && link > 0)) continue;
    std::string cat;
    std::string label;
    r.classifyName(d.name + " " + d.display + " " + d.company, d.display.empty() ? d.name : d.display,
                   isDisplay ? "gpu_driver" : "network_driver", &cat, &label);
    const int idx = bag.get(cat, d.name, label);
    if (isDisplay) {
      bag.addEvidence(idx, "event",
                      "디스플레이 드라이버 응답 중지·복구(4101)가 " + std::to_string(display) + "번 있습니다.",
                      display >= 2 ? 0.7 : 0.5, firstDisplay);
    } else {
      bag.addEvidence(idx, "event", "네트워크 링크 끊김이 " + std::to_string(link) + "번 있습니다.",
                      link >= 2 ? 0.6 : 0.4, firstLink);
    }
  }
}

bool candidateGreater(const Candidate& a, const Candidate& b) {
  if (a.score != b.score) return a.score > b.score;
  return a.id < b.id;
}

}  // namespace

bool hungWindowRecorded(const Snapshot& s) { return hungRowFor(s) >= 0; }

int findCandidate(const std::vector<Candidate>& list, const std::string& id) {
  for (std::size_t i = 0; i < list.size(); i++) {
    if (list[i].id == id) return static_cast<int>(i);
  }
  return -1;
}

json::Value Candidate::toJson(int tzOffsetMinutes) const {
  json::Value o = json::Value::makeObject();
  o.set("id", json::Value(id));
  o.set("label", json::Value(label));
  o.set("subject", json::Value(subject));
  o.set("product", json::Value(product));
  o.set("category", json::Value(category));
  o.set("layer", json::Value(toString(layer)));
  o.set("in_focus", json::Value(in_focus));
  o.set("stage", json::Value(stage));
  o.set("score", json::Value(score));
  o.set("probability", json::Value(probability));
  o.set("confidence", json::Value(confidence));
  json::Value parts = json::Value::makeObject();
  parts.set("prior", json::Value(s_prior));
  parts.set("time_correlation", json::Value(s_time));
  parts.set("coexistence", json::Value(s_coexist));
  parts.set("case_db", json::Value(s_case));
  parts.set("direct", json::Value(s_direct));
  parts.set("layer_gate", json::Value(layer_gate));
  parts.set("locality_gate", json::Value(locality_gate));
  o.set("observed", json::Value(observed));
  o.set("score_parts", parts);
  o.set("evidence", evidenceListToJson(evidence, tzOffsetMinutes));
  return o;
}

std::vector<Candidate> buildCandidates(const Snapshot& s, const Rules& r,
                                       const LayerResult& layer) {
  CandidateBag bag(r);
  addTargetItself(s, r, bag);
  addFromModules(s, r, bag);
  addFromDrivers(s, r, bag);
  addFromDeviceFilters(s, r, bag);
  addFromSecurity(s, r, bag);
  addFromChanges(s, r, bag);
  addFromCrashModules(s, r, bag);
  addFromProcessExits(s, r, bag);
  addDriverEventEvidence(s, r, bag);
  addHardwareCandidates(s, bag);
  addFromResourceTrends(s, r, bag);
  addFromResourceRecent(s, r, bag);
  addFromBusyHang(s, r, bag);
  addFromBusySlow(s, r, bag);
  addFromHangWaits(s, r, bag);
  addFromHangReport(s, r, bag);

  const std::string symptom = toString(s.symptom);
  const double availability = availabilityFactor(s);

  std::vector<Candidate> out;
  std::vector<Candidate>& items = bag.items();

  // 사고 기록이 위치를 짚은 후보가 있는가 (근거 종류 "fault")
  bool anyDirect = false;
  for (std::size_t i = 0; i < items.size() && !anyDirect; i++) {
    for (std::size_t k = 0; k < items[i].evidence.size(); k++) {
      if (items[i].evidence[k].kind == "fault" && items[i].evidence[k].contribution > 0) anyDirect = true;
    }
  }

  for (std::size_t i = 0; i < items.size(); i++) {
    Candidate c = items[i];

    // [설명] 근거(evidence)들을 종류별로 모아 점수 성분을 만든다.
    //   s1 의 Vanguard 예: 커널 상주 0.5 → 공존 0.5, 덤프 스택 0.75 → 직접 0.75, 베이스라인 추가 0.55 → 시간 0.55
    // 성분 집계: 공존은 합(상한 있음), 시간 상관과 직접 근거는 최댓값
    double coexist = 0;
    double timeCorr = 0;
    double direct = 0;
    bool hasObserved = false;  // 이번 일에서 '관측된' 근거가 있는가 (기록·센서·탐지). 없으면 정황뿐인 후보다
    int strongEvidence = 0;
    for (std::size_t k = 0; k < c.evidence.size(); k++) {
      const Evidence& e = c.evidence[k];
      if (e.kind == "coexist" || e.kind == "sensor" || e.kind == "event" ||
          e.kind == "detection") {
        coexist += e.contribution;
        if (e.kind != "coexist" && e.contribution > 0) hasObserved = true;
      } else if (e.kind == "time_corr") {
        if (e.contribution > timeCorr) timeCorr = e.contribution;
      } else if (e.kind == "fault") {
        if (e.contribution > direct) direct = e.contribution;
      }
      if (e.contribution >= 0.5) strongEvidence++;
    }
    c.s_coexist = std::min(1.2, coexist);
    c.s_time = timeCorr;
    c.s_direct = direct;
    c.s_prior = r.prior(symptom, c.category);
    // 정황 보정: 기록이 다른 곳을 짚었는데 이 후보에는 '있었다 / 최근 설치됐다'뿐이면 낮춘다.
    // 자기 근거가 관측된 후보(하드웨어 오류 이벤트, 탐지 기록 등)는 낮추지 않는다.
    c.observed = hasObserved || direct > 0;
    c.locality_gate = (anyDirect && !c.observed) ? r.circumstantial_factor : 1.0;

    const int caseIdx = r.findCaseIndex(symptom, c.category, c.subject);
    if (caseIdx >= 0) {
      const CaseEntry& e = r.cases[caseIdx];
      const int total = e.solved + e.rejected;
      // 피드백이 쌓일수록 시드 가중치보다 실제 해결률을 더 믿는다.
      double observed = e.weight;
      double trust = 0.0;
      if (total > 0) {
        observed = static_cast<double>(e.solved) / total;
        trust = std::min(1.0, total / 5.0);
      }
      c.s_case = e.weight * (1 - trust) + observed * trust;
      if (total > 0) {
        c.evidence.push_back(Evidence("case_db",
                                      "사례 DB: 같은 증상에서 해결 " + std::to_string(e.solved) +
                                          "건 / 아님 " + std::to_string(e.rejected) + "건.",
                                      c.s_case, 0));
      }
    }

    // 층 판정 보정: 층 확률이 낮은 후보는 강하게 눌린다(불필요한 점검을 건너뛰게 함).
    c.layer_gate = 0.25 + r.w_layer * layer.probabilityOf(c.layer);

    c.score = (r.w_prior * c.s_prior + r.w_time * c.s_time + r.w_coexist * c.s_coexist +
               r.w_case * c.s_case + r.w_direct * c.s_direct) *
              c.layer_gate * c.locality_gate;

    if (c.score <= 1e-6) continue;  // 근거도 사전 확률도 없는 후보는 버린다
    c.confidence = std::min(0.95, (0.25 + 0.18 * strongEvidence) * availability);
    out.push_back(c);
  }

  double total = 0;
  for (std::size_t i = 0; i < out.size(); i++) total += out[i].score;

  for (std::size_t i = 0; i < out.size(); i++) {
    Candidate& c = out[i];
    c.probability = total > 0 ? c.score / total : 0;
    // 최종 신뢰도는 순위 확률도 함께 반영한다.
    c.confidence = std::min(0.95, c.confidence + 0.25 * c.probability);
    // 근거 그래프에 실제 반영된 기여분으로 갱신
    for (std::size_t k = 0; k < c.evidence.size(); k++) {
      Evidence& e = c.evidence[k];
      const double gate = c.layer_gate * c.locality_gate;
      if (e.kind == "time_corr") {
        e.contribution *= r.w_time * gate;
      } else if (e.kind == "case_db") {
        e.contribution *= r.w_case * gate;
      } else if (e.kind == "fault") {
        e.contribution *= r.w_direct * gate;
      } else {
        e.contribution *= r.w_coexist * gate;
      }
    }
    c.evidence.push_back(Evidence("prior", "증상 '" + symptom + "' 에서 이 유형의 사전 발생 비중.",
                                  r.w_prior * c.s_prior * c.layer_gate * c.locality_gate, 0));
    c.evidence.push_back(
        Evidence("layer",
                 "층 판정 " + toString(c.layer) + " 확률 " +
                     std::to_string(static_cast<int>(std::lround(layer.probabilityOf(c.layer) * 100))) +
                     "% 를 반영했습니다.",
                 c.layer_gate, 0));
  }

  std::sort(out.begin(), out.end(), candidateGreater);
  return out;
}

}  // namespace ce
