// candidates.hpp - 진단의 2단계: 원인 후보 생성과 점수화
// 점수 = 사전 가중치(증상별) + 시간 상관 + 공존 상관 + 사례 DB 일치, 층 판정 결과로 보정
#pragma once
#include <string>
#include <vector>

#include "ce/evidence.hpp"
#include "ce/layer.hpp"
#include "ce/rules.hpp"
#include "ce/snapshot.hpp"

namespace ce {

struct Candidate {
  std::string id;        // "anticheat:vgk.sys" 형태의 안정적인 키(피드백·세션에서 사용)
  std::string subject;   // vgk.sys
  std::string label;     // 사용자에게 보여줄 이름
  std::string product;   // 제품 이름 (Riot Vanguard / AhnLab V3). 실행기 명령에 쓴다
  std::string category;  // anticheat / thermal / ...
  Layer layer = Layer::Unknown;
  int stage = 0;         // 지원 범위 단계: 1 보안 프로그램, 2 드라이버·시스템, 3 하드웨어, 0 범위 밖
  bool in_focus = true;  // stage > 0

  double s_prior = 0, s_time = 0, s_coexist = 0, s_case = 0;  // 성분별 원점수
  double s_direct = 0;     // 직접 근거: 사고 기록이 이 대상을 짚었다 (근거 종류 "fault" 의 최댓값)
  double layer_gate = 1;   // 층 판정 보정 계수
  double locality_gate = 1;  // 정황 보정: 직접 근거를 가진 후보가 따로 있고 이 후보는 정황뿐이면 1보다 작다
  bool observed = false;     // 이번 일에서 관측된 근거가 있다 (사고 기록·이벤트·센서·탐지). false = 정황뿐인 후보
  double score = 0;        // 최종 점수
  double probability = 0;  // 후보들 사이에서 정규화한 확률
  double confidence = 0;   // 근거의 양과 수집 가용성으로 산출

  std::vector<Evidence> evidence;
  json::Value toJson(int tzOffsetMinutes) const;
};

// 스냅샷에서 후보를 만들고(공존·시간 상관 근거 포함) 점수를 매겨 내림차순으로 돌려준다.
std::vector<Candidate> buildCandidates(const Snapshot& s, const Rules& r, const LayerResult& layer);

// 이번 일에 쓸 '응답이 없던 창' 기록(hang_waits)이 스냅샷에 있는가 — 규칙 H1 이 읽는 것과 같은 행 (2026-12-04).
// 없으면 진단은 추가 관찰(follow_up.observe)로 "지금 그 창이 무엇을 기다리는지 읽기"를 청한다.
bool hungWindowRecorded(const Snapshot& s);

// id 로 후보를 찾는다. 없으면 -1
int findCandidate(const std::vector<Candidate>& list, const std::string& id);

}  // namespace ce
