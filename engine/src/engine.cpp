#include "ce/engine.hpp"

#include <cmath>
#include <cstdio>
#include <sstream>

#include "ce/signals.hpp"

namespace ce {

std::string percentText(double x) {
  return std::to_string(static_cast<int>(std::lround(x * 100))) + "%";
}

std::string durationText(double seconds) {
  if (seconds < 90) return std::to_string(static_cast<int>(std::lround(seconds))) + "초";
  if (seconds < 5400) return std::to_string(static_cast<int>(std::lround(seconds / 60))) + "분";
  std::ostringstream os;
  os.precision(1);
  os << std::fixed << seconds / 3600.0 << "시간";
  return os.str();
}

namespace {

std::string num1(double x) {
  char buf[32];
  std::snprintf(buf, sizeof(buf), "%.1f", x);
  return buf;
}

// 약한 진단에 붙이는 "확인한 것 / 더 관찰할 것" (2026-12-04). 순위·확률은 건드리지 않는다.
// checked 는 기록에 실제로 있는 값만 적는다: 수집기가 주지 않은 항목은 "정상"이라고 말하지 않고 빼 둔다.
void fillFollowUp(const Snapshot& s, Diagnosis& d) {
  FollowUp& f = d.follow_up;
  if (!s.foreground_process.empty() && s.target_process.empty()) {
    f.checked.push_back("표시한 순간 화면 맨 앞에 있던 프로그램: " + s.foreground_process +
                        (s.foreground_sec >= 0 ? " (표시 전 약 " + std::to_string(s.foreground_sec) + "초 동안)" : ""));
  }
  if (s.available.events) {
    int mine = 0;
    for (std::size_t i = 0; i < s.events.size(); i++) {
      if (!s.target_process.empty() && sameSubject(s.events[i].subject, s.target_process)) mine++;
    }
    std::string line = "Windows 이벤트 기록(프로그램 오류·응답 없음·시스템 오류): 이 기록 구간에 " +
                       std::to_string(s.events.size()) + "건";
    if (!s.target_process.empty()) line += ", 그중 " + s.target_process + " 것 " + std::to_string(mine) + "건";
    f.checked.push_back(line);
    if (s.stale_reports > 0) {
      f.checked.push_back("예전 덤프 파일을 Windows 가 다시 보고한 기록 " + std::to_string(s.stale_reports) +
                          "건은 이번 일로 세지 않았습니다(붙은 파일의 날짜가 하루 넘게 앞섭니다).");
    }
  }
  if (s.recent.available) {
    const ResourceRecent& rr = s.recent;
    if (rr.cpu_total_pct_avg >= 0) {
      std::string line = "CPU: 마킹 직전 " + durationText(rr.window_seconds) + " 동안 PC 전체 평균 " + num1(rr.cpu_total_pct_avg) +
                         "%, 최고 " + num1(rr.cpu_total_pct_max) + "%";
      if (!rr.top_cpu.empty() && rr.top_cpu[0].cpu_avg >= 0) {
        line += " · 가장 많이 쓴 프로세스 " + rr.top_cpu[0].name + " 평균 " + num1(rr.top_cpu[0].cpu_avg) + "%";
      }
      f.checked.push_back(line);
    }
    if (rr.commit_pct_max >= 0) {
      std::string line = "메모리: 커밋 최고 " + num1(rr.commit_pct_max) + "%";
      if (rr.avail_mb_min >= 0) line += ", 여유 최소 " + std::to_string(static_cast<long long>(rr.avail_mb_min)) + "MB";
      f.checked.push_back(line);
    }
    if (!rr.disks.empty() && rr.disks[0].busy_pct_avg >= 0) {
      f.checked.push_back("디스크: 가장 바빴던 " + rr.disks[0].name + " 평균 " + num1(rr.disks[0].busy_pct_avg) + "%, 최고 " +
                          num1(rr.disks[0].busy_pct_max) + "%");
    }
  }
  if (!s.process_exits.empty()) {
    int mine = 0;
    for (std::size_t i = 0; i < s.process_exits.size(); i++) mine += s.process_exits[i].is_target ? 1 : 0;
    f.checked.push_back("프로세스 종료 기록: 0 이 아닌 코드로 끝났거나 지목된 프로그램 " + std::to_string(s.process_exits.size()) +
                        "가지" + (mine > 0 ? " (지목한 프로그램 포함)" : ""));
  }
  if (!s.hang_waits.empty()) {
    f.checked.push_back("응답이 없던 창: " + std::to_string(s.hang_waits.size()) + "개 기록됨 (각 창의 스레드가 무엇을 기다렸는지 포함)");
  }

  // 멈춤인데 그 창이 무엇을 기다렸는지 읽은 기록이 없다 → 지금 읽으면 된다(창이 아직 멈춰 있는 동안).
  // 읽은 결과에 다른 프로그램이 있으면 규칙 H1 이 그 상대를 후보로 올린다.
  if (s.symptom == Symptom::Freeze && !hungWindowRecorded(s)) {
    Observation o;
    o.id = "hung_window_waits";
    o.automation = "observe:hung_windows";
    o.level = 0;
    o.label = "응답 없는 창이 지금 무엇을 기다리는지 읽기";
    o.why = "멈춘 프로그램이 계산을 하다 멈춘 것인지, 다른 프로그램의 답·잠금·종료를 기다리며 서 있는 것인지는 Windows 의 "
            "대기 사슬을 읽으면 갈립니다. 이번 기록에는 그 창의 대기 사슬이 없습니다. 창이 아직 멈춰 있다면 지금 읽을 수 있고, "
            "읽기만 하는 관찰이라 PC 를 바꾸지 않습니다.";
    f.observe.push_back(o);
  }
}

// 브라우저 프로세스 이름 → 실행기 · 수집기가 쓰는 브라우저 이름. 확장 목록을 읽을 줄 아는 Chromium 브라우저만(Firefox 는 아니다).
std::string extensionBrowserOf(const std::string& processName) {
  std::string stem = toLower(processName);
  if (stem.size() > 4 && stem.compare(stem.size() - 4, 4, ".exe") == 0) stem.erase(stem.size() - 4);
  if (stem == "msedge") return "edge";
  if (stem == "chrome" || stem == "brave" || stem == "vivaldi" || stem == "whale") return stem;
  return "";
}

// 확장 프로그램 사례 (2026-12-04, 정태웅 결정 — docs/handoff.md 7절 13번 "기본은 읽지 않다가 브라우저 문제가 생기면 허락을 청한다").
// (가) 3순위 안에 '프로그램 안에서 끝나지 않는 작업'(app_busy) 후보가 있고 그 근거가 확장 프로세스(role 에 extension)인데 확장 목록을
//     아직 읽지 않았으면: "확장 목록을 읽으면 어느 확장인지 좁힐 수 있다"를 허락이 필요한 관찰로 청한다. 순위·확률은 건드리지 않는다.
// (나) 사용자가 허락해 목록이 스냅샷에 들어왔으면: 표시 전 14일 안에 설치·갱신된 켜진 확장을 적는다. 그것이 원인이라고 단정하지 않는다 —
//     "먼저 꺼 볼 것"으로 말한다. 14일은 설치 이력 규칙의 눈금(최근 설치)과 같은 자리의 잠정값이다.
void addBrowserExtensionFollowUp(const Snapshot& s, Diagnosis& d) {
  if (s.has_browser_extensions) {
    std::vector<const BrowserExtension*> recent;
    for (std::size_t i = 0; i < s.browser_extensions.size(); i++) {
      const BrowserExtension& x = s.browser_extensions[i];
      if (x.enabled == 0) continue;  // 꺼져 있던 확장은 돌 수 없다
      if (x.days_before_mark >= 0 && x.days_before_mark <= 14) recent.push_back(&x);
    }
    for (std::size_t i = 1; i < recent.size(); i++)  // 최근 것부터 (삽입 정렬 — 목록이 짧다)
      for (std::size_t k = i; k > 0 && recent[k]->days_before_mark < recent[k - 1]->days_before_mark; k--) std::swap(recent[k], recent[k - 1]);
    const std::string count = std::to_string(s.browser_extensions.size());
    // 설치 시각이 프로필에 없는 켜진 확장 (12/4 11:30 게스트: 명령줄로 올린 확장에 설치 시각이 없었다). "최근 것 없음"으로 묶지 않고 따로 적는다
    std::string unknown;
    int unknownCount = 0;
    for (std::size_t i = 0; i < s.browser_extensions.size(); i++) {
      const BrowserExtension& x = s.browser_extensions[i];
      if (x.enabled == 0 || x.days_before_mark > -1e8) continue;
      if (++unknownCount > 5) continue;
      if (!unknown.empty()) unknown += ", ";
      unknown += x.name + (x.location == "command_line" ? " (명령줄로 올림)" : x.location == "unpacked" ? " (압축을 풀어 올림)"
                           : x.location == "store" ? " (웹 스토어)" : x.location == "policy" ? " (조직 정책)" : x.location == "external" ? " (외부 설치)" : "");
    }
    if (unknownCount > 5) unknown += " 외 " + std::to_string(unknownCount - 5) + "개";
    if (recent.empty() && unknownCount > 0) {
      d.notes.push_back("사용자의 허락으로 브라우저 확장 목록을 읽었습니다(확장 " + count + "개). 표시 전 14일 안에 설치·갱신된 것으로 확인된 확장은 없고, "
                        "설치 시각이 프로필에 남지 않은 켜진 확장이 " + std::to_string(unknownCount) + "개 있습니다: " + unknown +
                        ". 이것부터 하나씩 꺼 보며 브라우저의 작업 관리자(Shift+Esc)에서 CPU 를 보세요.");
    } else if (recent.empty()) {
      d.notes.push_back("사용자의 허락으로 브라우저 확장 목록을 읽었습니다(확장 " + count + "개). 표시 전 14일 안에 설치·갱신된 확장은 없습니다 — "
                        "오래 써 온 확장일 수 있으니 브라우저의 작업 관리자(Shift+Esc)에서 CPU 를 많이 쓰는 확장을 보세요.");
    } else if (recent.size() == 1) {
      d.notes.push_back("사용자의 허락으로 브라우저 확장 목록을 읽었습니다(확장 " + count + "개). 표시 전 14일 안에 설치·갱신된 확장은 하나입니다: " +
                        recent[0]->name + " (" + recent[0]->browser + ", " + num1(recent[0]->days_before_mark) + "일 전). "
                        "브라우저의 확장 관리 화면에서 이것부터 꺼 보세요 — 끈 뒤 CPU 가 내려가면 원인은 그 확장입니다.");
    } else {
      std::string list;
      for (std::size_t i = 0; i < recent.size() && i < 5; i++) {
        if (i > 0) list += ", ";
        list += recent[i]->name + " (" + num1(recent[i]->days_before_mark) + "일 전)";
      }
      if (recent.size() > 5) list += " 외 " + std::to_string(recent.size() - 5) + "개";
      d.notes.push_back("사용자의 허락으로 브라우저 확장 목록을 읽었습니다(확장 " + count + "개). 표시 전 14일 안에 설치·갱신된 확장 " +
                        std::to_string(recent.size()) + "개: " + list + ". 최근 것부터 하나씩 꺼 보며 브라우저 작업 관리자(Shift+Esc)의 CPU 를 보세요.");
    }
    return;
  }
  for (std::size_t i = 0; i < d.candidates.size() && i < 3; i++) {
    const Candidate& c = d.candidates[i];
    if (c.category != "app_busy") continue;
    for (std::size_t k = 0; k < s.recent.top_cpu.size(); k++) {
      const RecentProc& p = s.recent.top_cpu[k];
      if (p.role.find("extension") == std::string::npos) continue;
      if (toLower(p.name) != toLower(c.subject) && extensionBrowserOf(p.name) != extensionBrowserOf(c.subject)) continue;
      const std::string browser = extensionBrowserOf(p.name);
      if (browser.empty()) continue;
      Observation o;
      o.id = "observe_browser_extensions";
      o.automation = "observe:browser_extensions:" + browser;
      o.level = 0;
      o.needs_permission = true;
      o.label = "브라우저의 확장 목록 읽기(사용자 허락 필요)";
      o.why = "어느 확장인지 — 브라우저의 확장 목록(이름·설치 날짜)을 읽으면 좁힐 수 있습니다. 사용자의 허락을 받고 읽습니다. "
              "읽는 것은 확장의 이름·판·설치(갱신) 시각뿐이고 방문 기록은 읽지 않습니다.";
      d.follow_up.observe.push_back(o);
      return;
    }
  }
}

std::string executionText(const std::string& execution) {
  if (execution == "auto") return "자동 실행";
  if (execution == "confirm") return "확인 후 실행";
  if (execution == "manual") return "직접 수행";
  return "안내";
}

json::Value stringsToJson(const std::vector<std::string>& list) {
  json::Value a = json::Value::makeArray();
  for (std::size_t i = 0; i < list.size(); i++) a.push(json::Value(list[i]));
  return a;
}

}  // namespace

bool matchesGroundTruth(const Candidate& c, const Snapshot& s) {
  if (!s.has_ground_truth) return false;
  if (!s.truth_category.empty() && c.category != s.truth_category) return false;
  if (!s.truth_subject.empty()) {
    // 표기가 달라도(모듈 파일명 vs 제품명) 같은 대상이면 정답으로 본다.
    if (!sameSubject(c.subject, s.truth_subject) && !sameSubject(c.label, s.truth_subject)) {
      return false;
    }
  }
  return true;
}

// ─────────────────────────────────────────────────────────────────────────────
// diagnose() : 엔진의 전체 흐름이 한눈에 보이는 함수
//
//   ① classifyLayer      → "SW 69% / DRIVER 22% / HW 10%" 같은 층 확률
//   ② buildCandidates    → 후보 목록과 확률 (s1 예: Vanguard 43%, Discord 오버레이 21% ...)
//   ③ 층 생략 판단        → 확률 15% 미만인 층(s1 에서는 HW)은 점검하지 말라고 안내
//   ④ buildPlan          → 점검 순서 (s1 예: 오버레이 끄기 → ... → 안티치트 중지)
//   ⑤ decideAction       → 각 점검을 자동으로 해도 되는지(안내 모드면 전부 guide)
//   ⑥ 범위·주의 문구      → 1차 범위(보안 프로그램) 안인지, 수집이 빠진 항목은 없는지
//
// 이 함수는 상태를 저장하지 않는다(같은 입력이면 항상 같은 결과).
// 점검 결과를 받아 이어 가는 일은 session.cpp 가 맡는다.
// ─────────────────────────────────────────────────────────────────────────────
Diagnosis diagnose(const Snapshot& s, const Rules& r, EngineVersion version,
                   const ExecutionPolicy& policy, const std::vector<std::string>& parseWarnings) {
  Diagnosis d;
  d.snapshot_id = s.snapshot_id;
  d.symptom = toString(s.symptom);
  d.target_process = s.target_process;
  d.tz_offset_minutes = s.tz_offset_minutes;
  d.warnings = parseWarnings;
  d.policy = policy;

  d.layer = classifyLayer(s, r);
  d.candidates = buildCandidates(s, r, d.layer);

  // 층 확률이 충분히 낮으면 그 층의 점검을 생략하도록 안내하고, 점검 순서에서도 빼 둔다
  // (제안서 시나리오 3: HW로 판정되면 소프트웨어 점검을 건너뛰게 한다).
  const Layer layers[3] = {Layer::Software, Layer::Driver, Layer::Hardware};
  const char* layerNames[3] = {"소프트웨어", "드라이버", "하드웨어"};
  for (int k = 0; k < 3; k++) {
    if (d.layer.probabilityOf(layers[k]) >= r.skip_layer_threshold) continue;
    bool hadCandidate = false;
    for (std::size_t i = 0; i < d.candidates.size(); i++) {
      if (d.candidates[i].layer == layers[k]) {
        hadCandidate = true;
        break;
      }
    }
    if (hadCandidate) {
      d.skipped_layers.push_back(layers[k]);
      d.skipped.push_back(std::string(layerNames[k]) + " 점검은 생략을 권합니다 (" +
                          toString(layers[k]) + " 확률 " +
                          percentText(d.layer.probabilityOf(layers[k])) + ").");
    }
  }

  d.planning = selectPlanningCandidates(d.candidates, d.skipped_layers, 0.02);
  d.plan = buildPlan(d.planning, r, version, d.symptom);

  // 점검 단계마다 '자동으로 해도 되는가'를 결정한다.
  for (std::size_t i = 0; i < d.plan.steps.size(); i++) {
    const CheckInstance& inst = d.plan.steps[i].check;
    ActionTarget target;
    target.subject = inst.covers_label;
    target.product = inst.covers_label;
    target.target_process = s.target_process;
    if (inst.covers.size() == 1) {
      const int idx = findCandidate(d.candidates, inst.covers[0]);
      if (idx >= 0) target = actionTargetOf(d.candidates[idx], s.target_process);
    }
    d.step_actions.push_back(decideAction(r, inst.action_id, policy, target));
  }

  // 지원 범위 안내 (1차 보안 → 2차 드라이버·시스템 → 3차 하드웨어)
  if (!r.scopes.empty() && d.top() != nullptr) {
    if (d.top()->category == "app_self" && s.symptom == Symptom::Freeze) {
      // 멈춘 프로그램 자신이 1순위 (2026-12-04): 끌 상대를 찾기 전에 같은 작업에서 다시 멈추는지부터 본다
      d.notes.push_back("1순위는 멈춘 프로그램 자체입니다. 기록에 다른 프로그램이 끼어든 근거는 없습니다. 프로그램을 끝내고 "
                        "같은 작업을 다시 해 보세요 — 같은 자리에서 또 멈추면 그 프로그램(또는 그 작업이 여는 파일·장치)의 문제입니다.");
    } else if (d.top()->category == "wait_other" && !hungWindowRecorded(s)) {
      // 창의 대기 사슬은 없고 Windows 의 응답 없음 보고서만 상대를 적은 기록(규칙 H3, 2026-12-04): 그 보고서는 창이 닫힐 때 남는다.
      // "끄기 전에 상대를 먼저"는 이미 지난 일이라, 다음에 같은 일이 생겼을 때 할 일로 말한다.
      d.notes.push_back("1순위는 멈춘 프로그램이 기다리던 상대 프로그램입니다(Windows 의 응답 없음 보고서에 적힌 이름). 이 보고서는 멈춘 창이 "
                        "닫힐 때 남습니다 — 같은 일이 다시 생기면 멈춘 프로그램을 끄기 전에 상대를 먼저 끝내 보세요. 바로 풀리면 원인은 상대입니다.");
    } else if (d.top()->category == "wait_other") {
      d.notes.push_back("1순위는 멈춘 프로그램이 기다리던 상대 프로그램입니다(Windows 의 대기 사슬 기록). 멈춘 프로그램을 강제로 "
                        "끄기 전에 상대를 먼저 끝내 보세요 — 바로 풀리면 원인은 상대이고, 하던 작업도 잃지 않습니다.");
    } else if (d.top()->category == "app_busy") {
      d.notes.push_back("1순위는 그 프로그램 안에서 끝나지 않고 도는 작업입니다. 프로그램 전체를 지우거나 끌 필요 없이, "
                        "그 안의 무엇(탭·확장 프로그램·플러그인)인지 찾아 그것만 끄면 됩니다.");
    } else if (d.top()->category == "app_self") {
      // 꺼진 프로그램 자신이 1순위: '범위 밖'이라는 말보다 무엇을 해야 하는지가 먼저다 (2026-11-17)
      d.notes.push_back("1순위는 꺼진 프로그램 자체의 문제입니다. 다른 프로그램과의 충돌이 아니므로 끌 상대가 없고, "
                        "고쳐진 버전으로 올리거나 다시 설치하는 것이 해결입니다.");
    } else if (d.top()->stage > 0) {
      d.notes.push_back("1순위 후보는 " + std::to_string(d.top()->stage) + "차 지원 범위(" +
                        r.stageName(d.top()->stage) + ")입니다.");
    } else {
      d.notes.push_back("1순위 후보는 지원 범위 밖(일반 소프트웨어)입니다. 원인 판정은 그대로 제공하지만 "
                        "해결 안내는 일반 안내 수준입니다.");
    }
  }

  // 기록이 오류 위치를 짚어, 정황뿐인 후보를 낮춘 경우 그 사실을 알린다 (점수가 왜 그런지 사용자가 볼 수 있게)
  for (std::size_t i = 0; i < d.candidates.size(); i++) {
    if (d.candidates[i].locality_gate < 1.0) {
      // 12/4: 직접 근거가 '오류 모듈'이 아니라 '기다리던 상대'일 때는 그렇게 말한다 — 오류 모듈이 비어 있는데 "오류 위치를 짚었다"고
      // 적으면 이 글을 같이 읽는 AI 가 엔진의 말을 기록과 맞지 않는 것으로 본다(보고서만 있는 기록에서 모델 셋이 그렇게 답했다)
      if (d.top() && d.top()->category == "wait_other")
        d.notes.push_back("기록이 멈춘 프로그램이 기다리던 상대를 직접 적었습니다. 그 자리에 있었거나 최근에 설치됐을 뿐인 후보는 "
                          "점수를 낮춰 표시했습니다.");
      else
        d.notes.push_back("사고 기록이 오류 위치를 직접 짚었습니다. 그 자리에 있었거나 최근에 설치됐을 뿐인 후보는 "
                          "점수를 낮춰 표시했습니다.");
      break;
    }
  }

  // 대상 프로그램 자신이 증상 직전에 바뀌었다면 함께 알려 준다(업데이트 직후 오탐·호환 문제).
  for (std::size_t i = 0; i < s.changes.size(); i++) {
    const ChangeItem& ch = s.changes[i];
    if (!signals::isTargetOwnChange(s, ch)) continue;
    if (signals::timeCorrelation(ch.time, signals::referenceTime(s), r) < 0.3) continue;
    d.notes.push_back("대상 프로그램 자체가 증상 직전에 바뀌었습니다(" + ch.subject + " " + ch.version +
                      "). 실행 파일이 바뀐 직후에는 백신 오탐이나 보안 프로그램과의 호환 문제가 "
                      "생기기 쉽습니다.");
  }

  if (s.symptom == Symptom::Slow) {
    bool trendEvidence = false;
    for (std::size_t i = 0; i < d.candidates.size() && !trendEvidence; i++) {
      for (std::size_t k = 0; k < d.candidates[i].evidence.size(); k++) {
        const Evidence& e = d.candidates[i].evidence[k];
        // 기여도 0 인 근거("센서 값을 읽을 수 없어 확인 불가")는 근거가 아니다 — 가상 머신처럼 센서가 없는 PC 에서
        // 이 줄 때문에 '근거 부족' 경고가 사라졌었다 (2026-11-12)
        if (e.contribution <= 0) continue;
        if (e.kind == "sensor" || (e.kind == "coexist" && e.detail.find("CPU") != std::string::npos)) {
          trendEvidence = true;
          break;
        }
      }
    }
    if (!s.trends.available && !s.recent.available) {
      d.warnings.push_back("느려짐 판정에 필요한 60분 자원 추세(resource_trends)가 없습니다. 수집기를 켜 둔 상태에서 "
                           "느려질 때 다시 마킹해 주세요.");
      d.weak_evidence = true;
    } else if (!trendEvidence) {
      d.weak_evidence = true;
      d.warnings.push_back("느려짐 근거 부족: 최근 60분 추세와 마킹 직전 구간에서 메모리 누적·메모리 압박·GPU 메모리 압박·"
                           "열 스로틀·CPU 점유·디스크 포화 중 뚜렷한 것이 없습니다. 아래 후보는 설치 이력·상주 여부만으로 본 "
                           "약한 추정입니다.");
    }
    // 디스크가 계속 바빴다면 범인 프로세스가 보이든 아니든 알려 준다 (느린 저장장치가 병목인 사무용 PC)
    if (s.recent.available && !s.recent.disks.empty() && s.recent.disks[0].busy_pct_avg >= 80 &&
        s.recent.disks[0].samples >= 6) {
      char buf[64];
      std::snprintf(buf, sizeof(buf), "%.1f%%, 응답 평균 %.1fms", s.recent.disks[0].busy_pct_avg,
                    s.recent.disks[0].latency_ms_avg);
      d.notes.push_back("디스크 " + s.recent.disks[0].name + " 가 마킹 직전 구간 내내 바빴습니다(평균 " + buf +
                        "). CPU·메모리에 여유가 있어도 저장장치가 병목이면 PC 전체가 느려집니다.");
    } else if (s.recent.available && !s.recent.disks.empty() && s.recent.disks[0].busy_ge90_samples >= 3 &&
               s.recent.disks[0].samples >= 6) {
      // 구간의 일부만 포화 (2026-11-14): 창 평균이 낮아도 그 동안에는 PC 전체가 기다린다
      char buf[96];
      std::snprintf(buf, sizeof(buf), "약 %d초, 응답 최대 %.1fms", s.recent.disks[0].busy_ge90_samples * 10,
                    s.recent.disks[0].latency_ms_max);
      d.notes.push_back("디스크 " + s.recent.disks[0].name + " 가 마킹 직전 구간 가운데 한동안 거의 쉬지 못했습니다(" + buf +
                        "). 그 동안에는 CPU·메모리에 여유가 있어도 PC 전체가 느려집니다.");
    }
  }

  // 1순위에도 이번 일을 가리키는 관측이 없으면 그 사실을 먼저 알린다 (2026-11-17).
  // 후보의 확률은 '후보끼리 나눈 몫'이다. 관측된 근거가 하나도 없어도 합은 100% 이므로, 아무 문제가 없는 PC 에서도
  // 켜져 있는 백신이나 최근에 설치한 프로그램이 수십 % 로 나온다 (개발용 사례 중 정답이 '문제 없음'인 29건: 1순위 몫 중앙값 34%).
  // 느려짐에는 같은 뜻의 경고가 위에 따로 있다.
  if (s.symptom != Symptom::Slow && d.top() != nullptr && !d.top()->observed) {
    d.weak_evidence = true;
    // 멈춤이 Windows 에 기록된 경우(Application Hang 1002 가 대상 프로그램을 적음)에는 "기록이 없다"고 말하면 틀리다:
    // 일이 일어난 것은 기록됐고, 없는 것은 '무엇이 멈추게 했는가'다 (2026-12-03 낮 — 개발용 멈춤 13건 중 10건이 이 경우).
    // 문장만 가른다. 순위·확률·weak_evidence 는 같다.
    bool hangRecorded = false;
    if (s.symptom == Symptom::Freeze && !s.target_process.empty()) {
      for (std::size_t i = 0; i < s.events.size() && !hangRecorded; i++) {
        const EventItem& e = s.events[i];
        if ((e.id == 1002 || containsNoCase(e.provider, "application hang")) && sameSubject(e.subject, s.target_process)) {
          hangRecorded = true;
        }
      }
    }
    if (hangRecorded) {
      d.warnings.push_back("근거 부족: " + s.target_process + " 이(가) 응답하지 않은 것은 Windows 에 기록됐습니다(Application Hang). "
                           "하지만 무엇이 멈추게 했는지를 가리키는 기록은 없습니다 — 1순위 후보도 켜져 있었다, 최근에 설치됐다는 "
                           "정황뿐입니다. 아래 확률은 후보끼리 나눈 몫입니다.");
    } else {
      d.warnings.push_back("근거 부족: 1순위 후보에도 이번 일을 직접 가리키는 기록이 없습니다 — 켜져 있었다, 최근에 설치됐다는 "
                           "정황뿐입니다. 아래 확률은 후보끼리 나눈 몫이어서, 아무 문제가 없는 PC 에서도 같은 후보가 같은 크기로 나옵니다.");
    }
  }

  if (!s.available.sensors) {
    d.warnings.push_back("센서 값 확인 불가: 하드웨어 판정 신뢰도를 낮춰 표시했습니다.");
  }
  if (!s.available.baseline) {
    d.warnings.push_back("베이스라인 스냅샷 없음: '무엇이 바뀌었는가'는 설치 이력만으로 추정했습니다.");
  }
  if (d.candidates.empty()) {
    d.warnings.push_back("근거가 될 신호를 찾지 못했습니다. 재현 모드로 다시 수집해 주세요.");
    d.weak_evidence = true;
  }
  if (d.weak_evidence) fillFollowUp(s, d);
  addBrowserExtensionFollowUp(s, d);
  return d;
}

json::Value Observation::toJson() const {
  json::Value o = json::Value::makeObject();
  o.set("id", json::Value(id));
  o.set("automation", json::Value(automation));
  o.set("level", json::Value(static_cast<double>(level)));
  o.set("label", json::Value(label));
  o.set("why", json::Value(why));
  if (needs_permission) o.set("needs_permission", json::Value(true));  // 표시가 있는 항목에만 — 예전 관찰의 모양은 그대로
  return o;
}

json::Value FollowUp::toJson() const {
  json::Value o = json::Value::makeObject();
  o.set("checked", stringsToJson(checked));
  json::Value arr = json::Value::makeArray();
  for (std::size_t i = 0; i < observe.size(); i++) arr.push(observe[i].toJson());
  o.set("observe", arr);
  return o;
}

json::Value Diagnosis::toJson() const {
  json::Value o = json::Value::makeObject();
  o.set("snapshot_id", json::Value(snapshot_id));
  o.set("symptom", json::Value(symptom));
  o.set("target_process", json::Value(target_process));
  o.set("policy", policy.toJson());
  o.set("layer", layer.toJson(tz_offset_minutes));

  json::Value arr = json::Value::makeArray();
  for (std::size_t i = 0; i < candidates.size(); i++) arr.push(candidates[i].toJson(tz_offset_minutes));
  o.set("candidates", arr);

  json::Value plan_ = plan.toJson();
  // 각 단계에 실행 방식(자동/확인/수동/안내)을 붙인다.
  json::Value steps = json::Value::makeArray();
  for (std::size_t i = 0; i < plan.steps.size(); i++) {
    json::Value st = plan.steps[i].toJson();
    if (i < step_actions.size()) st.set("action", step_actions[i].toJson());
    steps.push(st);
  }
  plan_.set("steps", steps);
  o.set("plan", plan_);

  o.set("skipped", stringsToJson(skipped));
  o.set("notes", stringsToJson(notes));
  o.set("warnings", stringsToJson(warnings));
  o.set("weak_evidence", json::Value(weak_evidence));
  if (!follow_up.empty()) o.set("follow_up", follow_up.toJson());
  return o;
}

std::string Diagnosis::toText() const {
  std::ostringstream os;
  os << "=== 진단 결과: " << snapshot_id << " ===\n";
  os << "증상: " << symptom;
  if (!target_process.empty()) os << " / 대상: " << target_process;
  os << " / 실행 방식: " << (policy.mode == ExecutionMode::Auto ? "자동 점검 모드" : "안내 모드")
     << "\n\n";

  os << "[1] 층 판정: " << toString(layer.top) << "  (SW " << percentText(layer.p_sw)
     << " · DRIVER " << percentText(layer.p_driver) << " · HW " << percentText(layer.p_hw)
     << ")  신뢰도 " << percentText(layer.confidence) << "\n";
  for (std::size_t i = 0; i < layer.evidence.size(); i++) {
    if (layer.evidence[i].contribution < 0.05) continue;
    os << "   - " << layer.evidence[i].detail << "\n";
  }

  os << "\n[2] 원인 후보\n";
  for (std::size_t i = 0; i < candidates.size() && i < 5; i++) {
    const Candidate& c = candidates[i];
    os << " " << (i + 1) << ". " << c.label << "  [" << toString(c.layer) << "] "
       << percentText(c.probability) << "  신뢰도 " << percentText(c.confidence);
    if (c.stage > 0) {
      os << "  (" << c.stage << "차 범위)";
    } else {
      os << "  (범위 밖)";
    }
    os << "\n";
    for (std::size_t k = 0; k < c.evidence.size(); k++) {
      const Evidence& e = c.evidence[k];
      if (e.kind == "prior" || e.kind == "layer") continue;
      os << "      · " << e.detail << "\n";
    }
  }
  if (candidates.empty()) os << " (후보 없음)\n";

  os << "\n[3] 원인 확인 순서 (" << toString(plan.version) << ", 기대 시도 "
     << (std::lround(plan.expected_trials * 10) / 10.0) << "회 · 기대 비용 "
     << durationText(plan.expected_cost_seconds) << " · 원인 찾을 확률 "
     << percentText(plan.resolved_probability) << ")\n";
  for (std::size_t i = 0; i < plan.steps.size(); i++) {
    const PlanStep& s = plan.steps[i];
    os << " " << (i + 1) << ") " << s.check.label << " → " << s.check.covers_label << "  ("
       << durationText(s.check.cost_seconds) << ", 이 단계에서 원인이 드러날 확률 "
       << percentText(s.success_probability);
    if (i < step_actions.size()) os << ", " << executionText(step_actions[i].execution);
    os << ")\n";
    if (!s.check.advice.empty()) os << "      " << s.check.advice << "\n";
  }
  if (plan.steps.empty()) os << " (안내할 점검 없음)\n";

  if (!skipped.empty()) {
    os << "\n[생략 안내]\n";
    for (std::size_t i = 0; i < skipped.size(); i++) os << " - " << skipped[i] << "\n";
  }
  if (!notes.empty()) {
    os << "\n[범위]\n";
    for (std::size_t i = 0; i < notes.size(); i++) os << " - " << notes[i] << "\n";
  }
  if (!warnings.empty()) {
    os << "\n[확인 불가·주의]\n";
    for (std::size_t i = 0; i < warnings.size(); i++) os << " - " << warnings[i] << "\n";
  }
  if (!follow_up.checked.empty()) {
    os << "\n[이번 기록에서 확인한 것]\n";
    for (std::size_t i = 0; i < follow_up.checked.size(); i++) os << " - " << follow_up.checked[i] << "\n";
  }
  if (!follow_up.observe.empty()) {
    os << "\n[원인을 가리려면 더 읽을 것 — 읽기만 하는 관찰]\n";
    for (std::size_t i = 0; i < follow_up.observe.size(); i++) {
      os << " - " << follow_up.observe[i].label << " (" << follow_up.observe[i].automation << ")\n      "
         << follow_up.observe[i].why << "\n";
    }
  }
  return os.str();
}

}  // namespace ce
