// engine.hpp - 추론 엔진 진입점. 스냅샷 하나를 받아 진단 결과를 만든다.
// 파이프라인: 층 판정 -> 후보 생성·점수화 -> 점검 순서 계산 -> 조치 실행 방식 결정
#pragma once//
// ─────────────────────────────────────────────────────────────────────────────
// [팀원용] 코드 읽는 순서
//   이 엔진은 "스냅샷(JSON) 1개 → 진단 결과"를 만드는 프로그램이다. 아래 순서로 읽으면 흐름이 잡힌다.
//
//   1. snapshot.cpp   수집기가 준 JSON을 C++ 구조체(Snapshot)로 바꾼다.
//   2. layer.cpp      [1단계] 소프트웨어 / 드라이버 / 하드웨어 중 어디 문제인지 점수로 판정한다.
//   3. candidates.cpp [2단계] "범인 후보"(Vanguard, 백신, 오버레이 ...)를 모으고 점수를 매긴다.
//   4. planner.cpp    [3단계] 어떤 순서로 점검하면 가장 빨리 범인을 찾는지 계산한다.
//   5. remedy.cpp     [4단계] 각 조치를 자동으로 해도 되는지(auto/confirm/manual) 정한다.
//   6. engine.cpp     위 1~4단계를 순서대로 부르는 곳(diagnose 함수). 전체 흐름은 여기서 보면 된다.
//   7. session.cpp    점검 결과를 하나씩 받아 "원인 확정 → 해결 안내 → 해결 검증"까지 이어 간다.
//   8. tool.cpp       LLM 에이전트(LangGraph 등)가 엔진을 부를 수 있게 JSON 도구로 감싼다.
//   9. main.cpp       명령줄 프로그램(crash_engine.exe)의 진입점.
//
//   숫자(가중치·비용 등)는 코드에 없고 전부 data/rules.json 에 있다. 값을 바꾸고 싶으면 그 파일을 고친다.
//   예시로 계속 쓰는 시나리오: data/samples/s1_anticheat_crash.json
//     (발로란트용 커널 안티치트 Riot Vanguard 때문에 다른 게임 othergame.exe 가 튕기는 상황)
// ─────────────────────────────────────────────────────────────────────────────

#include <string>
#include <vector>

#include "ce/candidates.hpp"
#include "ce/layer.hpp"
#include "ce/planner.hpp"
#include "ce/remedy.hpp"
#include "ce/rules.hpp"
#include "ce/snapshot.hpp"

namespace ce {

// 1순위 후보에도 이번 일을 가리키는 기록이 없을 때(weak_evidence) 진단이 함께 내는 것 (2026-12-04).
// "모르겠다"로 끝내지 않는다: 이번 기록에서 무엇을 확인했고 어땠는지(checked), 그리고 원인을 가리려면 무엇을 더 읽어야
// 하는지(observe)를 값으로 낸다. observe 의 automation 은 실행기 약속(tool_api.md "실행기 약속")의 문법이고 전부 읽기 전용,
// 조치 수준 0 이다 — 실행기가 그 관찰을 하고 결과를 스냅샷에 더해 다시 진단을 청한다.
struct Observation {
  std::string id;          // "hung_window_waits"
  std::string automation;  // "observe:hung_windows"
  int level = 0;           // 필요한 조치 수준 (관찰은 0)
  std::string label;
  std::string why;
  // 사용자의 허락을 받고 읽는 관찰인가 (2026-12-04 — 브라우저 확장 목록). 실행기는 이 표시가 없어도 제 목록으로 다시 막는다.
  bool needs_permission = false;
  json::Value toJson() const;
};

struct FollowUp {
  std::vector<std::string> checked;  // 이번 기록에서 확인한 것과 그 값 (이상이 없던 것 포함)
  std::vector<Observation> observe;  // 더 읽으면 원인을 가릴 수 있는 것
  bool empty() const { return checked.empty() && observe.empty(); }
  json::Value toJson() const;
};

struct Diagnosis {
  std::string snapshot_id;
  std::string symptom;
  std::string target_process;
  int tz_offset_minutes = 0;
  LayerResult layer;
  std::vector<Candidate> candidates;
  std::vector<Candidate> planning;  // 점검 순서 계산에 실제로 쓴 후보(생략 층 제외, 재정규화)
  Plan plan;
  std::vector<ActionDecision> step_actions;  // plan.steps 와 같은 순서
  ExecutionPolicy policy;
  std::vector<std::string> skipped;   // 생략을 안내한 층
  std::vector<Layer> skipped_layers;
  std::vector<std::string> notes;     // 핀포인트 범위 안내 등
  std::vector<std::string> warnings;  // 수집 누락 등 '확인 불가' 안내
  // 1순위 후보에도 이번 일을 가리키는 관측이 없다 (2026-12-03 낮). warnings 의 "근거 부족" 문장과 같은 조건이고,
  // 화면이 문장을 뒤지지 않고도 "가장 의심되는 원인" 대신 "근거 부족"으로 말할 수 있게 값으로도 내보낸다.
  // 순위와 확률은 바꾸지 않는다.
  bool weak_evidence = false;
  // weak_evidence 일 때 채운다. 그 밖에 확장 프로그램 사례의 "확장 목록 읽기(허락 필요)"는 약한 진단이 아니어도 붙는다(2026-12-04).
  FollowUp follow_up;

  const Candidate* top() const { return candidates.empty() ? nullptr : &candidates[0]; }
  json::Value toJson() const;
  std::string toText() const;  // 콘솔·UI 확인용 한국어 리포트
};

Diagnosis diagnose(const Snapshot& s, const Rules& r, EngineVersion version,
                   const ExecutionPolicy& policy, const std::vector<std::string>& parseWarnings);

// 후보가 정답(ground_truth)과 같은 원인을 가리키는지 판정 (벤치마크용)
bool matchesGroundTruth(const Candidate& c, const Snapshot& s);

// 리포트용 표기 도우미
std::string percentText(double x);
std::string durationText(double seconds);

}  // namespace ce
