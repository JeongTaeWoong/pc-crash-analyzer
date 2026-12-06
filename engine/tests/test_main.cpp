// [팀원용] 테스트 실행: ctest --test-dir build -C Release --output-on-failure
//   각 check(조건, "설명") 이 하나의 확인 항목이다. 코드를 고친 뒤 이 테스트가 모두 통과하는지 꼭 확인한다.
//   시나리오별 기대 결과(1순위가 무엇이어야 하는지 등)를 여기서 보면 엔진이 무엇을 해야 하는지 빨리 알 수 있다.

// test_main.cpp - 의존성 없는 간단한 assert 테스트
// 실행: ce_tests <data 디렉터리 경로>
#include <cmath>
#include <cstdio>
#include <iostream>
#include <string>
#include <vector>

#include "ce/bench.hpp"
#include "ce/engine.hpp"
#include "ce/feedback.hpp"
#include "ce/session.hpp"
#include "ce/signals.hpp"
#include "ce/tool.hpp"

using namespace ce;

namespace {

int g_failed = 0;
int g_passed = 0;
std::string g_data;

void check(bool cond, const std::string& name, const std::string& extra = "") {
  if (cond) {
    g_passed++;
    std::cout << "  [PASS] " << name << "\n";
  } else {
    g_failed++;
    std::cout << "  [FAIL] " << name << (extra.empty() ? "" : " :: " + extra) << "\n";
  }
}

json::Value loadJson(const std::string& name) {
  std::string err;
  json::Value v = json::Value::parseFile(g_data + "/samples/" + name, &err);
  if (!err.empty()) {
    std::cout << "  [FAIL] 파일 로드: " << name << " (" << err << ")\n";
    g_failed++;
  }
  return v;
}

Diagnosis diagnoseFile(const std::string& name, const ExecutionPolicy& policy) {
  std::vector<std::string> warn;
  const Snapshot s = parseSnapshot(loadJson(name), &warn);
  return diagnose(s, Rules::defaults(), EngineVersion::V1, policy, warn);
}

std::string topLabel(const Diagnosis& d) { return d.top() ? d.top()->label : "(없음)"; }

// 확인 순서 첫 단계의 점검 템플릿 id (없으면 빈 문자열)
std::string firstCheckTemplate(const Diagnosis& d) {
  return d.plan.steps.empty() ? "" : d.plan.steps[0].check.template_id;
}

// 확인 순서에 이 점검 템플릿이 들어 있는가
bool planUses(const Diagnosis& d, const std::string& templateId) {
  for (std::size_t i = 0; i < d.plan.steps.size(); i++) {
    if (d.plan.steps[i].check.template_id == templateId) return true;
  }
  return false;
}

// 후보 id 로 위치 찾기 (없으면 -1)
int candidateIndex(const Diagnosis& d, const std::string& id) {
  for (std::size_t i = 0; i < d.candidates.size(); i++) {
    if (d.candidates[i].id == id) return static_cast<int>(i);
  }
  return -1;
}

// ---------------------------------------------------------------- 기초

void testJson() {
  std::cout << "[json]\n";
  std::string err;
  json::Value v = json::Value::parse(R"({"a":1,"b":[1,2,{"c":"한글"}],"d":true,"e":null})", &err);
  check(err.empty(), "파싱 성공", err);
  check(v["a"].asInt() == 1, "숫자");
  check(v["b"].size() == 3, "배열 길이");
  check(v["b"][2]["c"].asString() == "한글", "UTF-8 문자열");
  check(v["d"].asBool(), "불린");
  check(v["e"].isNull(), "null");
  check(v["없는키"].isNull(), "없는 키는 null");

  json::Value round = json::Value::parse(v.dump(), &err);
  check(err.empty() && round["b"][2]["c"].asString() == "한글", "덤프 후 재파싱");

  json::Value bom = json::Value::parse("\xEF\xBB\xBF{\"x\":2}", &err);
  check(bom["x"].asInt() == 2, "UTF-8 BOM 허용(메모장 저장 파일)");

  long long ts = 0;
  check(json::parseIso8601("2026-10-16T14:32:10+09:00", &ts), "ISO8601 파싱");
  long long ts2 = 0;
  json::parseIso8601("2026-10-16T05:32:10Z", &ts2);
  check(ts == ts2, "시간대 오프셋 반영", std::to_string(ts) + " vs " + std::to_string(ts2));
  check(json::formatIso8601(ts, 540) == "2026-10-16T14:32:10+09:00", "한국 시간 표기",
        json::formatIso8601(ts, 540));
}

void testRules() {
  std::cout << "[rules]\n";
  const Rules d = Rules::defaults();
  check(!d.actions.empty() && !d.checks.empty() && !d.remedies.empty(), "기본 규칙 로드");
  check(d.scopes.size() == 3, "지원 범위 3단계 (보안 → 드라이버·시스템 → 하드웨어)");
  check(d.stageOf("anticheat") == 1 && d.stageOf("gpu_driver") == 2 && d.stageOf("memory") == 3,
        "카테고리별 단계");
  check(d.stageOf("overlay") == 0 && !d.inFocus("overlay") && d.inFocus("anticheat"),
        "일반 소프트웨어(오버레이)는 범위 밖");

  Rules fromFile;
  std::string err;
  check(Rules::load(g_data + "/rules.json", &fromFile, &err), "data/rules.json 로드", err);
  check(fromFile.toJson().dump() == d.toJson().dump(),
        "data/rules.json 과 내장 기본 규칙이 같음 (tools/gen_rules_default.py 실행 확인)");

  // 모든 점검·해결책이 실제로 있는 조치를 가리키는가
  bool allOk = true;
  for (std::size_t i = 0; i < d.checks.size(); i++) {
    if (d.findAction(d.checks[i].action) == nullptr) {
      allOk = false;
      std::cout << "    점검의 조치 없음: " << d.checks[i].id << "\n";
    }
  }
  for (std::size_t i = 0; i < d.remedies.size(); i++) {
    for (std::size_t k = 0; k < d.remedies[i].actions.size(); k++) {
      if (d.findAction(d.remedies[i].actions[k]) == nullptr) {
        allOk = false;
        std::cout << "    해결책의 조치 없음: " << d.remedies[i].id << "\n";
      }
    }
  }
  check(allOk, "점검·해결책 → 조치 참조 무결성");

  json::Value round = Rules::fromJson(d.toJson()).toJson();
  check(round.dump() == d.toJson().dump(), "규칙 JSON 왕복 변환");
}

// ---------------------------------------------------------------- 시나리오별 진단

void testScenarios() {
  ExecutionPolicy guide;
  {
    std::cout << "[s1] 안티치트 + 다른 게임 크래시 (1차 범위)\n";
    const Diagnosis d = diagnoseFile("s1_anticheat_crash.json", guide);
    check(d.layer.top == Layer::Software, "층 판정 = SW", toString(d.layer.top));
    check(d.top() && d.top()->category == "anticheat", "1순위 = 안티치트", topLabel(d));
    check(d.top() && d.top()->in_focus, "1순위가 1차 범위 안");
    check(!d.plan.steps.empty(), "확인 순서 생성");
    check(d.step_actions.size() == d.plan.steps.size(), "단계마다 실행 방식 결정");
    check(!d.skipped.empty(), "하드웨어 점검 생략 안내");
  }
  {
    std::cout << "[s2] 금융 키보드 보안모듈 + 입력 누락 (1차 범위)\n";
    const Diagnosis d = diagnoseFile("s2_finsec_input_loss.json", guide);
    check(d.top() && d.top()->category == "fin_security", "1순위 = 금융 보안모듈", topLabel(d));
    bool sawClass = false;
    for (std::size_t i = 0; i < d.candidates.size(); i++) {
      if (normalizeName(d.candidates[i].subject) == "kbdclass") sawClass = true;
    }
    check(!sawClass, "Windows 기본 kbdclass 는 후보에서 제외");
  }
  {
    std::cout << "[s3] 백신 오탐 격리 + 실행 불가 (1차 범위)\n";
    const Diagnosis d = diagnoseFile("s3_av_launch_fail.json", guide);
    check(d.top() && d.top()->category == "antivirus", "1순위 = 백신", topLabel(d));
    check(d.top() && containsNoCase(d.top()->label, "AhnLab"), "격리한 제품(AhnLab V3)을 지목",
          topLabel(d));
    bool selfCandidate = false;
    for (std::size_t i = 0; i < d.candidates.size(); i++) {
      if (sameSubject(d.candidates[i].subject, "IndieGame")) selfCandidate = true;
    }
    check(!selfCandidate, "대상 프로그램 자신의 업데이트는 충돌 후보가 아님");
    bool note = false;
    for (std::size_t i = 0; i < d.notes.size(); i++) {
      if (d.notes[i].find("대상 프로그램 자체") != std::string::npos) note = true;
    }
    check(note, "대상 프로그램 자체 변경은 노트로 안내");
  }
  {
    std::cout << "[s4] 모니터 유틸 + 깜빡임 (2차 범위)\n";
    const Diagnosis d = diagnoseFile("s4_display_util_flicker.json", guide);
    check(d.layer.top == Layer::Driver, "층 판정 = DRIVER", toString(d.layer.top));
    check(d.top() && d.top()->category == "display_util", "1순위 = 모니터 유틸", topLabel(d));
    check(d.top() && d.top()->stage == 2, "2차 범위(드라이버·시스템)로 표시");
  }
  {
    std::cout << "[s5] 과열 + 프레임 저하 (3차 범위)\n";
    const Diagnosis d = diagnoseFile("s5_thermal_fps_drop.json", guide);
    check(d.layer.top == Layer::Hardware, "층 판정 = HW", toString(d.layer.top));
    check(d.top() && d.top()->category == "thermal", "1순위 = 냉각", topLabel(d));
    check(d.top() && d.top()->stage == 3, "3차 범위(하드웨어)로 표시");
    check(firstCheckTemplate(d) == "fan_curve_test", "첫 점검 = 팬 속도 올려 재현(5분)",
          firstCheckTemplate(d));
  }
  {
    std::cout << "[s6] 수집기 MVP 신호만 있는 스냅샷 (모듈·이벤트·UpperFilters)\n";
    const Diagnosis d = diagnoseFile("s6_mvp_av_hook_crash.json", guide);
    check(d.top() && d.top()->category == "antivirus", "부분 수집으로도 1순위 = 백신 훅", topLabel(d));
    check(d.layer.confidence < 0.9, "수집 항목이 적어 층 신뢰도를 낮춤",
          percentText(d.layer.confidence));
    bool merged = true;
    int count = 0;
    for (std::size_t i = 0; i < d.candidates.size(); i++) {
      if (sameSubject(d.candidates[i].subject, "aswhook.dll")) count++;
    }
    if (count != 1) merged = false;
    check(merged, "오류 모듈과 로드 모듈이 같은 후보로 합쳐짐", std::to_string(count) + "건");
  }
  {
    std::cout << "[s12] 장시간 작업 중 느려짐 — 앱 메모리 증가 (수집기 v0.6 resource_trends, 2026-10-29)\n";
    const Diagnosis d = diagnoseFile("s12_slow_app_memory.json", guide);
    check(d.symptom == "slow", "증상 slow 를 읽음", d.symptom);
    check(d.top() && sameSubject(d.top()->subject, "Unity") && d.top()->category == "app_memory",
          "1순위 = 대상 프로그램 자체의 메모리 누적(app_memory, 분당 12MB, R² 0.97)", topLabel(d));
    // 플래너는 비용 가중이라 20초짜리 오버레이 점검이 먼저 올 수 있다 — 재시작 점검이 계획에 들어가는지만 본다
    bool restartPlanned = false;
    for (std::size_t i = 0; i < d.plan.steps.size(); i++) {
      if (d.plan.steps[i].check.template_id == "app_memory_restart_test") restartPlanned = true;
    }
    check(restartPlanned, "계획에 '저장 후 프로그램 재시작' 점검 포함(의심 프로그램 종료가 아님)");
    bool finsec = false;
    bool powerEvt = false;
    for (std::size_t i = 0; i < d.candidates.size(); i++) {
      if (d.candidates[i].category == "fin_security") finsec = true;
      if (d.candidates[i].category == "power") powerEvt = true;
    }
    check(finsec, "배경 CPU 13.9% 상주물(SignKoreaWD)이 금융보안 후보로 올라옴");
    check(powerEvt, "프로세서 속도 제한 이벤트(37)가 전원 후보 근거로 붙음");
  }
  {
    std::cout << "[live] LiveKernelEvent 0x141 은 앱 크래시가 아니라 디스플레이(TDR) 신호\n";
    EventItem lk;
    lk.id = 1001;
    lk.provider = "Windows Error Reporting";
    lk.subject = "LiveKernelEvent 0x141";
    check(!signals::isAppCrashEvent(lk), "라이브 커널 이벤트를 앱 크래시로 세지 않음");
    check(signals::isDisplayEvent(lk), "0x141 은 디스플레이 이벤트");
    lk.subject = "LiveKernelEvent 0x144";
    check(!signals::isDisplayEvent(lk), "0x144(USB3) 는 디스플레이 이벤트 아님");
    EventItem app;
    app.id = 1001;
    app.provider = "Windows Error Reporting";
    app.subject = "game.exe";
    check(signals::isAppCrashEvent(app), "일반 WER 1001 은 그대로 앱 크래시");
  }
  {
    std::cout << "[s12c] 같은 제품의 커널 드라이버 여러 개는 후보 하나 + 클린 부트는 대상 프로그램을 덮지 않음\n";
    json::Value v = loadJson("s12_slow_app_memory.json");
    json::Value drv = json::Value::makeArray();
    const char* names[] = {"AntiStealth_SafeTransaction", "asc_kbc_SafeTransaction", "ATamptNt_SafeTransaction"};
    for (int i = 0; i < 3; i++) {
      json::Value d = json::Value::makeObject();
      d.set("name", json::Value(names[i]));
      d.set("type", json::Value("kernel"));
      drv.push(d);
    }
    v.set("drivers", drv);
    std::vector<std::string> warn;
    const Snapshot s = parseSnapshot(v, &warn);
    const Diagnosis d = diagnose(s, Rules::defaults(), EngineVersion::V1, guide, warn);
    int ast = 0;
    for (std::size_t i = 0; i < d.candidates.size(); i++) {
      if (containsNoCase(d.candidates[i].label, "Safe Transaction")) ast++;
    }
    check(ast == 1, "AhnLab Safe Transaction 드라이버 3개 → 후보 1개", std::to_string(ast) + "건");
    bool cleanBootCoversApp = false;
    for (std::size_t i = 0; i < d.plan.steps.size(); i++) {
      if (d.plan.steps[i].check.template_id != "clean_boot") continue;
      for (std::size_t k = 0; k < d.plan.steps[i].check.covers.size(); k++) {
        if (d.plan.steps[i].check.covers[k].find("app_memory:") == 0) cleanBootCoversApp = true;
      }
    }
    check(!cleanBootCoversApp, "클린 부트 점검이 대상 프로그램 자체(app_memory)를 덮지 않음");
  }
  {
    std::cout << "[s12d] 느려짐인데 추세 근거가 없으면 '근거 부족' 경고 (10/29 빌드 반복 실험)\n";
    json::Value v = loadJson("s12_slow_app_memory.json");
    json::Value rt = json::Value::makeObject();
    rt.set("window_minutes", json::Value(60.0));
    rt.set("samples", json::Value(14.0));
    v.set("resource_trends", rt);
    json::Value ev = json::Value::makeArray();
    v.set("events", ev);
    std::vector<std::string> warn;
    const Snapshot s = parseSnapshot(v, &warn);
    const Diagnosis d = diagnose(s, Rules::defaults(), EngineVersion::V1, guide, warn);
    bool weak = false;
    for (std::size_t i = 0; i < d.warnings.size(); i++) {
      if (d.warnings[i].find("근거 부족") != std::string::npos) weak = true;
    }
    check(weak, "추세 근거 없는 느려짐 → '근거 부족' 경고");
    // 2026-12-03 낮: 같은 조건을 값으로도 내보낸다 (화면이 문장을 뒤지지 않도록)
    check(d.weak_evidence, "경고와 같은 조건의 값 weak_evidence 도 참");
    check(d.toJson()["weak_evidence"].asBool(false), "진단 JSON 에 weak_evidence: true");
    check(Rules::defaults().isAutoUpdateNoise("Microsoft GameInput"), "Microsoft Store 자동 업데이트도 노이즈 목록");
  }
  {
    // 2026-11-12 가상 머신 사례에서 나온 값 그대로: 60분 추세는 비어 있고(프로세스가 10분을 못 살았다),
    // 범인은 덤프 창 요약(resource_recent)에만 있다.
    std::cout << "[s14] 방금 켠 프로그램의 짧은 CPU 점유 — resource_recent (office1 cpu-hog 실측값)\n";
    json::Value v = loadJson("s12_slow_app_memory.json");
    json::Value rt = json::Value::makeObject();
    rt.set("window_minutes", json::Value(60.0));
    rt.set("samples", json::Value(2.0));
    v.set("resource_trends", rt);
    v.set("events", json::Value::makeArray());
    json::Value sym = v["symptom"];
    sym.set("target_process", json::Value(""));
    v.set("symptom", sym);
    json::Value rr = json::Value::makeObject();
    rr.set("window_seconds", json::Value(190.0));
    rr.set("samples", json::Value(20.0));
    rr.set("cpu_measurements", json::Value(6.0));
    rr.set("cpu_total_pct_avg", json::Value(48.8));
    rr.set("cpu_total_pct_max", json::Value(100.0));
    rr.set("commit_pct_last", json::Value(51.7));
    rr.set("commit_limit_mb", json::Value(5503.0));
    json::Value top = json::Value::makeArray();
    json::Value hog = json::Value::makeObject();
    hog.set("pid", json::Value(3280.0));
    hog.set("name", json::Value("faultlab"));
    hog.set("cpu_avg", json::Value(31.8));
    hog.set("cpu_max", json::Value(99.1));
    hog.set("measurements", json::Value(2.0));
    top.push(hog);
    json::Value av = json::Value::makeObject();  // 한 번 튄 백신 검사: 최대 20% 는 기준(50%)에 못 미친다
    av.set("pid", json::Value(3192.0));
    av.set("name", json::Value("msmpeng"));
    av.set("cpu_avg", json::Value(5.0));
    av.set("cpu_max", json::Value(20.6));
    av.set("measurements", json::Value(6.0));
    top.push(av);
    rr.set("top_cpu", top);
    v.set("resource_recent", rr);
    std::vector<std::string> warn;
    const Snapshot s = parseSnapshot(v, &warn);
    check(s.recent.available && s.recent.top_cpu.size() == 2 && s.recent.cpu_measurements == 6, "resource_recent 를 읽음");
    const Diagnosis d = diagnose(s, Rules::defaults(), EngineVersion::V1, guide, warn);
    check(d.top() && sameSubject(d.top()->subject, "faultlab"), "1순위 = CPU 를 차지한 프로세스", topLabel(d));
    bool avCpu = false;
    bool weak = false;
    for (std::size_t i = 0; i < d.candidates.size(); i++) {
      for (std::size_t k = 0; k < d.candidates[i].evidence.size(); k++) {
        if (containsNoCase(d.candidates[i].subject, "msmpeng") &&
            d.candidates[i].evidence[k].detail.find("CPU") != std::string::npos) {
          avCpu = true;
        }
      }
    }
    for (std::size_t i = 0; i < d.warnings.size(); i++) {
      if (d.warnings[i].find("근거 부족") != std::string::npos) weak = true;
    }
    check(!avCpu, "잠깐 20% 를 쓴 프로세스는 CPU 근거를 받지 않음");
    check(!weak, "근거가 있으므로 '근거 부족' 경고 없음");
    check(!d.weak_evidence && !d.toJson()["weak_evidence"].asBool(true), "근거가 있으면 weak_evidence 는 거짓");
  }
  {
    std::cout << "[s15] 메모리 압박 + 한 프로세스가 커밋 한도의 64% — resource_recent (design1 mem-pressure 실측값)\n";
    json::Value v = loadJson("s12_slow_app_memory.json");
    json::Value rt = json::Value::makeObject();
    rt.set("window_minutes", json::Value(60.0));
    rt.set("samples", json::Value(2.0));
    rt.set("commit_pct_now", json::Value(33.56));  // 분 단위 롤업은 문제 직전 값이었다
    v.set("resource_trends", rt);
    v.set("events", json::Value::makeArray());
    json::Value sym = v["symptom"];
    sym.set("target_process", json::Value(""));
    v.set("symptom", sym);
    json::Value rr = json::Value::makeObject();
    rr.set("window_seconds", json::Value(200.0));
    rr.set("cpu_measurements", json::Value(6.0));
    rr.set("commit_pct_last", json::Value(96.3));
    rr.set("commit_limit_mb", json::Value(11141.0));
    json::Value mem = json::Value::makeArray();
    json::Value big = json::Value::makeObject();
    big.set("pid", json::Value(9888.0));
    big.set("name", json::Value("FaultLab"));
    big.set("priv_mb_last", json::Value(7104.1));
    big.set("priv_mb_first", json::Value(5435.2));
    big.set("priv_mb_delta", json::Value(1668.9));
    big.set("seconds", json::Value(80.0));
    big.set("started_in_window", json::Value(true));
    mem.push(big);
    json::Value other = json::Value::makeObject();
    other.set("pid", json::Value(4100.0));
    other.set("name", json::Value("blender"));
    other.set("priv_mb_last", json::Value(501.5));
    mem.push(other);
    rr.set("top_memory", mem);
    v.set("resource_recent", rr);
    std::vector<std::string> warn;
    const Snapshot s = parseSnapshot(v, &warn);
    const Diagnosis d = diagnose(s, Rules::defaults(), EngineVersion::V1, guide, warn);
    check(d.top() && sameSubject(d.top()->subject, "FaultLab") && d.top()->category == "app_memory",
          "1순위 = 메모리를 쥔 프로세스(app_memory)", topLabel(d));

    // 같은 압박이라도 한 프로세스가 한도의 30% 를 넘지 않으면(여러 프로그램이 나눠 쓴 경우) 후보를 만들지 않는다
    json::Value small = json::Value::makeArray();
    json::Value chrome = json::Value::makeObject();
    chrome.set("pid", json::Value(100.0));
    chrome.set("name", json::Value("chrome"));
    chrome.set("priv_mb_last", json::Value(900.0));
    small.push(chrome);
    rr.set("top_memory", small);
    v.set("resource_recent", rr);
    const Snapshot s2 = parseSnapshot(v, &warn);
    const Diagnosis d2 = diagnose(s2, Rules::defaults(), EngineVersion::V1, guide, warn);
    bool chromeMem = false;
    for (std::size_t i = 0; i < d2.candidates.size(); i++) {
      if (d2.candidates[i].category == "app_memory" && sameSubject(d2.candidates[i].subject, "chrome")) chromeMem = true;
    }
    check(!chromeMem, "한도의 8% 를 쓰는 프로세스는 메모리 후보가 아님");

    // 2026-12-03 (나): 전체 커밋이 85% 에 못 미쳐도 한 프로세스가 혼자 한도의 절반 이상이면 올린다
    // (Windows 10 게스트 w10a mem-pressure 실측값: 전체 83.5%, FaultLab 7104.4MB / 한도 11137MB = 63.8%)
    rr.set("commit_pct_last", json::Value(83.5));
    rr.set("commit_limit_mb", json::Value(11137.0));
    rr.set("top_memory", mem);
    v.set("resource_recent", rr);
    const Snapshot s3 = parseSnapshot(v, &warn);
    const Diagnosis d3 = diagnose(s3, Rules::defaults(), EngineVersion::V1, guide, warn);
    check(d3.top() && sameSubject(d3.top()->subject, "FaultLab") && d3.top()->category == "app_memory",
          "전체 83.5% 라도 혼자 한도의 64% 를 쥔 프로세스가 1순위", topLabel(d3));
    // 전체가 85% 미만이고 가장 큰 프로세스가 절반에 못 미치면(35%) 예전처럼 후보가 아니다
    json::Value mid = json::Value::makeArray();
    json::Value editor = json::Value::makeObject();
    editor.set("pid", json::Value(200.0));
    editor.set("name", json::Value("editor"));
    editor.set("priv_mb_last", json::Value(3900.0));
    mid.push(editor);
    rr.set("top_memory", mid);
    v.set("resource_recent", rr);
    const Snapshot s4 = parseSnapshot(v, &warn);
    const Diagnosis d4 = diagnose(s4, Rules::defaults(), EngineVersion::V1, guide, warn);
    bool editorMem = false;
    for (std::size_t i = 0; i < d4.candidates.size(); i++) {
      if (d4.candidates[i].category == "app_memory" && sameSubject(d4.candidates[i].subject, "editor")) editorMem = true;
    }
    check(!editorMem, "전체 83.5% 에서 한도의 35% 를 쓰는 프로세스는 메모리 후보가 아님");

    // 2026-12-03 (다): 같은 이름의 프로세스 합계. office1 web-chrome-many-tabs 실측값(수집기 요약을 다시 계산):
    // 커밋 95.5%, 한도 8101MB, 프로세스별 1위는 백신 326.3MB, chrome 은 31개가 합쳐서 4333.3MB(가장 큰 하나 176.6MB).
    rr.set("commit_pct_last", json::Value(95.5));
    rr.set("commit_limit_mb", json::Value(8101.0));
    json::Value tabs = json::Value::makeArray();
    json::Value av = json::Value::makeObject();
    av.set("pid", json::Value(3688.0));
    av.set("name", json::Value("MsMpEng"));
    av.set("priv_mb_last", json::Value(326.3));
    tabs.push(av);
    json::Value tab = json::Value::makeObject();
    tab.set("pid", json::Value(6152.0));
    tab.set("name", json::Value("chrome"));
    tab.set("priv_mb_last", json::Value(176.6));
    tabs.push(tab);
    rr.set("top_memory", tabs);
    json::Value groups = json::Value::makeArray();
    json::Value grp = json::Value::makeObject();
    grp.set("name", json::Value("chrome"));
    grp.set("processes", json::Value(31.0));
    grp.set("priv_mb_sum_last", json::Value(4333.3));
    grp.set("priv_mb_sum_first", json::Value(0.0));
    grp.set("priv_mb_sum_delta", json::Value(4333.3));
    grp.set("priv_mb_largest", json::Value(176.6));
    groups.push(grp);
    rr.set("top_memory_by_name", groups);
    v.set("resource_recent", rr);
    const Snapshot s5 = parseSnapshot(v, &warn);
    const Diagnosis d5 = diagnose(s5, Rules::defaults(), EngineVersion::V1, guide, warn);
    check(d5.top() && equalsNoCase(d5.top()->subject, "chrome") && d5.top()->category == "app_memory",
          "프로세스 31개가 합쳐서 한도의 53% 를 쓰는 프로그램이 1순위", topLabel(d5));
    bool told31 = false;
    if (d5.top()) {
      for (std::size_t i = 0; i < d5.top()->evidence.size(); i++) {
        if (d5.top()->evidence[i].detail.find("31개가 합쳐서") != std::string::npos) told31 = true;
      }
    }
    check(told31, "근거에 프로세스 수와 합계를 적음");

    // 합계가 한도의 30% 에 못 미치면 후보가 아니다 (office1 busy-web-mem-pressure: chrome 15개 1293.5MB = 16%)
    grp.set("processes", json::Value(15.0));
    grp.set("priv_mb_sum_last", json::Value(1293.5));
    grp.set("priv_mb_sum_delta", json::Value(1293.5));
    json::Value groups2 = json::Value::makeArray();
    groups2.push(grp);
    rr.set("top_memory_by_name", groups2);
    v.set("resource_recent", rr);
    const Snapshot s6 = parseSnapshot(v, &warn);
    const Diagnosis d6 = diagnose(s6, Rules::defaults(), EngineVersion::V1, guide, warn);
    bool groupMem = false;
    for (std::size_t i = 0; i < d6.candidates.size(); i++) {
      if (d6.candidates[i].category == "app_memory" && equalsNoCase(d6.candidates[i].subject, "chrome")) groupMem = true;
    }
    check(!groupMem, "합계가 한도의 16% 인 프로그램은 메모리 후보가 아님");

    // (가)가 이미 같은 이름을 올렸으면 합계를 또 세지 않는다 (office1 web-chrome-tab-leak: 한 탭이 3354.9MB, 합계 3735.1MB, 한도 6900MB)
    rr.set("commit_pct_last", json::Value(92.9));
    rr.set("commit_limit_mb", json::Value(6900.0));
    json::Value leak = json::Value::makeArray();
    json::Value leakTab = json::Value::makeObject();
    leakTab.set("pid", json::Value(700.0));
    leakTab.set("name", json::Value("chrome"));
    leakTab.set("priv_mb_last", json::Value(3354.9));
    leak.push(leakTab);
    rr.set("top_memory", leak);
    grp.set("processes", json::Value(11.0));
    grp.set("priv_mb_sum_last", json::Value(3735.1));
    grp.set("priv_mb_sum_delta", json::Value(3735.1));
    grp.set("priv_mb_largest", json::Value(3354.9));
    json::Value groups3 = json::Value::makeArray();
    groups3.push(grp);
    rr.set("top_memory_by_name", groups3);
    v.set("resource_recent", rr);
    const Snapshot s7 = parseSnapshot(v, &warn);
    const Diagnosis d7 = diagnose(s7, Rules::defaults(), EngineVersion::V1, guide, warn);
    int summed = 0;
    for (std::size_t i = 0; i < d7.candidates.size(); i++) {
      for (std::size_t k = 0; k < d7.candidates[i].evidence.size(); k++) {
        if (d7.candidates[i].evidence[k].detail.find("합쳐서") != std::string::npos) summed++;
      }
    }
    check(d7.top() && equalsNoCase(d7.top()->subject, "chrome") && summed == 0,
          "한 프로세스가 이미 (가)로 올랐으면 같은 이름의 합계를 또 세지 않음", topLabel(d7));
  }
  {
    std::cout << "[s16] 디스크 포화 + 입출력 1위 프로세스 — resource_recent.disks (수집기 2026-11-12 추가 신호)\n";
    json::Value v = loadJson("s12_slow_app_memory.json");
    json::Value rt = json::Value::makeObject();
    rt.set("window_minutes", json::Value(60.0));
    rt.set("samples", json::Value(2.0));
    v.set("resource_trends", rt);
    v.set("events", json::Value::makeArray());
    json::Value sym = v["symptom"];
    sym.set("target_process", json::Value(""));
    v.set("symptom", sym);
    json::Value rr = json::Value::makeObject();
    rr.set("window_seconds", json::Value(300.0));
    rr.set("cpu_measurements", json::Value(10.0));
    rr.set("cpu_total_pct_max", json::Value(8.2));
    rr.set("commit_pct_last", json::Value(47.6));
    rr.set("commit_limit_mb", json::Value(5503.0));
    json::Value disks = json::Value::makeArray();
    json::Value c = json::Value::makeObject();
    c.set("name", json::Value("0 C:"));
    c.set("samples", json::Value(30.0));
    c.set("busy_pct_avg", json::Value(97.5));
    c.set("busy_pct_max", json::Value(100.0));
    c.set("latency_ms_avg", json::Value(85.0));
    disks.push(c);
    rr.set("disks", disks);
    json::Value io = json::Value::makeArray();
    json::Value w = json::Value::makeObject();
    w.set("pid", json::Value(4580.0));
    w.set("name", json::Value("backuptool"));
    w.set("io_mbps_avg", json::Value(12.5));
    w.set("io_mbps_max", json::Value(30.0));
    w.set("measurements", json::Value(10.0));
    io.push(w);
    rr.set("top_io", io);
    v.set("resource_recent", rr);
    std::vector<std::string> warn;
    const Snapshot s = parseSnapshot(v, &warn);
    const Diagnosis d = diagnose(s, Rules::defaults(), EngineVersion::V1, guide, warn);
    check(d.top() && sameSubject(d.top()->subject, "backuptool"), "1순위 = 디스크 입출력 1위 프로세스", topLabel(d));
    bool note = false;
    for (std::size_t i = 0; i < d.notes.size(); i++) {
      if (d.notes[i].find("0 C:") != std::string::npos) note = true;
    }
    check(note, "디스크가 계속 바빴다는 안내가 붙음");

    // 디스크가 한가하면(평균 20%) 입출력이 많아도 후보가 아니다 — 빠른 디스크에서의 큰 복사는 느려짐의 원인이 아니다
    c.set("busy_pct_avg", json::Value(20.0));
    json::Value idleDisks = json::Value::makeArray();
    idleDisks.push(c);
    rr.set("disks", idleDisks);
    v.set("resource_recent", rr);
    const Snapshot s2 = parseSnapshot(v, &warn);
    const Diagnosis d2 = diagnose(s2, Rules::defaults(), EngineVersion::V1, guide, warn);
    bool ioCand = false;
    for (std::size_t i = 0; i < d2.candidates.size(); i++) {
      if (sameSubject(d2.candidates[i].subject, "backuptool")) ioCand = true;
    }
    check(!ioCand, "디스크가 한가하면 입출력 1위 프로세스를 후보로 올리지 않음");

    // [s18] 2026-11-14 office2 disk-hog 실측값: 마킹 직전 1분만 포화 — 창 평균 44.1%, 90% 이상 표본 9개, 응답 최대 6.3초.
    std::cout << "[s18] 구간의 일부만 포화된 디스크 — busy_ge90_samples (수집기 2026-11-14 추가)\n";
    c.set("samples", json::Value(24.0));
    c.set("busy_pct_avg", json::Value(44.1));
    c.set("busy_ge90_samples", json::Value(9.0));
    c.set("latency_ms_avg", json::Value(293.06));
    c.set("latency_ms_max", json::Value(6271.68));
    json::Value partDisks = json::Value::makeArray();
    partDisks.push(c);
    rr.set("disks", partDisks);
    w.set("name", json::Value("invoiceexport"));
    w.set("io_mbps_avg", json::Value(3.87));
    w.set("io_mbps_max", json::Value(15.07));
    w.set("measurements", json::Value(3.0));
    json::Value partIo = json::Value::makeArray();
    partIo.push(w);
    rr.set("top_io", partIo);
    v.set("resource_recent", rr);
    const Snapshot s3 = parseSnapshot(v, &warn);
    const Diagnosis d3 = diagnose(s3, Rules::defaults(), EngineVersion::V1, guide, warn);
    check(d3.top() && sameSubject(d3.top()->subject, "invoiceexport"), "1순위 = 포화된 동안 입출력 1위 프로세스", topLabel(d3));
    bool partNote = false;
    for (std::size_t i = 0; i < d3.notes.size(); i++) {
      if (d3.notes[i].find("한동안") != std::string::npos) partNote = true;
    }
    check(partNote, "디스크가 한동안 포화였다는 안내가 붙음");

    // 같은 PC, 아무 문제 없음(office2 idle): 90% 이상 표본 1개 — 후보를 만들지 않는다
    c.set("busy_pct_avg", json::Value(7.6));
    c.set("busy_ge90_samples", json::Value(1.0));
    json::Value calmDisks = json::Value::makeArray();
    calmDisks.push(c);
    rr.set("disks", calmDisks);
    v.set("resource_recent", rr);
    const Snapshot s4 = parseSnapshot(v, &warn);
    const Diagnosis d4 = diagnose(s4, Rules::defaults(), EngineVersion::V1, guide, warn);
    bool calmCand = false;
    for (std::size_t i = 0; i < d4.candidates.size(); i++) {
      if (sameSubject(d4.candidates[i].subject, "invoiceexport")) calmCand = true;
    }
    check(!calmCand, "포화 표본이 1개뿐이면 후보로 올리지 않음");

    // 요약에 표본 수가 없는 예전 덤프(-1): (나)는 켜지지 않는다
    json::Value oldDisk = json::Value::makeObject();
    oldDisk.set("name", json::Value("0 C:"));
    oldDisk.set("samples", json::Value(24.0));
    oldDisk.set("busy_pct_avg", json::Value(44.1));
    oldDisk.set("busy_pct_max", json::Value(100.0));
    json::Value oldDisks = json::Value::makeArray();
    oldDisks.push(oldDisk);
    rr.set("disks", oldDisks);
    v.set("resource_recent", rr);
    const Snapshot s5 = parseSnapshot(v, &warn);
    const Diagnosis d5 = diagnose(s5, Rules::defaults(), EngineVersion::V1, guide, warn);
    bool oldCand = false;
    for (std::size_t i = 0; i < d5.candidates.size(); i++) {
      if (sameSubject(d5.candidates[i].subject, "invoiceexport")) oldCand = true;
    }
    check(!oldCand, "표본 수 항목이 없는 예전 요약에서는 평균 기준만 쓴다");

    // [s18c] 2026-12-06 video1 disk-hog 실측값: 빠른 가상 디스크라 포화되지 않았다 — 바쁨 창 평균 22.7%, 최대 63%, 90% 이상 표본 0.
    //        프로그램은 잡힌 두 번의 측정에서 평균 1,678MB/s, 디스크 처리량은 창 평균 338 · 마킹 무렵 904MB/s.
    std::cout << "[s18c] 포화되지 않은 디스크 + 한 프로세스의 큰 입출력 — D2 (다) (2026-12-06)\n";
    json::Value fast = json::Value::makeObject();
    fast.set("name", json::Value("0 C:"));
    fast.set("samples", json::Value(19.0));
    fast.set("busy_pct_avg", json::Value(22.7));
    fast.set("busy_pct_max", json::Value(63.0));
    fast.set("busy_ge90_samples", json::Value(0.0));
    fast.set("latency_ms_avg", json::Value(0.7));
    fast.set("latency_ms_max", json::Value(3.9));
    fast.set("mbps_avg", json::Value(338.29));
    fast.set("mbps_recent", json::Value(904.23));
    json::Value fastDisks = json::Value::makeArray();
    fastDisks.push(fast);
    rr.set("disks", fastDisks);
    rr.set("cpu_measurements", json::Value(6.0));
    json::Value hog = json::Value::makeObject();
    hog.set("pid", json::Value(5224.0));
    hog.set("name", json::Value("mediaindexer"));
    hog.set("io_mbps_avg", json::Value(559.33));
    hog.set("io_mbps_avg_active", json::Value(1677.99));
    hog.set("io_mbps_max", json::Value(1849.82));
    hog.set("measurements", json::Value(2.0));
    json::Value hogIo = json::Value::makeArray();
    hogIo.push(hog);
    rr.set("top_io", hogIo);
    v.set("resource_recent", rr);
    const Snapshot s6 = parseSnapshot(v, &warn);
    const Diagnosis d6 = diagnose(s6, Rules::defaults(), EngineVersion::V1, guide, warn);
    check(d6.top() && sameSubject(d6.top()->subject, "mediaindexer"), "1순위 = 디스크를 초당 1.6GB 로 쓴 프로세스", topLabel(d6));
    bool saysNotSaturated = false;
    double hogStrength = 0;
    for (std::size_t i = 0; i < d6.candidates.size(); i++) {
      if (!sameSubject(d6.candidates[i].subject, "mediaindexer")) continue;
      for (std::size_t k = 0; k < d6.candidates[i].evidence.size(); k++) {
        if (d6.candidates[i].evidence[k].detail.find("포화되지 않았습니다") != std::string::npos) {
          saysNotSaturated = true;
          hogStrength = d6.candidates[i].evidence[k].contribution;
        }
      }
    }
    check(saysNotSaturated, "근거 문장이 '포화되지 않았다'는 것을 숨기지 않음");
    check(hogStrength > 0.5 && hogStrength < 0.6, "세기는 상주 프로그램의 사전 가중치(0.5)보다 위, 포화(0.6)보다 아래");
    bool weakWarn = false;
    for (std::size_t i = 0; i < d6.warnings.size(); i++) {
      if (d6.warnings[i].find("느려짐 근거 부족") != std::string::npos) weakWarn = true;
    }
    check(!weakWarn, "관측된 근거가 생겼으므로 '설치 이력만으로 본 추정'이라는 경고는 붙지 않음");

    // io_mbps_avg_active 가 없는 요약: 창 평균 × 전체 측정 수 / 잡힌 측정 수로 셈한다 (559.33 × 6 / 2 = 1,678)
    json::Value hogOld = json::Value::makeObject();
    hogOld.set("pid", json::Value(5224.0));
    hogOld.set("name", json::Value("mediaindexer"));
    hogOld.set("io_mbps_avg", json::Value(559.33));
    hogOld.set("io_mbps_max", json::Value(1849.82));
    hogOld.set("measurements", json::Value(2.0));
    json::Value hogOldIo = json::Value::makeArray();
    hogOldIo.push(hogOld);
    rr.set("top_io", hogOldIo);
    v.set("resource_recent", rr);
    const Snapshot s7 = parseSnapshot(v, &warn);
    const Diagnosis d7b = diagnose(s7, Rules::defaults(), EngineVersion::V1, guide, warn);
    check(d7b.top() && sameSubject(d7b.top()->subject, "mediaindexer"), "잡힌 동안의 평균이 없는 요약에서도 같은 결과", topLabel(d7b));

    // 같은 PC 의 다른 사고(video1 mem-leak-mid 12/6): 검사 중인 Defender 가 11번의 측정 내내 평균 129.7MB/s, 디스크 처리량 118MB/s
    // — 개발용 195건에서 범인이 아닌 프로세스의 가장 큰 값. (다)에 걸리지 않아야 한다.
    json::Value av = json::Value::makeObject();
    av.set("pid", json::Value(3976.0));
    av.set("name", json::Value("msmpeng"));
    av.set("io_mbps_avg", json::Value(129.7));
    av.set("io_mbps_avg_active", json::Value(129.7));
    av.set("io_mbps_max", json::Value(186.9));
    av.set("measurements", json::Value(11.0));
    json::Value avIo = json::Value::makeArray();
    avIo.push(av);
    rr.set("top_io", avIo);
    rr.set("cpu_measurements", json::Value(11.0));
    fast.set("busy_pct_avg", json::Value(56.3));
    fast.set("busy_pct_max", json::Value(93.1));
    fast.set("busy_ge90_samples", json::Value(1.0));
    fast.set("mbps_avg", json::Value(118.48));
    fast.set("mbps_recent", json::Value(68.98));
    json::Value avDisks = json::Value::makeArray();
    avDisks.push(fast);
    rr.set("disks", avDisks);
    v.set("resource_recent", rr);
    const Snapshot s8 = parseSnapshot(v, &warn);
    const Diagnosis d8 = diagnose(s8, Rules::defaults(), EngineVersion::V1, guide, warn);
    bool avIoEvidence = false;
    for (std::size_t i = 0; i < d8.candidates.size(); i++) {
      for (std::size_t k = 0; k < d8.candidates[i].evidence.size(); k++) {
        if (d8.candidates[i].evidence[k].detail.find("MB/s 로 읽고 썼습니다") != std::string::npos) avIoEvidence = true;
      }
    }
    check(!avIoEvidence, "검사 중인 백신의 입출력(평균 130MB/s)은 이 근거가 되지 않음");

    // 프로세스의 입출력은 컸지만 디스크는 그만큼 움직이지 않았다(캐시에 있는 파일 읽기 · 네트워크 · 파이프): 디스크 문제가 아니다
    rr.set("top_io", hogIo);
    rr.set("cpu_measurements", json::Value(6.0));
    fast.set("busy_pct_avg", json::Value(3.0));
    fast.set("busy_pct_max", json::Value(12.0));
    fast.set("busy_ge90_samples", json::Value(0.0));
    fast.set("mbps_avg", json::Value(4.2));
    fast.set("mbps_recent", json::Value(6.5));
    json::Value quietDisks = json::Value::makeArray();
    quietDisks.push(fast);
    rr.set("disks", quietDisks);
    v.set("resource_recent", rr);
    const Snapshot s9 = parseSnapshot(v, &warn);
    const Diagnosis d9 = diagnose(s9, Rules::defaults(), EngineVersion::V1, guide, warn);
    bool notDisk = false;
    for (std::size_t i = 0; i < d9.candidates.size(); i++) {
      if (sameSubject(d9.candidates[i].subject, "mediaindexer")) notDisk = true;
    }
    check(!notDisk, "디스크의 처리량이 따라오지 않은 입출력은 디스크 근거로 올리지 않음");
  }
  {
    // 2026-11-13 두 번째 세션의 값 그대로. (가) 13분 동안 평균 65% 를 쓴 프로그램 옆에서 백신이 평균 23% 를 썼다:
    // 둘이 같은 세기의 근거를 받아 백신이 1순위가 됐었다. (나) 마킹 45초 전에 켜진 프로그램은 5분 창 평균이 15.9% 로 묽어진다.
    std::cout << "[s17] CPU 근거의 세기는 쓴 만큼 — resource_recent (office1 cpu-hog-long, office2 cpu-hog 실측값)\n";
    json::Value v = loadJson("s12_slow_app_memory.json");
    json::Value rt = json::Value::makeObject();
    rt.set("window_minutes", json::Value(60.0));
    rt.set("samples", json::Value(2.0));
    v.set("resource_trends", rt);
    v.set("events", json::Value::makeArray());
    json::Value sym = v["symptom"];
    sym.set("target_process", json::Value(""));
    v.set("symptom", sym);
    json::Value secu = json::Value::makeObject();
    json::Value rtav = json::Value::makeArray();
    rtav.push(json::Value("Windows Defender"));
    secu.set("realtime_av", rtav);
    v.set("security", secu);
    json::Value rr = json::Value::makeObject();
    rr.set("window_seconds", json::Value(320.0));
    rr.set("cpu_measurements", json::Value(11.0));
    rr.set("cpu_total_pct_max", json::Value(100.0));
    rr.set("commit_pct_last", json::Value(63.8));
    rr.set("commit_limit_mb", json::Value(5503.0));
    json::Value top = json::Value::makeArray();
    json::Value hog = json::Value::makeObject();
    hog.set("pid", json::Value(5416.0));
    hog.set("name", json::Value("faultlab"));
    hog.set("cpu_avg", json::Value(65.2));
    hog.set("cpu_max", json::Value(99.5));
    hog.set("measurements", json::Value(11.0));
    top.push(hog);
    json::Value av = json::Value::makeObject();
    av.set("pid", json::Value(3604.0));
    av.set("name", json::Value("msmpeng"));
    av.set("cpu_avg", json::Value(23.3));
    av.set("cpu_max", json::Value(65.7));
    av.set("measurements", json::Value(10.0));
    top.push(av);
    rr.set("top_cpu", top);
    v.set("resource_recent", rr);
    std::vector<std::string> warn;
    const Snapshot s = parseSnapshot(v, &warn);
    const Diagnosis d = diagnose(s, Rules::defaults(), EngineVersion::V1, guide, warn);
    check(d.top() && sameSubject(d.top()->subject, "faultlab"), "(가) 1순위 = 더 많이 쓴 프로세스 (백신이 아님)", topLabel(d));

    json::Value top2 = json::Value::makeArray();
    json::Value late = json::Value::makeObject();
    late.set("pid", json::Value(700.0));
    late.set("name", json::Value("faultlab"));
    late.set("cpu_avg", json::Value(14.0));   // 12회 가운데 3회만 잡혔다: 잡힌 동안 평균 56%
    late.set("cpu_max", json::Value(92.6));
    late.set("measurements", json::Value(3.0));
    top2.push(late);
    rr.set("cpu_measurements", json::Value(12.0));
    rr.set("top_cpu", top2);
    v.set("resource_recent", rr);
    const Snapshot s2 = parseSnapshot(v, &warn);
    const Diagnosis d2 = diagnose(s2, Rules::defaults(), EngineVersion::V1, guide, warn);
    check(d2.top() && sameSubject(d2.top()->subject, "faultlab"), "(나) 마킹 직전에 켜져 창 평균이 묽어진 프로세스도 1순위", topLabel(d2));
  }
  {
    // 2026-11-15 실험실 office1 의 값 그대로: Blender 5.1.0 이 켜진 지 5초 만에 종료 코드 11 로 꺼졌다. Windows 크래시
    // 이벤트가 없어서 이 규칙 전에는 후보에 Blender 가 없었고, Windows 기본 필터 드라이버만 6% 씩 나열됐다.
    std::cout << "[s19] 크래시 기록 없이 꺼진 프로그램 — process_exits (office1 real-blender-bgscene 실측값)\n";
    json::Value v = loadJson("s19_silent_exit.json");
    std::vector<std::string> warn;
    const Snapshot s = parseSnapshot(v, &warn);
    check(s.process_exits.size() == 4 && s.process_exits[0].is_target && s.process_exits[0].code == 11 &&
              s.process_exits[0].lived_sec == 5,
          "process_exits 를 읽음");
    const Diagnosis d = diagnose(s, Rules::defaults(), EngineVersion::V1, guide, warn);
    check(d.top() && sameSubject(d.top()->subject, "blender.exe"), "1순위 = 지목된 프로그램 자체", topLabel(d));
    bool noise = false;
    for (std::size_t i = 0; i < d.candidates.size(); i++) {
      if (containsNoCase(d.candidates[i].subject, "backgroundTaskHost") || containsNoCase(d.candidates[i].subject, "soffice")) noise = true;
    }
    check(!noise, "평소에도 0 아닌 코드로 끝나는 다른 프로그램은 후보가 아님");

    // 오류 모듈이 기록된 크래시에서는 끼어들지 않는다: 플러그인 DLL 이 원인일 때 본체가 DLL 과 경쟁하면 안 된다
    json::Value sym = v["symptom"];
    json::Value fm = json::Value::makeArray();
    fm.push(json::Value("srnbarcode64.dll"));
    sym.set("faulting_modules", fm);
    v.set("symptom", sym);
    const Snapshot s2 = parseSnapshot(v, &warn);
    const Diagnosis d2 = diagnose(s2, Rules::defaults(), EngineVersion::V1, guide, warn);
    // (2026-11-17: 꺼진 프로그램 자신은 이제 항상 후보다 — 그래서 '후보에 없음'이 아니라 '종료 코드를 근거로 쓰지 않음'과
    //  'DLL 이 본체보다 앞섬'을 본다)
    bool exitUsed = false;
    int selfAt = -1;
    int dllAt = -1;
    for (std::size_t i = 0; i < d2.candidates.size(); i++) {
      if (sameSubject(d2.candidates[i].subject, "srnbarcode64.dll")) dllAt = static_cast<int>(i);
      if (!sameSubject(d2.candidates[i].subject, "blender.exe")) continue;
      selfAt = static_cast<int>(i);
      for (std::size_t k = 0; k < d2.candidates[i].evidence.size(); k++) {
        if (d2.candidates[i].evidence[k].detail.find("종료 코드") != std::string::npos) exitUsed = true;
      }
    }
    check(!exitUsed, "오류 모듈이 기록돼 있으면 종료 코드로 본체를 후보에 올리지 않음");
    check(dllAt == 0 && selfAt > dllAt, "오류 모듈인 DLL 이 1순위이고 본체는 그 뒤", topLabel(d2));

    // 0 으로 끝났으면 근거가 아니다
    sym.set("faulting_modules", json::Value::makeArray());
    v.set("symptom", sym);
    json::Value px = json::Value::makeObject();
    json::Value rows = json::Value::makeArray();
    json::Value row = json::Value::makeObject();
    row.set("name", json::Value("blender.exe"));
    row.set("exit_code", json::Value(0.0));
    row.set("count", json::Value(1.0));
    row.set("sec_before_mark", json::Value(2.0));
    row.set("is_target", json::Value(true));
    rows.push(row);
    px.set("rows", rows);
    v.set("process_exits", px);
    const Snapshot s3 = parseSnapshot(v, &warn);
    const Diagnosis d3 = diagnose(s3, Rules::defaults(), EngineVersion::V1, guide, warn);
    bool zero = false;
    for (std::size_t i = 0; i < d3.candidates.size(); i++) {
      if (!sameSubject(d3.candidates[i].subject, "blender.exe")) continue;
      for (std::size_t k = 0; k < d3.candidates[i].evidence.size(); k++) {
        if (d3.candidates[i].evidence[k].detail.find("종료 코드") != std::string::npos) zero = true;
      }
    }
    check(!zero, "종료 코드 0 은 근거가 아님");

    // Windows 예외 코드로 끝난 경우(0xC0000005)는 근거 문구에 그 사실이 들어간다
    row.set("exit_code", json::Value(3221225477.0));
    json::Value rows2 = json::Value::makeArray();
    rows2.push(row);
    px.set("rows", rows2);
    v.set("process_exits", px);
    const Snapshot s4 = parseSnapshot(v, &warn);
    const Diagnosis d4 = diagnose(s4, Rules::defaults(), EngineVersion::V1, guide, warn);
    bool said = false;
    if (d4.top()) {
      for (std::size_t k = 0; k < d4.top()->evidence.size(); k++) {
        if (d4.top()->evidence[k].detail.find("0xC0000005") != std::string::npos) said = true;
      }
    }
    check(d4.top() && sameSubject(d4.top()->subject, "blender.exe") && said, "예외 코드로 끝난 프로그램이 1순위, 근거에 코드 표기", topLabel(d4));

    // 2026-12-03: 아는 코드는 뜻을 함께 적는다 (ntstatus.h 의 이름, Chromium 의 메모리 부족 코드)
    bool meant = false;
    if (d4.top()) {
      for (std::size_t k = 0; k < d4.top()->evidence.size(); k++) {
        if (d4.top()->evidence[k].detail.find("접근 위반") != std::string::npos) meant = true;
      }
    }
    check(meant, "0xC0000005 근거에 '접근 위반'이 적힘");
    row.set("exit_code", json::Value(3758096392.0));  // 0xE0000008
    json::Value rows3 = json::Value::makeArray();
    rows3.push(row);
    px.set("rows", rows3);
    v.set("process_exits", px);
    json::Value rr = json::Value::makeObject();
    rr.set("window_seconds", json::Value(300.0));
    rr.set("cpu_measurements", json::Value(10.0));
    rr.set("commit_pct_last", json::Value(28.6));
    rr.set("commit_limit_mb", json::Value(10111.0));
    json::Value cpuTop = json::Value::makeArray();
    json::Value tab = json::Value::makeObject();
    tab.set("pid", json::Value(4316.0));
    tab.set("name", json::Value("blender"));
    tab.set("cpu_avg", json::Value(2.9));
    tab.set("cpu_max", json::Value(28.6));
    tab.set("measurements", json::Value(1.0));
    tab.set("priv_mb_last", json::Value(4336.8));
    cpuTop.push(tab);
    rr.set("top_cpu", cpuTop);
    v.set("resource_recent", rr);
    const Snapshot s5 = parseSnapshot(v, &warn);
    const Diagnosis d5 = diagnose(s5, Rules::defaults(), EngineVersion::V1, guide, warn);
    bool oom = false;
    bool size = false;
    bool windowsCode = false;
    for (std::size_t i = 0; i < d5.candidates.size(); i++) {
      if (!sameSubject(d5.candidates[i].subject, "blender.exe")) continue;
      for (std::size_t k = 0; k < d5.candidates[i].evidence.size(); k++) {
        const std::string& t = d5.candidates[i].evidence[k].detail;
        if (t.find("0xE0000008") == std::string::npos) continue;
        if (t.find("Out of Memory") != std::string::npos) oom = true;
        if (t.find("4.2GB") != std::string::npos) size = true;
        if (t.find("Windows 예외 코드") != std::string::npos) windowsCode = true;
      }
    }
    check(oom && !windowsCode, "0xE0000008 은 Windows 예외 코드가 아니라 Chromium 의 메모리 부족 코드로 적힘");
    check(size, "같은 이름의 프로세스가 쓰던 메모리(4.2GB)를 함께 적음");
  }
  {
    // 2026-12-03 웹 사례: Chrome 탭이 멈췄을 때 chrome.exe 와 Chrome 의 자기 DLL 이 33% 로 같은 순위였다.
    std::cout << "[s21] 프로그램의 자기 부품은 '끼어든 모듈' 후보가 아니다 (office1 web-chrome-tab-hang 의 모듈 목록)\n";
    json::Value v = loadJson("s19_silent_exit.json");
    json::Value sym = v["symptom"];
    sym.set("type", json::Value("freeze"));
    sym.set("target_process", json::Value("chrome.exe"));
    sym.set("faulting_modules", json::Value::makeArray());
    v.set("symptom", sym);
    v.set("process_exits", json::Value::makeObject());
    json::Value mods = json::Value::makeArray();
    const char* rowsOf[][4] = {
        {"chrome.exe", "C:\\Program Files\\Google\\Chrome\\Application\\chrome.exe", "Google LLC", ""},
        {"chrome_elf.dll", "C:\\Program Files\\Google\\Chrome\\Application\\158.0.8127.89\\chrome_elf.dll", "Google LLC", ""},
        {"optimization_guide_internal.dll", "C:\\Program Files\\Google\\Chrome\\Application\\158.0.8127.89\\optimization_guide_internal.dll", "Google LLC", ""},
        {"googleupdatehelper.dll", "C:\\Program Files (x86)\\Google\\Update\\googleupdatehelper.dll", "Google LLC", ""},
        {"nxkeyhook64.dll", "C:\\Program Files\\SecureKey\\nxkeyhook64.dll", "Some Security Co., Ltd.", ""},
        {"noname.dll", "C:\\Program Files\\Google\\Chrome\\Application\\158.0.8127.89\\noname.dll", "", ""},
    };
    for (std::size_t i = 0; i < 6; i++) {
      json::Value m = json::Value::makeObject();
      m.set("process", json::Value("chrome.exe"));
      m.set("name", json::Value(rowsOf[i][0]));
      m.set("path", json::Value(rowsOf[i][1]));
      if (rowsOf[i][2][0]) m.set("company", json::Value(rowsOf[i][2]));
      m.set("microsoft_signed", json::Value(false));
      mods.push(m);
    }
    v.set("modules", mods);
    std::vector<std::string> warn;
    const Snapshot s = parseSnapshot(v, &warn);
    check(signals::isOwnComponent(s, s.modules[1]) && signals::isOwnComponent(s, s.modules[2]), "같은 제조사 + 본체 폴더 아래 = 자기 부품");
    check(!signals::isOwnComponent(s, s.modules[0]), "본체 자신은 부품이 아님(대상 그 자체)");
    check(!signals::isOwnComponent(s, s.modules[3]), "같은 제조사라도 본체 폴더 밖이면 부품이 아님");
    check(!signals::isOwnComponent(s, s.modules[4]), "다른 제조사의 모듈은 부품이 아님");
    check(!signals::isOwnComponent(s, s.modules[5]), "제조사 표기가 없으면 부품으로 보지 않음");
    const Diagnosis d = diagnose(s, Rules::defaults(), EngineVersion::V1, guide, warn);
    bool own = false;
    bool injected = false;
    bool five = false;
    for (std::size_t i = 0; i < d.candidates.size(); i++) {
      // 이름이 정확히 같은 것만 센다: sameSubject 는 부분 일치라 "chrome_elf" 가 "chrome" 과도 맞는다
      if (equalsNoCase(d.candidates[i].subject, "chrome_elf.dll") || equalsNoCase(d.candidates[i].subject, "optimization_guide_internal.dll")) own = true;
      if (equalsNoCase(d.candidates[i].subject, "nxkeyhook64.dll")) injected = true;
    }
    for (std::size_t i = 0; i < d.layer.evidence.size(); i++) {
      if (d.layer.evidence[i].detail.find("서드파티 모듈 3개") != std::string::npos) five = true;
    }
    check(!own, "자기 부품은 후보에 없음");
    check(injected, "다른 제조사가 끼워 넣은 모듈은 그대로 후보");
    check(five, "층 판정은 끼어든 모듈만 센다 (6개 가운데 본체 1 + 자기 부품 2 를 뺀 3개)");

    // 제조사 표기의 첫 낱말이 같으면 같은 제조사 (office1 web-firefox-tab-hang 의 모듈 목록: 본체는 Mozilla Corporation,
    // xul.dll 등은 Mozilla Foundation — 이름 전체 비교로는 본체와 부품 12개가 8% 씩 나눠 가졌다)
    json::Value fsym = v["symptom"];
    fsym.set("target_process", json::Value("firefox.exe"));
    v.set("symptom", fsym);
    json::Value fmods = json::Value::makeArray();
    const char* ff[][3] = {
        {"firefox.exe", "C:\\Program Files\\Mozilla Firefox\\firefox.exe", "Mozilla Corporation"},
        {"xul.dll", "C:\\Program Files\\Mozilla Firefox\\xul.dll", "Mozilla Foundation"},
        {"marshal.dll", "C:\\Program Files\\Mozilla Firefox\\marshal.dll", ""},
        {"openhook.dll", "C:\\Program Files\\Mozilla Firefox\\openhook.dll", "Open Tools"},
    };
    for (std::size_t i = 0; i < 4; i++) {
      json::Value m = json::Value::makeObject();
      m.set("process", json::Value("firefox.exe"));
      m.set("name", json::Value(ff[i][0]));
      m.set("path", json::Value(ff[i][1]));
      if (ff[i][2][0]) m.set("company", json::Value(ff[i][2]));
      m.set("microsoft_signed", json::Value(false));
      fmods.push(m);
    }
    v.set("modules", fmods);
    std::vector<std::string> warnF;
    const Snapshot sf = parseSnapshot(v, &warnF);
    check(signals::isOwnComponent(sf, sf.modules[1]), "첫 낱말이 같은 제조사(Mozilla Corporation / Mozilla Foundation)는 자기 부품");
    check(!signals::isOwnComponent(sf, sf.modules[2]) && !signals::isOwnComponent(sf, sf.modules[3]),
          "제조사 표기가 없거나 다른 제조사면 같은 폴더라도 부품이 아님");
    fsym.set("target_process", json::Value("chrome.exe"));
    v.set("symptom", fsym);
    v.set("modules", mods);

    // 이름이 깨진 필터 항목(수집기의 fltmc 제목 줄 결함으로 생긴 기록)은 드라이버로 읽지 않는다
    json::Value drvs = json::Value::makeArray();
    json::Value bad = json::Value::makeObject();
    bad.set("name", json::Value("\xEF\xBF\xBD\xEF\xBF\xBD\xEF\xBF\xBD\xEF\xBF\xBD"));
    bad.set("type", json::Value("kernel_filter"));
    drvs.push(bad);
    json::Value good = json::Value::makeObject();
    good.set("name", json::Value("TSFltDrv"));
    good.set("type", json::Value("kernel_filter"));
    drvs.push(good);
    v.set("drivers", drvs);
    std::vector<std::string> warn2;
    const Snapshot sb = parseSnapshot(v, &warn2);
    bool told = false;
    for (std::size_t i = 0; i < warn2.size(); i++) {
      if (warn2[i].find("깨진") != std::string::npos) told = true;
    }
    check(sb.drivers.size() == 1 && sb.drivers[0].name == "TSFltDrv" && told, "이름이 깨진 필터는 건너뛰고 경고로 알림");
  }
  {
    // 2026-12-03 웹 사례: 멈춘 Chrome 탭의 프로세스가 2코어 게스트에서 평균 42.6%·마지막 49.3% (코어 하나 = 50%)
    std::cout << "[s22] 응답 없음 + 그 프로그램의 프로세스 하나가 코어 하나를 계속 씀 (office1 web-chrome-tab-hang 실측값)\n";
    json::Value v = loadJson("s19_silent_exit.json");
    json::Value sym = v["symptom"];
    sym.set("type", json::Value("freeze"));
    sym.set("target_process", json::Value("chrome.exe"));
    sym.set("faulting_modules", json::Value::makeArray());
    v.set("symptom", sym);
    v.set("process_exits", json::Value::makeObject());
    json::Value mods = json::Value::makeArray();
    json::Value mainMod = json::Value::makeObject();
    mainMod.set("process", json::Value("chrome.exe"));
    mainMod.set("name", json::Value("chrome.exe"));
    mainMod.set("path", json::Value("C:\\Program Files\\Google\\Chrome\\Application\\chrome.exe"));
    mainMod.set("company", json::Value("Google LLC"));
    mainMod.set("microsoft_signed", json::Value(false));
    mods.push(mainMod);
    v.set("modules", mods);
    json::Value rr = json::Value::makeObject();
    rr.set("window_seconds", json::Value(240.0));
    rr.set("cpu_measurements", json::Value(8.0));
    rr.set("cpu_total_pct_max", json::Value(75.0));
    json::Value cpu = json::Value::makeArray();
    json::Value tab = json::Value::makeObject();
    tab.set("pid", json::Value(10220.0));
    tab.set("name", json::Value("chrome"));
    tab.set("cpu_avg", json::Value(10.65));  // 측정 8회 중 2회에 잡힘: 잡힌 동안 평균 42.6%
    tab.set("cpu_max", json::Value(49.3));
    tab.set("cpu_last", json::Value(49.3));
    tab.set("measurements", json::Value(2.0));
    cpu.push(tab);
    rr.set("top_cpu", cpu);
    v.set("resource_recent", rr);
    const auto busyEvidence = [&](const json::Value& snap) {
      std::vector<std::string> w;
      const Snapshot s = parseSnapshot(snap, &w);
      const Diagnosis d = diagnose(s, Rules::defaults(), EngineVersion::V1, guide, w);
      for (std::size_t i = 0; i < d.candidates.size(); i++) {
        if (!equalsNoCase(d.candidates[i].subject, "chrome.exe")) continue;
        for (std::size_t k = 0; k < d.candidates[i].evidence.size(); k++) {
          if (d.candidates[i].evidence[k].detail.find("코어 하나를 계속") != std::string::npos) return true;
        }
      }
      return false;
    };
    check(!busyEvidence(v), "코어 수를 모르는 기록(수집기 12/3 이전)에서는 이 근거를 만들지 않음");
    json::Value host = json::Value::makeObject();
    host.set("os", json::Value("Windows 10.0.26300.0"));
    host.set("logical_cpus", json::Value(2.0));
    v.set("host", host);
    check(busyEvidence(v), "2코어에서 평균 42.6%·마지막 49.3% = 코어 하나 → 근거로 적음");
    host.set("logical_cpus", json::Value(16.0));
    v.set("host", host);
    check(!busyEvidence(v), "16코어에서 같은 값은 코어 일곱 개 분량 — '하나'가 아니므로 근거가 아님");
    host.set("logical_cpus", json::Value(2.0));
    v.set("host", host);
    tab.set("cpu_last", json::Value());
    json::Value cpu2 = json::Value::makeArray();
    cpu2.push(tab);
    rr.set("top_cpu", cpu2);
    v.set("resource_recent", rr);
    check(!busyEvidence(v), "표시하던 순간에는 이미 CPU 목록에 없던 프로세스는 근거가 아님");
    sym.set("type", json::Value("slow"));
    v.set("symptom", sym);
    cpu2 = json::Value::makeArray();
    tab.set("cpu_last", json::Value(49.3));
    cpu2.push(tab);
    rr.set("top_cpu", cpu2);
    v.set("resource_recent", rr);
    check(!busyEvidence(v), "증상이 '느려짐'이면 이 규칙은 해당 없음");

    // 12/3 오후 Firefox 탭 멈춤 2회차: 멈추기 전부터 잡혀 있던 프로세스 — 0.4 · 22.2 · 48.5 · 48.9% (잡힌 동안 평균 30.0%)
    sym.set("type", json::Value("freeze"));
    v.set("symptom", sym);
    const auto withTab = [&](double avg, int measurements, double last, double prev) {
      json::Value t2 = tab;
      t2.set("cpu_avg", json::Value(avg));
      t2.set("measurements", json::Value((double)measurements));
      t2.set("cpu_last", json::Value(last));
      if (prev >= 0) t2.set("cpu_prev", json::Value(prev));
      json::Value list = json::Value::makeArray();
      list.push(t2);
      rr.set("top_cpu", list);
      v.set("resource_recent", rr);
    };
    withTab(15.0, 4, 48.9, -1);  // 측정 8회 중 4회: 잡힌 동안 평균 30.0% = 코어 하나의 60%
    check(!busyEvidence(v), "평균이 묽고 앞 측정 값이 없는 기록(수집기 12/3 오전까지)은 전과 같이 근거 없음");
    withTab(15.0, 4, 48.9, 48.5);
    check(busyEvidence(v), "평균은 묽어도 마지막 두 측정이 연달아 코어 하나(48.5%·48.9%) → 근거로 적음");
    {
      std::vector<std::string> w;
      const Snapshot s = parseSnapshot(v, &w);
      const Diagnosis d = diagnose(s, Rules::defaults(), EngineVersion::V1, guide, w);
      bool saysTwo = false, saysAvg = false;
      for (std::size_t i = 0; i < d.candidates.size(); i++) {
        for (std::size_t k = 0; k < d.candidates[i].evidence.size(); k++) {
          const std::string& det = d.candidates[i].evidence[k].detail;
          if (det.find("코어 하나를 계속") == std::string::npos) continue;
          if (det.find("마지막 두 번의 측정") != std::string::npos && det.find("48.5%") != std::string::npos) saysTwo = true;
          if (det.find("평균 30.0%") != std::string::npos) saysAvg = true;
        }
      }
      check(saysTwo && !saysAvg, "이때 문장은 본 만큼만 말함: '마지막 두 번의 측정 약 1분, 48.5% · 48.9%' (묽은 평균을 적지 않음)");
    }
    withTab(15.0, 4, 48.9, 22.2);
    check(!busyEvidence(v), "마지막 한 번만 코어 하나이고 앞 측정은 22.2% → '계속'이라 할 수 없어 근거 없음");
    withTab(15.0, 4, 22.2, 48.5);
    check(!busyEvidence(v), "앞 측정만 코어 하나이고 표시하던 순간에는 내려와 있었으면 근거 없음");
  }
  {
    // 2026-12-04: 프로그램 '안'에서 끝나지 않는 작업 (app_busy). 실험실 office1-web-edge-ext-cpu 실측값:
    // 확장 프로그램 프로세스(pid 10364)가 2코어에서 15.3 · 44.1 · 47.9 · 46.1%. 고치기 전 1순위는 백신(45~52%), Edge 는 후보에 없었다.
    std::cout << "[s25] 프로그램 안에서 끝나지 않는 작업 — 느려짐 E4 · 응답 없음 E3 의 후보 범주 (office1 web-edge-ext-cpu 실측값)\n";
    json::Value base = loadJson("s19_silent_exit.json");
    base.set("process_exits", json::Value::makeObject());
    base.set("modules", json::Value::makeArray());
    const auto build = [&](const char* symptom, const char* target, int cpus, const char* procName, const char* role,
                           double prev, double last) {
      json::Value v = base;
      json::Value sym = v["symptom"];
      sym.set("type", json::Value(symptom));
      sym.set("target_process", json::Value(target));
      sym.set("scope", json::Value(target[0] ? "single_app" : "unknown"));
      sym.set("faulting_modules", json::Value::makeArray());
      v.set("symptom", sym);
      json::Value host = json::Value::makeObject();
      host.set("os", json::Value("Windows 10.0.26300.0"));
      if (cpus > 0) host.set("logical_cpus", json::Value((double)cpus));
      v.set("host", host);
      json::Value rr = json::Value::makeObject();
      rr.set("window_seconds", json::Value(210.0));
      rr.set("cpu_measurements", json::Value(7.0));
      rr.set("cpu_total_pct_max", json::Value(71.9));
      json::Value cpu = json::Value::makeArray();
      json::Value row = json::Value::makeObject();
      row.set("pid", json::Value(10364.0));
      row.set("name", json::Value(procName));
      row.set("cpu_avg", json::Value(21.9));
      row.set("cpu_max", json::Value(47.9));
      row.set("cpu_last", json::Value(last));
      if (prev >= 0) row.set("cpu_prev", json::Value(prev));
      row.set("measurements", json::Value(4.0));
      if (role[0]) row.set("role", json::Value(role));
      row.set("started_sec_before_mark", json::Value(96.0));
      cpu.push(row);
      json::Value av = json::Value::makeObject();
      av.set("pid", json::Value(3724.0));
      av.set("name", json::Value("msmpeng"));
      av.set("cpu_avg", json::Value(6.1));
      av.set("cpu_max", json::Value(17.5));
      av.set("cpu_last", json::Value(6.4));
      av.set("cpu_prev", json::Value(0.4));
      av.set("measurements", json::Value(7.0));
      cpu.push(av);
      rr.set("top_cpu", cpu);
      v.set("resource_recent", rr);
      return v;
    };
    const auto run = [&](const json::Value& snap) {
      std::vector<std::string> w;
      const Snapshot s = parseSnapshot(snap, &w);
      return diagnose(s, Rules::defaults(), EngineVersion::V1, guide, w);
    };
    const auto busyCount = [&](const Diagnosis& d) {
      int n = 0;
      for (std::size_t i = 0; i < d.candidates.size(); i++) {
        if (d.candidates[i].category == "app_busy") n++;
      }
      return n;
    };

    // (1) 지목 없는 느려짐 + 종류 표시가 확장 프로그램
    Diagnosis d = run(build("slow", "", 2, "msedge", "renderer+extension", 47.9, 46.1));
    check(d.top() && d.top()->category == "app_busy" && equalsNoCase(d.top()->subject, "msedge"),
          "지목이 없어도 확장 프로그램 프로세스가 코어 하나를 계속 쓰면 1순위 = 그 프로그램(app_busy)", topLabel(d));
    check(d.top() && d.top()->label.find("확장 프로그램") != std::string::npos, "표시명이 탭이 아니라 확장 프로그램이라고 말함", topLabel(d));
    bool saysPid = false;
    if (d.top()) {
      for (std::size_t k = 0; k < d.top()->evidence.size(); k++) {
        const std::string& det = d.top()->evidence[k].detail;
        if (det.find("pid 10364") != std::string::npos && det.find("코어 2개") != std::string::npos && det.find("96초 전") != std::string::npos) saysPid = true;
      }
    }
    check(saysPid, "근거에 프로세스 번호·켜진 때·코어 수를 적음 (브라우저 작업 관리자에서 같은 줄을 찾을 수 있게)");
    check(!d.plan.steps.empty() && d.plan.steps[0].check.template_id == "app_busy_inspect",
          "첫 점검 = 프로그램 안에서 CPU 를 쓰는 것 찾아 끄기 ('의심 프로그램 종료'가 아님)",
          d.plan.steps.empty() ? "" : d.plan.steps[0].check.template_id);

    // (2) 지목한 프로그램, 종류 표시 없음 (수집기 12/3 판의 기록)
    d = run(build("slow", "msedge.exe", 2, "msedge", "", 47.9, 46.1));
    check(d.top() && d.top()->category == "app_busy" && equalsNoCase(d.top()->subject, "msedge.exe") && busyCount(d) == 1,
          "지목한 프로그램의 프로세스가 코어 하나를 계속 쓰면 종류 표시가 없어도 1순위", topLabel(d));

    // (3) 걸리지 않아야 하는 것들
    d = run(build("slow", "", 2, "msedge", "renderer+extension", 15.3, 46.1));
    check(busyCount(d) == 0, "앞 측정이 코어 하나에 못 미치면(15.3%) '계속'이 아니므로 근거 없음");
    d = run(build("slow", "", 0, "msedge", "renderer+extension", 47.9, 46.1));
    check(busyCount(d) == 0, "코어 수를 모르는 기록에서는 만들지 않음");
    d = run(build("slow", "", 2, "worker", "", 47.9, 46.1));
    check(busyCount(d) == 0, "지목도 종류 표시도 없는 다른 프로세스는 이 규칙이 아님 (E2 의 몫)");
    d = run(build("slow", "", 2, "svchost", "service/WSearch", 47.9, 46.1));
    check(busyCount(d) == 0, "서비스 그릇(svchost)은 '프로그램 안의 자식 프로세스'가 아님");
    d = run(build("none", "", 2, "msedge", "renderer+extension", 47.9, 46.1));
    check(busyCount(d) == 0, "증상이 없는 기록(상태 점검)에서는 만들지 않음");

    // (4) 코어가 많은 PC: 코어 하나는 전체의 12.5% — 후보는 되지만 근거는 약하다
    d = run(build("slow", "", 8, "msedge", "renderer", 12.4, 12.1));
    double w8 = -1, w2 = -1;
    for (std::size_t i = 0; i < d.candidates.size(); i++) {
      if (d.candidates[i].category == "app_busy") w8 = d.candidates[i].s_coexist;
    }
    d = run(build("slow", "", 2, "msedge", "renderer", 47.9, 46.1));
    for (std::size_t i = 0; i < d.candidates.size(); i++) {
      if (d.candidates[i].category == "app_busy") w2 = d.candidates[i].s_coexist;
    }
    check(w8 > 0 && w2 > w8, "8코어의 코어 하나(12%)는 2코어의 코어 하나(46%)보다 약한 근거", std::to_string(w8) + " / " + std::to_string(w2));

    // (4') 지목이 없어도, 표시한 순간 화면 맨 앞에 있던 프로그램이면 정황이 하나 더 붙는다 (규칙 F1, 2026-12-04)
    {
      const auto withFront = [](json::Value v, const char* process, int inFrontSec, int readSec) {
        json::Value at = json::Value::makeObject();
        at.set("process", json::Value(process));
        at.set("in_front_sec", json::Value((double)inFrontSec));
        at.set("read_sec_before_mark", json::Value((double)readSec));
        json::Value fg = json::Value::makeObject();
        fg.set("at_mark", at);
        v.set("foreground", fg);
        return v;
      };
      const auto busy = [](const Diagnosis& x) -> const Candidate* {
        for (std::size_t i = 0; i < x.candidates.size(); i++) {
          if (x.candidates[i].category == "app_busy") return &x.candidates[i];
        }
        return nullptr;
      };
      const auto saysFront = [](const Candidate* c) {
        if (!c) return false;
        for (std::size_t k = 0; k < c->evidence.size(); k++) {
          if (c->evidence[k].detail.find("화면 맨 앞에 있던 프로그램") != std::string::npos) return true;
        }
        return false;
      };
      const json::Value eight = build("slow", "", 8, "msedge", "renderer+extension", 12.4, 12.1);
      const Diagnosis plain = run(eight);
      const Diagnosis front = run(withFront(eight, "msedge", 130, 2));
      check(busy(plain) && busy(front) && saysFront(busy(front)) && !saysFront(busy(plain)) && busy(front)->probability > busy(plain)->probability,
            "8코어 · 지목 없음: 그 프로그램이 표시 전 130초 동안 맨 앞에 있었으면 후보의 확률이 오른다",
            busy(plain) && busy(front) ? std::to_string(busy(plain)->probability) + " -> " + std::to_string(busy(front)->probability) : "");
      check(front.top() && front.top()->category == "app_busy", "그 결과 1순위 = 그 프로그램(app_busy)", topLabel(front));
      check(!saysFront(busy(run(withFront(eight, "powershell", 130, 2)))), "다른 프로그램이 앞에 있었으면 붙지 않음");
      check(!saysFront(busy(run(withFront(eight, "msedge", 10, 2)))), "방금 앞으로 온 창(10초)은 '쓰던 프로그램'으로 보지 않음");
      check(!saysFront(busy(run(withFront(eight, "msedge", 130, 40)))), "마지막으로 읽은 때가 표시 40초 전이면 쓰지 않음");
      const Diagnosis named = run(withFront(build("slow", "msedge.exe", 8, "msedge", "renderer+extension", 12.4, 12.1), "msedge", 130, 2));
      check(busy(named) && !saysFront(busy(named)), "지목이 있으면 지목이 근거다 — 앞에 있었다는 정황을 겹쳐 세지 않음");
      bool told = false;
      const Diagnosis weak = run(withFront(build("slow", "", 8, "worker", "", 3.0, 3.0), "notepad", 60, 4));
      for (std::size_t i = 0; i < weak.follow_up.checked.size(); i++) told = told || weak.follow_up.checked[i].find("맨 앞에 있던 프로그램: notepad") != std::string::npos;
      check(!weak.weak_evidence || told, "약한 진단의 '확인한 것'에 맨 앞에 있던 프로그램이 들어감");
    }

    // (4'') 어느 확장인지: 기본은 읽지 않고, 확장 프로세스가 원인 후보면 "확장 목록 읽기(허락 필요)"를 청한다 (2026-12-04, handoff 7절 13번)
    {
      const auto extObs = [](const Diagnosis& x) -> const Observation* {
        for (std::size_t i = 0; i < x.follow_up.observe.size(); i++) {
          if (x.follow_up.observe[i].id == "observe_browser_extensions") return &x.follow_up.observe[i];
        }
        return nullptr;
      };
      const auto noteHas = [](const Diagnosis& x, const char* text) {
        for (std::size_t i = 0; i < x.notes.size(); i++) {
          if (x.notes[i].find(text) != std::string::npos) return true;
        }
        return false;
      };
      const json::Value ext = build("slow", "", 2, "msedge", "renderer+extension", 47.9, 46.1);
      const Diagnosis asked = run(ext);
      const Observation* o = extObs(asked);
      check(o && o->automation == "observe:browser_extensions:edge" && o->level == 0 && o->needs_permission,
            "확장 프로세스가 1순위면 '확장 목록 읽기'를 허락이 필요한 수준 0 관찰로 청함 (msedge → edge)", o ? o->automation : "(없음)");
      check(asked.toJson().dump().find("\"needs_permission\": true") != std::string::npos, "진단 JSON 에 needs_permission 이 나감");
      check(!extObs(run(build("slow", "", 2, "msedge", "renderer", 47.9, 46.1))), "탭(확장 아님)이면 청하지 않음");
      check(!extObs(run(build("slow", "", 2, "firefox", "contentproc/extension", 47.9, 46.1))), "Firefox 의 확장은 목록을 읽을 줄 모르므로 청하지 않음");

      json::Value withList = ext;
      withList.set("browser_extensions", json::Value::parse(
          "{\"browsers\":[{\"browser\":\"edge\",\"status\":\"ok\",\"profiles\":[{\"profile\":\"Default\",\"extensions\":["
          "{\"id\":\"a\",\"name\":\"CPU Hog Lab\",\"enabled\":true,\"location\":\"command_line\",\"days_before_mark\":0.2},"
          "{\"id\":\"b\",\"name\":\"Dark Mode\",\"enabled\":true,\"location\":\"store\",\"days_before_mark\":64.0},"
          "{\"id\":\"c\",\"name\":\"Coupon Helper\",\"enabled\":false,\"location\":\"store\",\"days_before_mark\":2.0}]}]}],"
          "\"observed_after_mark\":{\"browser\":\"edge\",\"allowed_by_user\":true}}"));
      const Diagnosis listed = run(withList);
      check(!extObs(listed), "목록이 이미 있으면 다시 청하지 않음");
      check(noteHas(listed, "하나입니다: CPU Hog Lab (edge, 0.2일 전)") && noteHas(listed, "이것부터 꺼 보세요"),
            "14일 안에 설치·갱신된 켜진 확장이 하나면 그 이름과 '먼저 꺼 볼 것'을 적음 (꺼진 확장 · 64일 전 것은 빼고)");
      check(asked.top() && listed.top() && std::fabs(asked.top()->probability - listed.top()->probability) < 1e-12,
            "목록은 순위 · 확률을 바꾸지 않음 (안내 문장만)");
      json::Value oldOnly = ext;
      oldOnly.set("browser_extensions", json::Value::parse(
          "{\"browsers\":[{\"browser\":\"edge\",\"status\":\"ok\",\"profiles\":[{\"profile\":\"Default\",\"extensions\":["
          "{\"id\":\"b\",\"name\":\"Dark Mode\",\"enabled\":true,\"location\":\"store\",\"days_before_mark\":64.0}]}]}]}"));
      check(noteHas(run(oldOnly), "14일 안에 설치·갱신된 확장은 없습니다"), "최근 것이 없으면 그렇다고 적음");
      // 12/4 11:30 게스트(office1-web-edge-ext-cpu-ask): 실제 Edge 프로필에 설치 시각이 없었다 — "최근 것 없음"이 아니라 그 확장을 따로 적는다
      json::Value noTime = ext;
      noTime.set("browser_extensions", json::Value::parse(
          "{\"browsers\":[{\"browser\":\"edge\",\"status\":\"ok\",\"profiles\":[{\"profile\":\"Default\",\"extensions\":["
          "{\"id\":\"g\",\"name\":\"Google Docs Offline\",\"enabled\":false,\"location\":\"external\",\"days_before_mark\":null},"
          "{\"id\":\"p\",\"name\":\"Page Helper\",\"enabled\":true,\"location\":\"command_line\",\"days_before_mark\":null}]}]}]}"));
      const Diagnosis nt = run(noTime);
      check(noteHas(nt, "설치 시각이 프로필에 남지 않은 켜진 확장이 1개") && noteHas(nt, "Page Helper (명령줄로 올림)") && !noteHas(nt, "Google Docs Offline") &&
            !noteHas(nt, "14일 안에 설치·갱신된 확장은 없습니다"),
            "설치 시각을 모르는 켜진 확장은 이름과 출처를 적고, 꺼진 것은 빼고, '최근 것 없음'으로 말하지 않음");
      // 응답 없는 창의 관찰(허락 필요 없음)은 예전 모양 그대로
      const Diagnosis hungAsk = run(build("freeze", "chrome.exe", 2, "worker", "", 3.0, 3.0));
      bool hungPlain = true;
      for (std::size_t i = 0; i < hungAsk.follow_up.observe.size(); i++) hungPlain = hungPlain && !hungAsk.follow_up.observe[i].needs_permission;
      check(hungPlain, "응답 없는 창의 관찰에는 허락 표시가 붙지 않음");
    }

    // (5) 응답 없음(E3)도 같은 후보로: 본체가 other_sw('의심 프로그램 종료')로 한 번 더 오르지 않는다
    json::Value hang = build("freeze", "chrome.exe", 2, "chrome", "renderer", 48.5, 48.9);
    json::Value mods = json::Value::makeArray();
    json::Value mainMod = json::Value::makeObject();
    mainMod.set("process", json::Value("chrome.exe"));
    mainMod.set("name", json::Value("chrome.exe"));
    mainMod.set("path", json::Value("C:\\Program Files\\Google\\Chrome\\Application\\chrome.exe"));
    mainMod.set("company", json::Value("Google LLC"));
    mainMod.set("microsoft_signed", json::Value(false));
    mods.push(mainMod);
    hang.set("modules", mods);
    d = run(hang);
    int chromeCands = 0;
    for (std::size_t i = 0; i < d.candidates.size(); i++) {
      if (sameSubject(d.candidates[i].subject, "chrome.exe")) chromeCands++;
    }
    check(d.top() && d.top()->category == "app_busy" && chromeCands == 1, "멈춘 탭: 1순위 = 그 브라우저(app_busy), 본체가 두 후보로 나뉘지 않음", topLabel(d));
    check(d.top() && d.top()->label.find("탭") != std::string::npos, "표시명이 탭이라고 말함", topLabel(d));
    check(!d.plan.steps.empty() && d.plan.steps[0].check.template_id == "app_busy_inspect",
          "멈춤의 첫 점검도 '프로그램 안에서 CPU 를 쓰는 것 찾아 끄기'", d.plan.steps.empty() ? "" : d.plan.steps[0].check.template_id);
  }
  {
    // 2026-12-04: 응답 없는 창의 대기 사슬 (H1). 사슬의 꼴은 이 PC 에서 FaultLab hang-wait 세 종류로 본 것 — 이름·PID 는 지어낸 값.
    std::cout << "[s26] 멈춘 창의 대기 사슬 — 기다리던 상대가 원인 후보 (H1)\n";
    json::Value base = loadJson("s19_silent_exit.json");
    base.set("process_exits", json::Value::makeObject());
    base.set("modules", json::Value::makeArray());
    const auto node = [](const char* kind, const char* status, int pid, const char* process, const char* object) {
      json::Value n = json::Value::makeObject();
      n.set("kind", json::Value(kind));
      n.set("status", json::Value(status));
      if (pid > 0) n.set("pid", json::Value((double)pid));
      if (process[0]) n.set("process", json::Value(process));
      if (object[0]) n.set("object", json::Value(object));
      return n;
    };
    const auto window = [](const char* process, int pid, int hungSec, int lastSeen, const json::Value& chain, bool cycle) {
      json::Value w = json::Value::makeObject();
      w.set("process", json::Value(process));
      w.set("pid", json::Value((double)pid));
      w.set("first_seen_sec_before_mark", json::Value((double)(hungSec + lastSeen)));
      w.set("last_seen_sec_before_mark", json::Value((double)lastSeen));
      w.set("hung_sec", json::Value((double)hungSec));
      w.set("observations", json::Value(3.0));
      w.set("state", json::Value("hung"));
      if (chain.isArray()) {
        w.set("chain", chain);
        w.set("cycle", json::Value(cycle));
      } else {
        w.set("chain_status", json::Value("unavailable: 오류 5"));
      }
      return w;
    };
    const auto snap = [&](const char* symptom, const char* target, const std::vector<json::Value>& windows) {
      json::Value v = base;
      json::Value sym = v["symptom"];
      sym.set("type", json::Value(symptom));
      sym.set("target_process", json::Value(target));
      sym.set("scope", json::Value(target[0] ? "single_app" : "unknown"));
      sym.set("faulting_modules", json::Value::makeArray());
      v.set("symptom", sym);
      json::Value hw = json::Value::makeObject();
      json::Value rows = json::Value::makeArray();
      for (std::size_t i = 0; i < windows.size(); i++) rows.push(windows[i]);
      hw.set("windows", rows);
      v.set("hang_waits", hw);
      return v;
    };
    const auto run = [&](const json::Value& v) {
      std::vector<std::string> w;
      const Snapshot s = parseSnapshot(v, &w);
      return diagnose(s, Rules::defaults(), EngineVersion::V1, guide, w);
    };
    const auto find = [&](const Diagnosis& d, const char* category, const char* subject) -> const Candidate* {
      for (std::size_t i = 0; i < d.candidates.size(); i++) {
        if (d.candidates[i].category == category && equalsNoCase(d.candidates[i].subject, subject)) return &d.candidates[i];
      }
      return nullptr;
    };
    const auto says = [](const Candidate* c, const char* words) {
      if (!c) return false;
      for (std::size_t k = 0; k < c->evidence.size(); k++) {
        if (c->evidence[k].detail.find(words) != std::string::npos) return true;
      }
      return false;
    };
    const auto chainOf = [](const std::vector<json::Value>& nodes) {
      json::Value a = json::Value::makeArray();
      for (std::size_t i = 0; i < nodes.size(); i++) a.push(nodes[i]);
      return a;
    };

    // (1) 다른 프로그램의 창에 보낸 메시지의 답을 기다림
    const json::Value msg = chainOf({node("thread", "blocked", 4242, "ThumbCacheBuilder", ""), node("send-message", "owned", 0, "", ""),
                                     node("thread", "blocked", 5151, "PrintQueueHelper", "")});
    Diagnosis d = run(snap("freeze", "ThumbCacheBuilder.exe", {window("ThumbCacheBuilder", 4242, 42, 3, msg, false)}));
    check(d.top() && d.top()->category == "wait_other" && equalsNoCase(d.top()->subject, "PrintQueueHelper"),
          "멈춘 프로그램이 다른 프로그램의 답을 기다렸으면 1순위 = 그 상대(wait_other)", topLabel(d));
    check(d.top() && d.top()->observed && !d.weak_evidence, "기록이 짚은 후보다: 관측 근거 있음, '근거 약함' 아님");
    check(says(d.top(), "창에 보낸 메시지의 답을") && says(d.top(), "pid 5151"), "근거가 무엇을 기다렸는지와 상대의 pid 를 말함");
    check(says(d.top(), "상대 스레드도 무언가를 기다리며"), "상대 스레드의 상태(서 있음)도 적음");
    check(!d.plan.steps.empty() && d.plan.steps[0].check.template_id == "wait_partner_release",
          "첫 점검 = '기다리던 상대 프로그램을 끝내고 풀리는지 보기'", d.plan.steps.empty() ? "" : d.plan.steps[0].check.template_id);
    {
      const Candidate* self = find(d, "app_self", "ThumbCacheBuilder.exe");
      check(self && self->probability < d.top()->probability, "멈춘 프로그램 자신은 후보에 남되 상대보다 아래");
    }

    // (2) 프로세스 종료 대기 · 이름 있는 잠금
    const json::Value pw = chainOf({node("thread", "blocked", 4242, "ThumbCacheBuilder", ""), node("process-wait", "owned", 0, "", ""),
                                    node("thread", "pid-only", 5151, "PrintQueueHelper", "")});
    d = run(snap("freeze", "ThumbCacheBuilder.exe", {window("ThumbCacheBuilder", 4242, 30, 2, pw, false)}));
    check(d.top() && d.top()->category == "wait_other" && says(d.top(), "프로세스가 끝나기를"), "프로세스 종료 대기도 같은 후보", topLabel(d));
    const json::Value mx = chainOf({node("thread", "blocked", 4242, "ThumbCacheBuilder", ""),
                                    node("mutex", "owned", 0, "", "\\Sessions\\1\\BaseNamedObjects\\PrintQueueHelper.SingleInstance"),
                                    node("thread", "blocked", 5151, "PrintQueueHelper", "")});
    d = run(snap("freeze", "ThumbCacheBuilder.exe", {window("ThumbCacheBuilder", 4242, 30, 2, mx, false)}));
    check(d.top() && d.top()->category == "wait_other" && says(d.top(), "PrintQueueHelper.SingleInstance"), "잠금 대기는 잠금의 이름까지 적음", topLabel(d));

    // (3') 칸이 하나뿐이어도 창 스레드의 상태를 읽었으면 갈린다 (규칙 H2, 2026-12-04)
    {
      const auto withThread = [&](const char* state, const char* reason, int count, const char* state2, const char* reason2, int count2) {
        json::Value w = window("ThumbCacheBuilder", 4242, 30, 2, chainOf({node("thread", "blocked", 4242, "ThumbCacheBuilder", "")}), false);
        json::Value seen = json::Value::makeArray();
        const auto one = [](const char* st, const char* rs, int n) {
          json::Value o = json::Value::makeObject();
          o.set("state", json::Value(st));
          if (rs[0]) o.set("wait_reason", json::Value(rs));
          o.set("count", json::Value((double)n));
          return o;
        };
        seen.push(one(state, reason, count));
        if (count2 > 0) seen.push(one(state2, reason2, count2));
        w.set("thread_seen", seen);
        return w;
      };
      Diagnosis h2 = run(snap("freeze", "ThumbCacheBuilder.exe", {withThread("Wait", "ExecutionDelay", 3, "Running", "", 1)}));
      check(h2.top() && h2.top()->category == "app_self" && h2.top()->observed && !h2.weak_evidence,
            "창 스레드가 스스로 잠들어 있었으면(ExecutionDelay) 1순위 = 프로그램 자체, 관측 근거 있음", topLabel(h2));
      check(says(h2.top(), "스스로 잠들어 있었습니다"), "근거가 '스스로 잠들어 있었다'고 말함");
      check(h2.follow_up.empty(), "약한 진단이 아니므로 follow_up 없음");
      h2 = run(snap("freeze", "ThumbCacheBuilder.exe", {withThread("Running", "", 3, "Ready", "", 1)}));
      check(h2.top() && h2.top()->category == "app_self" && h2.top()->observed && says(h2.top(), "계속 실행 중이었습니다"),
            "창 스레드가 실행 중이었으면 1순위 = 프로그램 자체(긴 계산·반복)", topLabel(h2));
      h2 = run(snap("freeze", "ThumbCacheBuilder.exe", {withThread("Wait", "UserRequest", 4, "", "", 0)}));
      check(h2.weak_evidence && says(find(h2, "app_self", "ThumbCacheBuilder.exe"), "대기 이유 UserRequest"),
            "그 밖의 대기 이유는 적기만 하고 주장하지 않음 — 여전히 약한 진단", topLabel(h2));
      // 상대가 있는 사슬이면 스레드 상태보다 사슬이 먼저다
      json::Value both = window("ThumbCacheBuilder", 4242, 42, 3, msg, false);
      json::Value seen = json::Value::makeArray();
      json::Value o = json::Value::makeObject();
      o.set("state", json::Value("Wait"));
      o.set("wait_reason", json::Value("UserRequest"));
      o.set("count", json::Value(4.0));
      seen.push(o);
      both.set("thread_seen", seen);
      h2 = run(snap("freeze", "ThumbCacheBuilder.exe", {both}));
      check(h2.top() && h2.top()->category == "wait_other", "상대가 있는 사슬은 그대로 상대가 1순위", topLabel(h2));
    }

    // (3) 칸이 하나뿐(.NET 대기 등) / 사슬을 못 읽음 → 주장하지 않는다
    const json::Value one = chainOf({node("thread", "blocked", 4242, "ThumbCacheBuilder", "")});
    d = run(snap("freeze", "ThumbCacheBuilder.exe", {window("ThumbCacheBuilder", 4242, 30, 2, one, false)}));
    check(!find(d, "wait_other", "PrintQueueHelper") && d.weak_evidence, "칸이 하나뿐이면 상대 후보 없음 — 여전히 '근거 약함'", topLabel(d));
    d = run(snap("freeze", "ThumbCacheBuilder.exe", {window("ThumbCacheBuilder", 4242, 30, 2, json::Value(), false)}));
    check(d.weak_evidence, "사슬을 읽지 못한 기록(권한)도 주장하지 않음");

    // (4) 같은 프로그램 안의 잠금 / 교착
    const json::Value own = chainOf({node("thread", "blocked", 4242, "ThumbCacheBuilder", ""), node("critical-section", "owned", 0, "", ""),
                                     node("thread", "blocked", 4242, "ThumbCacheBuilder", "")});
    d = run(snap("freeze", "ThumbCacheBuilder.exe", {window("ThumbCacheBuilder", 4242, 30, 2, own, false)}));
    check(d.top() && d.top()->category == "app_self" && d.top()->observed && !d.weak_evidence,
          "같은 프로그램의 다른 스레드가 쥔 잠금 → 1순위 = 프로그램 자체, 관측 근거 있음", topLabel(d));
    check(says(d.top(), "같은 프로그램의 다른 스레드가 쥔 잠금"), "근거가 프로그램 안의 잠금이라고 말함");
    d = run(snap("freeze", "ThumbCacheBuilder.exe", {window("ThumbCacheBuilder", 4242, 30, 2, own, true)}));
    check(says(d.top(), "고리(교착)"), "고리면 교착이라고 말함", topLabel(d));

    // (5) 지목 없는 멈춤: 무엇이 멈췄는지도 기록에서 읽는다
    d = run(snap("freeze", "", {window("ThumbCacheBuilder", 4242, 42, 3, msg, false)}));
    check(d.top() && d.top()->category == "wait_other" && equalsNoCase(d.top()->subject, "PrintQueueHelper"), "지목이 없어도 1순위 = 기다리던 상대", topLabel(d));
    check(says(find(d, "app_self", "ThumbCacheBuilder"), "초 동안 응답이 없었습니다"), "멈춘 프로그램이 무엇이었는지도 후보로 남음");

    // (6) 멈춤이 아닌 증상: 지목한 프로그램의 창이 10초 이상 응답이 없었을 때만
    d = run(snap("slow", "ThumbCacheBuilder.exe", {window("ThumbCacheBuilder", 4242, 6, 2, msg, false)}));
    check(!find(d, "wait_other", "PrintQueueHelper"), "느려짐 + 6초 굳음 → 쓰지 않음");
    d = run(snap("slow", "ThumbCacheBuilder.exe", {window("ThumbCacheBuilder", 4242, 25, 2, msg, false)}));
    check(find(d, "wait_other", "PrintQueueHelper") != nullptr, "느려짐 + 25초 굳음 → 상대 후보가 생김");
    d = run(snap("slow", "", {window("ThumbCacheBuilder", 4242, 25, 2, msg, false)}));
    check(!find(d, "wait_other", "PrintQueueHelper"), "지목 없는 느려짐에서는 쓰지 않음");

    // (7) 다른 프로그램의 창 / 한참 전에 끝난 멈춤은 이번 일이 아니다
    d = run(snap("freeze", "Editor.exe", {window("ThumbCacheBuilder", 4242, 42, 3, msg, false)}));
    check(!find(d, "wait_other", "PrintQueueHelper"), "지목한 프로그램의 창이 아니면 쓰지 않음");
    d = run(snap("freeze", "ThumbCacheBuilder.exe", {window("ThumbCacheBuilder", 4242, 42, 200, msg, false)}));
    check(!find(d, "wait_other", "PrintQueueHelper"), "마킹 200초 전에 끝난 멈춤은 쓰지 않음");

    // (8) 상대가 Windows 의 핵심 프로세스 / 상대의 창도 멈춰 있었음
    const json::Value sys = chainOf({node("thread", "blocked", 4242, "ThumbCacheBuilder", ""), node("alpc", "owned", 0, "", ""),
                                     node("thread", "blocked", 700, "csrss", "")});
    d = run(snap("freeze", "ThumbCacheBuilder.exe", {window("ThumbCacheBuilder", 4242, 30, 2, sys, false)}));
    check(says(find(d, "wait_other", "csrss"), "끝내면 안 됩니다"), "상대가 Windows 핵심 프로세스면 끝내지 말라고 적음");
    d = run(snap("freeze", "ThumbCacheBuilder.exe",
                 {window("ThumbCacheBuilder", 4242, 42, 3, msg, false), window("PrintQueueHelper", 5151, 50, 3, one, false)}));
    check(says(d.top(), "PrintQueueHelper 의 창도 그때 50초"), "상대의 창도 응답이 없었으면 그것도 적음", topLabel(d));

    // (9) 약한 진단은 "확인한 것 / 더 읽을 것"을 함께 낸다 (follow_up, 2026-12-04)
    {
      json::Value bare = snap("freeze", "ThumbCacheBuilder.exe", {});
      d = run(bare);
      check(d.weak_evidence && d.follow_up.observe.size() == 1 && d.follow_up.observe[0].automation == "observe:hung_windows" &&
                d.follow_up.observe[0].level == 0,
            "멈춤 + 그 창의 대기 기록 없음 → 추가 관찰 '응답 없는 창이 무엇을 기다리는지 읽기'(수준 0)를 청함", topLabel(d));
      const json::Value j = d.toJson();
      check(j.has("follow_up") && j["follow_up"]["observe"].size() == 1 &&
                j["follow_up"]["observe"][0]["automation"].asString() == "observe:hung_windows",
            "JSON 에도 follow_up.observe 가 실행기 문법으로 나옴");
      check(d.toText().find("observe:hung_windows") != std::string::npos, "글 리포트에도 나옴");
      // 관찰 결과(상대가 있는 사슬)를 더하면: 더는 약한 진단이 아니고 청할 것도 없다
      d = run(snap("freeze", "ThumbCacheBuilder.exe", {window("ThumbCacheBuilder", 4242, 12, -40, msg, false)}));
      check(!d.weak_evidence && d.follow_up.empty() && !d.toJson().has("follow_up") && d.top() && d.top()->category == "wait_other",
            "마킹 뒤에 읽은 사슬(마킹 40초 뒤)을 더하면 1순위 = 상대, follow_up 없음", topLabel(d));
      // 사슬을 이미 읽었고 칸이 하나뿐이면 같은 관찰을 또 청하지 않는다
      d = run(snap("freeze", "ThumbCacheBuilder.exe", {window("ThumbCacheBuilder", 4242, 30, 2, one, false)}));
      check(d.weak_evidence && d.follow_up.observe.empty(), "이미 읽은 창이면 같은 관찰을 또 청하지 않음");
      bool saysHung = false;
      for (std::size_t i = 0; i < d.follow_up.checked.size(); i++) saysHung = saysHung || d.follow_up.checked[i].find("응답이 없던 창: 1개") != std::string::npos;
      check(saysHung, "확인한 것에 '응답이 없던 창 1개 기록됨'이 들어감");
      // 멈춤이 아닌 약한 진단: 창 관찰은 청하지 않는다
      d = run(snap("crash", "ThumbCacheBuilder.exe", {}));
      check(d.follow_up.observe.empty(), "크래시 증상에는 창 관찰을 청하지 않음");
    }

    // (10) Windows 의 응답 없음 보고서가 적은 '기다리던 상대' (규칙 H3, 2026-12-04) — 창 기록(hang_waits)이 없어도 상대가 나온다
    {
      const auto event = [](int id, const char* provider, const char* subject, const char* waitingOn, bool stale) {
        json::Value e = json::Value::makeObject();
        e.set("time", json::Value("2026-11-15T06:47:40+09:00"));
        e.set("id", json::Value((double)id));
        e.set("provider", json::Value(provider));
        e.set("subject", json::Value(subject));
        if (waitingOn[0]) e.set("waiting_on", json::Value(waitingOn));
        if (stale) e.set("stale_report", json::Value(true));
        return e;
      };
      const auto withEvents = [](json::Value v, const std::vector<json::Value>& list) {
        json::Value evs = json::Value::makeArray();
        for (std::size_t i = 0; i < list.size(); i++) evs.push(list[i]);
        v.set("events", evs);
        return v;
      };
      const auto waitOthers = [](const Diagnosis& x) {
        int n = 0;
        for (std::size_t i = 0; i < x.candidates.size(); i++) {
          if (x.candidates[i].category == "wait_other") n++;
        }
        return n;
      };
      const json::Value hang1002 = event(1002, "Application Hang", "ThumbCacheBuilder.exe", "", false);
      const json::Value xproc = event(1001, "Windows Error Reporting", "ThumbCacheBuilder.exe", "PrintQueueHelper.exe", false);

      // 지목한 프로그램의 보고서가 상대를 적었다 → 상대가 1순위, 더는 약한 진단이 아니다
      Diagnosis h3 = run(withEvents(snap("freeze", "ThumbCacheBuilder.exe", {}), {hang1002, xproc}));
      check(h3.top() && h3.top()->category == "wait_other" && equalsNoCase(h3.top()->subject, "PrintQueueHelper") && !h3.weak_evidence,
            "응답 없음 보고서가 적은 상대가 1순위(창 기록 없이도), 약한 진단 아님", topLabel(h3));
      check(says(h3.top(), "Windows 가 남긴 보고서"), "근거가 'Windows 가 남긴 보고서'라고 말함");
      check(h3.follow_up.empty(), "가리키는 기록이 있으므로 follow_up 없음");
      check(!h3.plan.steps.empty() && h3.plan.steps[0].check.template_id == "wait_partner_release",
            "첫 점검 = 기다리던 상대를 끝내고 풀리는지 보기", h3.plan.steps.empty() ? "" : h3.plan.steps[0].check.template_id);
      // 안내 문장은 근거가 어디서 왔는지를 맞게 말한다: 창 기록 없이 보고서만 있으면 "대기 사슬"이라고 하지 않는다 (게스트 기록 12/4 06:15)
      const auto noteSays = [](const Diagnosis& x, const char* text) {
        for (std::size_t i = 0; i < x.notes.size(); i++) {
          if (x.notes[i].find(text) != std::string::npos) return true;
        }
        return false;
      };
      check(noteSays(h3, "응답 없음 보고서에 적힌 이름") && !noteSays(h3, "대기 사슬 기록)"),
            "보고서만으로 짚은 상대: 안내가 '응답 없음 보고서'라고 말하고 '대기 사슬'이라고 하지 않음");
      // 오류 모듈이 없는 기록에서 "오류 위치를 짚었다"고 적지 않는다 — 같이 읽는 AI 가 엔진의 말을 기록과 어긋난 것으로 봤다 (12/4 06:34 의 답)
      check(!noteSays(h3, "오류 위치를 직접 짚었습니다"), "기다리던 상대가 1순위면 안내가 '오류 위치를 짚었다'고 하지 않음");

      // 다른 프로그램의 보고서는 지목한 프로그램의 일이 아니다
      h3 = run(withEvents(snap("freeze", "ThumbCacheBuilder.exe", {}),
                          {event(1001, "Windows Error Reporting", "OtherApp.exe", "PrintQueueHelper.exe", false)}));
      check(waitOthers(h3) == 0, "다른 프로그램의 응답 없음 보고서는 세지 않음", topLabel(h3));

      // 지목 없는 멈춤: 보고서가 '무엇이 멈췄나'와 '누구를 기다렸나'를 함께 알려 준다
      h3 = run(withEvents(snap("freeze", "", {}), {hang1002, xproc}));
      check(h3.top() && h3.top()->category == "wait_other" && equalsNoCase(h3.top()->subject, "PrintQueueHelper"),
            "지목 없는 멈춤에서도 상대가 1순위", topLabel(h3));
      check(says(find(h3, "app_self", "ThumbCacheBuilder.exe"), "응답 없음을 보고했습니다"), "멈춘 프로그램 자신도 후보(정황)로 남음");

      // 멈춤이 아닌 증상 + 지목 없음: 주장하지 않는다
      h3 = run(withEvents(snap("slow", "", {}), {xproc}));
      check(waitOthers(h3) == 0, "지목 없는 느려짐에서는 보고서만으로 상대를 올리지 않음", topLabel(h3));

      // 창 기록(H1)과 보고서(H3)가 같은 상대를 짚으면 후보는 하나다
      h3 = run(withEvents(snap("freeze", "ThumbCacheBuilder.exe", {window("ThumbCacheBuilder", 4242, 42, 3, msg, false)}), {hang1002, xproc}));
      check(waitOthers(h3) == 1 && h3.top() && h3.top()->category == "wait_other" && says(h3.top(), "대기 사슬") && says(h3.top(), "Windows 가 남긴 보고서"),
            "사슬과 보고서가 같은 상대를 짚으면 한 후보에 근거 둘", topLabel(h3));
      check(noteSays(h3, "대기 사슬 기록)") && !noteSays(h3, "응답 없음 보고서에 적힌 이름"), "창 기록이 있으면 안내는 '대기 사슬 기록'");

      // 자기 자신을 적은 보고서 / 핵심 프로세스
      h3 = run(withEvents(snap("freeze", "ThumbCacheBuilder.exe", {}),
                          {event(1001, "Windows Error Reporting", "ThumbCacheBuilder.exe", "thumbcachebuilder.exe", false)}));
      check(waitOthers(h3) == 0, "보고서가 자기 자신을 적었으면 상대 후보 없음");
      h3 = run(withEvents(snap("freeze", "ThumbCacheBuilder.exe", {}),
                          {event(1001, "Windows Error Reporting", "ThumbCacheBuilder.exe", "svchost.exe", false)}));
      bool warned = false;
      for (std::size_t i = 0; i < h3.candidates.size(); i++) warned = warned || says(&h3.candidates[i], "핵심 프로세스라 끝내면 안 됩니다");
      check(warned, "상대가 Windows 핵심 프로세스면 끝내지 말라고 적음");

      // 예전 덤프 파일을 다시 보고한 기록(stale_report)은 어떤 규칙도 세지 않는다 — 뺐다는 사실은 남긴다
      std::vector<std::string> w;
      const json::Value withStale = withEvents(snap("freeze", "ThumbCacheBuilder.exe", {}),
                                               {event(1001, "Windows Error Reporting", "LiveKernelEvent 0x141", "", true), hang1002});
      const Snapshot parsed = parseSnapshot(withStale, &w);
      check(parsed.events.size() == 1 && parsed.stale_reports == 1, "다시 보고된 예전 기록은 events 에서 빠지고 수만 남음");
      h3 = run(withStale);
      bool told = false;
      for (std::size_t i = 0; i < h3.follow_up.checked.size(); i++) told = told || h3.follow_up.checked[i].find("다시 보고한 기록 1건") != std::string::npos;
      check(h3.weak_evidence && told, "약한 진단의 '확인한 것'에 '다시 보고한 기록 1건은 세지 않았다'가 들어감");
      bool gpu = false;
      for (std::size_t i = 0; i < h3.candidates.size(); i++) gpu = gpu || says(&h3.candidates[i], "0x141");
      check(!gpu, "예전 0x141 보고는 화면(GPU) 근거로 쓰이지 않음");
    }
  }
  {
    // 2026-12-03 웨일 사례: 설치 목록의 "네이버 웨일 5.41.429.8" 과 꺼진 whale.exe(5.41.429.8)는 같은 프로그램이다.
    // 고치기 전: whale.exe 66% 옆에 "네이버 웨일" 16% 가 따로 후보였고 첫 점검이 "의심 프로그램 종료 → 네이버 웨일" 이었다.
    std::cout << "[s23] 꺼진 프로그램이 '최근 설치된 다른 프로그램'으로 한 번 더 후보에 오르지 않음 (try1 web-whale-tab-oom)\n";
    json::Value v = loadJson("s19_silent_exit.json");
    json::Value sym = v["symptom"];
    sym.set("target_process", json::Value("whale.exe"));
    v.set("symptom", sym);
    v.set("process_exits", json::Value::makeObject());
    const auto whaleSnapshot = [&](const char* exeVersion, const char* listVersion) {
      json::Value mods = json::Value::makeArray();
      json::Value mainMod = json::Value::makeObject();
      mainMod.set("process", json::Value("whale.exe"));
      mainMod.set("name", json::Value("whale.exe"));
      mainMod.set("path", json::Value("C:\\Program Files\\Naver\\Naver Whale\\Application\\5.41.429.8\\whale.exe"));
      mainMod.set("company", json::Value("NAVER Corporation"));
      mainMod.set("version", json::Value(exeVersion));
      mainMod.set("microsoft_signed", json::Value(false));
      mods.push(mainMod);
      v.set("modules", mods);
      json::Value chs = json::Value::makeArray();
      json::Value ch = json::Value::makeObject();
      ch.set("time", json::Value("2026-11-15T00:00:00+09:00"));
      ch.set("kind", json::Value("install"));
      ch.set("subject", json::Value("네이버 웨일"));
      ch.set("version", json::Value(listVersion));
      chs.push(ch);
      v.set("change_history", chs);
      std::vector<std::string> w;
      return parseSnapshot(v, &w);
    };
    const auto listedApart = [&](const Snapshot& s) {
      std::vector<std::string> w;
      const Diagnosis d = diagnose(s, Rules::defaults(), EngineVersion::V1, guide, w);
      for (std::size_t i = 0; i < d.candidates.size(); i++) {
        if (d.candidates[i].subject == "네이버 웨일") return true;
      }
      return false;
    };
    const Snapshot same = whaleSnapshot("5.41.429.8", "5.41.429.8");
    check(same.changes.size() == 1 && signals::isTargetOwnChange(same, same.changes[0]), "버전이 본체와 같으면 대상 프로그램 자신의 설치 기록");
    check(!listedApart(same), "그 설치 기록은 따로 후보가 되지 않음");
    {
      std::vector<std::string> w;
      const Diagnosis d = diagnose(same, Rules::defaults(), EngineVersion::V1, guide, w);
      bool onTarget = false;
      for (std::size_t i = 0; i < d.candidates.size(); i++) {
        if (!equalsNoCase(d.candidates[i].subject, "whale.exe")) continue;
        for (std::size_t k = 0; k < d.candidates[i].evidence.size(); k++) {
          if (d.candidates[i].evidence[k].detail.find("이 프로그램 자신이 증상 직전에") != std::string::npos) onTarget = true;
        }
      }
      check(onTarget, "대신 꺼진 프로그램 후보의 시간 근거가 됨");
    }
    const Snapshot other = whaleSnapshot("5.41.429.8", "5.41.430.2");
    check(!signals::isTargetOwnChange(other, other.changes[0]) && listedApart(other), "버전이 다르면 예전처럼 다른 프로그램으로 둠");
    const Snapshot shortV = whaleSnapshot("1.0", "1.0");
    check(!signals::isTargetOwnChange(shortV, shortV.changes[0]), "짧은 버전(1.0)은 우연히 같을 수 있어 쓰지 않음");
    const Snapshot lowV = whaleSnapshot("1.0.0.0", "1.0.0.0");
    check(!signals::isTargetOwnChange(lowV, lowV.changes[0]), "한 자리 마디뿐인 버전(1.0.0.0)도 쓰지 않음");
  }
  {
    std::cout << "[s24] 버전 정보가 없는 DLL 은 서명자 이름으로 자기 부품인지 가림 (Edge 의 ffmpeg.dll, 12/3 웹 사례)\n";
    json::Value v = loadJson("s19_silent_exit.json");
    json::Value sym = v["symptom"];
    sym.set("target_process", json::Value("viewer.exe"));
    v.set("symptom", sym);
    v.set("process_exits", json::Value::makeObject());
    // 본체: 제조사 "Contoso Ltd", 서명자 "Contoso Ltd". 부품 셋은 제조사·버전 정보가 없고 서명자만 다르다.
    const auto mod = [](const char* name, const char* company, const char* signer) {
      json::Value m = json::Value::makeObject();
      m.set("process", json::Value("viewer.exe"));
      m.set("name", json::Value(name));
      m.set("path", json::Value(std::string("C:/Program Files/Contoso/Viewer/") + name));
      if (company[0]) m.set("company", json::Value(company));
      if (signer[0]) m.set("signer", json::Value(signer));
      return m;
    };
    json::Value mods = json::Value::makeArray();
    mods.push(mod("viewer.exe", "Contoso Ltd", "Contoso Ltd"));
    mods.push(mod("codec.dll", "", "Contoso Ltd"));        // 같은 서명자
    mods.push(mod("plugin.dll", "", "Fabrikam Inc"));      // 다른 서명자
    mods.push(mod("loose.dll", "", ""));                   // 제조사도 서명자도 없음
    mods.push(mod("media.dll", "", "Microsoft Corporation"));  // Edge 의 ffmpeg.dll 과 같은 모양
    mods.push(mod("vendorhook.dll", "", "Microsoft Windows Hardware Compatibility Publisher"));  // 남의 파일에 붙는 Microsoft 서명
    v.set("modules", mods);
    std::vector<std::string> w;
    const Snapshot s = parseSnapshot(v, &w);
    check(s.modules.size() == 6, "모듈 6개를 읽음");
    if (s.modules.size() == 6) {
      check(!s.modules[5].microsoft_signed, "호환성 인증 서명(다른 회사의 파일)은 Microsoft 모듈로 읽지 않음");
      check(signals::isOwnComponent(s, s.modules[1]), "제조사 정보가 없어도 서명자가 본체와 같으면 자기 부품");
      check(!signals::isOwnComponent(s, s.modules[2]), "서명자가 다르면 자기 부품이 아님 (남이 만든 플러그인)");
      check(!signals::isOwnComponent(s, s.modules[3]), "제조사도 서명자도 없으면 예전처럼 자기 부품이 아님");
      check(s.modules[4].microsoft_signed, "제조사 정보 없이 서명자가 Microsoft 면 Microsoft 모듈로 읽음");
      const Diagnosis d = diagnose(s, Rules::defaults(), EngineVersion::V1, guide, w);
      bool codec = false;
      bool plugin = false;
      bool media = false;
      bool hook = false;
      for (std::size_t i = 0; i < d.candidates.size(); i++) {
        if (equalsNoCase(d.candidates[i].subject, "codec.dll")) codec = true;
        if (equalsNoCase(d.candidates[i].subject, "plugin.dll")) plugin = true;
        if (equalsNoCase(d.candidates[i].subject, "media.dll")) media = true;
        if (equalsNoCase(d.candidates[i].subject, "vendorhook.dll")) hook = true;
      }
      check(!codec && !media, "자기 부품과 Microsoft 서명 모듈은 따로 후보가 되지 않음");
      check(plugin && hook, "다른 서명자의 모듈과 호환성 인증 서명 모듈은 예전처럼 후보에 남음");
    }
  }
  {
    // 2026-11-17: 꺼진 프로그램 자신을 먼저, Windows 에 들어 있는 드라이버는 상주만으로 후보가 아니게.
    // 고치기 전 같은 기록: Godot 13%, 그 뒤로 applockerfltr·bfs·bindflt·CldFlt 가 5.7% 씩 (후보 22개).
    std::cout << "[s20] 자기 코드 안에서 꺼진 프로그램 (office1 real-godot-svg 실측값)\n";
    json::Value v = loadJson("s20_self_fault_crash.json");
    std::vector<std::string> warn;
    const Snapshot s = parseSnapshot(v, &warn);
    const Diagnosis d = diagnose(s, Rules::defaults(), EngineVersion::V1, guide, warn);
    check(d.top() && d.top()->category == "app_self" && sameSubject(d.top()->subject, "Godot_v4.3-stable_win64.exe"),
          "1순위 = 꺼진 프로그램 자신 (app_self)", topLabel(d));
    check(d.top() && d.top()->probability >= 0.5, "그 몫이 절반 이상",
          d.top() ? std::to_string(d.top()->probability) : "");
    bool inbox = false;
    for (std::size_t i = 0; i < d.candidates.size(); i++) {
      for (std::size_t k = 0; k < s.drivers.size(); k++) {
        if (equalsNoCase(d.candidates[i].subject, s.drivers[k].name)) inbox = true;
      }
    }
    check(!inbox, "Windows 에 들어 있는 드라이버 15개는 상주만으로 후보가 아님");
    check(firstCheckTemplate(d) == "app_update_test", "첫 점검 = 프로그램 업데이트 후 재현 ('의심 프로그램 종료'가 아님)",
          firstCheckTemplate(d));
    bool selfNote = false;
    for (std::size_t i = 0; i < d.notes.size(); i++) {
      if (d.notes[i].find("프로그램 자체의 문제") != std::string::npos) selfNote = true;
    }
    check(selfNote, "안내: 끌 상대가 없고 업데이트·재설치가 해결");

    // 2026-12-03 낮: 1순위에 관측 근거가 있으면 weak_evidence 는 거짓, 사고 기록을 지우면 참 (경고 문장과 같은 조건)
    check(d.top() && d.top()->observed && !d.weak_evidence, "꺼진 기록이 있는 1순위 → weak_evidence 거짓");
    {
      json::Value bare = loadJson("s20_self_fault_crash.json");
      bare.set("events", json::Value::makeArray());
      json::Value sym = bare["symptom"];
      sym.set("faulting_modules", json::Value::makeArray());
      bare.set("symptom", sym);
      std::vector<std::string> w2;
      const Snapshot s2 = parseSnapshot(bare, &w2);
      const Diagnosis d2 = diagnose(s2, Rules::defaults(), EngineVersion::V1, guide, w2);
      bool said = false;
      for (std::size_t i = 0; i < d2.warnings.size(); i++) {
        if (d2.warnings[i].find("근거 부족") != std::string::npos) said = true;
      }
      check(d2.top() && !d2.top()->observed, "같은 PC 에서 사고 기록만 지우면 1순위에 관측 근거가 없음", topLabel(d2));
      check(d2.weak_evidence && said, "→ weak_evidence 참, '근거 부족' 경고와 함께");

      // 멈춤이 Windows 에 기록된 경우: 근거 부족인 것은 같지만 "기록이 없다"고 말하지 않는다 (문장만 다르다)
      sym.set("type", json::Value("freeze"));
      bare.set("symptom", sym);
      json::Value evs = json::Value::makeArray();
      json::Value hang = json::Value::makeObject();
      hang.set("time", json::Value("2026-11-14T16:11:15+09:00"));
      hang.set("id", json::Value(1002.0));
      hang.set("provider", json::Value("Application Hang"));
      hang.set("subject", sym["target_process"]);
      evs.push(hang);
      bare.set("events", evs);
      std::vector<std::string> w3;
      const Snapshot s3 = parseSnapshot(bare, &w3);
      const Diagnosis d3 = diagnose(s3, Rules::defaults(), EngineVersion::V1, guide, w3);
      bool recorded = false;
      bool generic = false;
      for (std::size_t i = 0; i < d3.warnings.size(); i++) {
        if (d3.warnings[i].find("Windows 에 기록됐습니다") != std::string::npos) recorded = true;
        if (d3.warnings[i].find("이번 일을 직접 가리키는 기록이 없습니다") != std::string::npos) generic = true;
      }
      if (d3.top() && !d3.top()->observed) {
        check(d3.weak_evidence && recorded && !generic, "기록된 멈춤 → '멈춘 것은 기록됐지만 원인을 가리키는 기록은 없다'");
      } else {
        check(false, "기록된 멈춤 시험의 전제(1순위에 관측 근거 없음)가 깨짐", topLabel(d3));
      }
    }

    // 실제 PC 의 모양: 다른 게임의 커널 안티치트가 상주하고, 오버레이 프로그램이 그날 설치됐다.
    // 고치기 전에는 이런 PC 에서 정황뿐인 프로그램이 꺼진 프로그램을 앞섰다 (참여자 기록 56건 중 56건, 개발 PC 리허설).
    json::Value drv = v["drivers"];
    json::Value vgk = json::Value::makeObject();
    vgk.set("name", json::Value("vgk"));
    vgk.set("type", json::Value("kernel"));
    drv.push(vgk);
    v.set("drivers", drv);
    json::Value ch = v["change_history"];
    json::Value inst = json::Value::makeObject();
    inst.set("time", json::Value("2026-11-14T07:00:00+09:00"));
    inst.set("kind", json::Value("install"));
    inst.set("subject", json::Value("MSI Afterburner"));
    inst.set("version", json::Value("4.6.6"));
    ch.push(inst);
    v.set("change_history", ch);
    const Snapshot s2 = parseSnapshot(v, &warn);
    const Diagnosis d2 = diagnose(s2, Rules::defaults(), EngineVersion::V1, guide, warn);
    check(d2.top() && d2.top()->category == "app_self", "안티치트 상주 + 오버레이 당일 설치가 있어도 1순위는 꺼진 프로그램", topLabel(d2));
    bool damped = true;
    bool sawOthers = false;
    for (std::size_t i = 0; i < d2.candidates.size(); i++) {
      const Candidate& c = d2.candidates[i];
      if (c.category != "anticheat" && c.category != "overlay") continue;
      sawOthers = true;
      if (c.locality_gate >= 1.0) damped = false;
    }
    check(sawOthers && damped, "정황뿐인 안티치트·오버레이 후보는 남되 점수가 낮아짐");

    // 크래시가 아닌 WER 1001 보고의 다른 칸이 '오류 모듈'로 섞여 와도 오류 모듈은 한 가지로 읽는다
    json::Value v3 = loadJson("s20_self_fault_crash.json");
    json::Value ev = v3["events"];
    json::Value junk = json::Value::makeObject();
    junk.set("time", json::Value("2026-11-14T16:11:16+09:00"));
    junk.set("id", json::Value(1001.0));
    junk.set("provider", json::Value("Windows Error Reporting"));
    junk.set("subject", json::Value("c2"));
    junk.set("faulting_module", json::Value("506d7054"));
    ev.push(junk);
    v3.set("events", ev);
    const Snapshot s3 = parseSnapshot(v3, &warn);
    check(signals::distinctFaultingModules(s3).size() == 1, "모듈 이름이 아닌 값은 오류 모듈로 세지 않음");
    const Diagnosis d3 = diagnose(s3, Rules::defaults(), EngineVersion::V1, guide, warn);
    check(d3.top() && d3.top()->category == "app_self" && d3.top()->s_direct > 0, "섞인 기록이 있어도 오류 모듈 근거가 살아 있음", topLabel(d3));

    // Windows 구성요소 안에서 멈춘 크래시: 꺼진 프로그램이 1순위지만, 위치를 짚은 것은 아니므로 다른 후보를 낮추지 않는다
    json::Value v4 = loadJson("s20_self_fault_crash.json");
    json::Value sym = v4["symptom"];
    json::Value fm = json::Value::makeArray();
    fm.push(json::Value("ucrtbase.dll"));
    sym.set("faulting_modules", fm);
    v4.set("symptom", sym);
    v4.set("events", json::Value::makeArray());
    const Snapshot s4 = parseSnapshot(v4, &warn);
    const Diagnosis d4 = diagnose(s4, Rules::defaults(), EngineVersion::V1, guide, warn);
    bool anyDamped = false;
    for (std::size_t i = 0; i < d4.candidates.size(); i++) {
      if (d4.candidates[i].locality_gate < 1.0) anyDamped = true;
    }
    check(d4.top() && d4.top()->category == "app_self" && !anyDamped, "Windows 구성요소 안의 크래시: 본체 1순위, 다른 후보는 그대로", topLabel(d4));

    // .NET 프로그램: 실행 파일과 이름이 같은 DLL 은 그 프로그램의 본체다 — '종료해 볼 다른 프로그램'으로 따로 나오지 않는다
    // (2026-11-17 개발 PC 리허설의 모양: CrashDummy.exe 가 KERNELBASE.dll 에서 예외 코드 e0434352 로 꺼짐)
    json::Value v6 = loadJson("s20_self_fault_crash.json");
    json::Value sym6 = v6["symptom"];
    sym6.set("target_process", json::Value("CrashDummy.exe"));
    json::Value fm6 = json::Value::makeArray();
    fm6.push(json::Value("KERNELBASE.dll"));
    sym6.set("faulting_modules", fm6);
    v6.set("symptom", sym6);
    v6.set("events", json::Value::makeArray());
    json::Value mods6 = json::Value::makeArray();
    const char* names6[2] = {"CrashDummy.exe", "CrashDummy.dll"};
    for (int i = 0; i < 2; i++) {
      json::Value m = json::Value::makeObject();
      m.set("process", json::Value("CrashDummy.exe"));
      m.set("name", json::Value(names6[i]));
      m.set("microsoft_signed", json::Value(false));
      mods6.push(m);
    }
    v6.set("modules", mods6);
    const Snapshot s6 = parseSnapshot(v6, &warn);
    const Diagnosis d6 = diagnose(s6, Rules::defaults(), EngineVersion::V1, guide, warn);
    int own = 0;
    for (std::size_t i = 0; i < d6.candidates.size(); i++) {
      if (sameSubject(d6.candidates[i].subject, "CrashDummy")) own++;
    }
    check(d6.top() && d6.top()->category == "app_self" && own == 1, "실행 파일과 이름이 같은 DLL 은 본체와 한 후보", topLabel(d6));

    // Windows 드라이버라도 블루스크린의 원인으로 '기록'되면 후보다 (상주만으로는 아니라는 것뿐)
    json::Value v5 = loadJson("s20_self_fault_crash.json");
    json::Value dumps = json::Value::makeArray();
    json::Value md = json::Value::makeObject();
    md.set("time", json::Value("2026-11-14T16:00:00+09:00"));
    md.set("kind", json::Value("kernel"));
    md.set("process", json::Value("System"));
    md.set("bugcheck", json::Value("0x50 PAGE_FAULT_IN_NONPAGED_AREA"));
    md.set("faulting_module", json::Value("bindflt.sys"));
    dumps.push(md);
    v5.set("minidumps", dumps);
    const Snapshot s5 = parseSnapshot(v5, &warn);
    const Diagnosis d5 = diagnose(s5, Rules::defaults(), EngineVersion::V1, guide, warn);
    bool recorded = false;
    for (std::size_t i = 0; i < d5.candidates.size(); i++) {
      if (sameSubject(d5.candidates[i].subject, "bindflt.sys") && d5.candidates[i].s_direct > 0) recorded = true;
    }
    check(recorded, "블루스크린 원인으로 기록된 Windows 드라이버는 후보에 남음");
  }
  {
    std::cout << "[s12b] 같은 스냅샷 + GPU 메모리 95% (B 메커니즘)\n";
    json::Value v = loadJson("s12_slow_app_memory.json");
    json::Value rt = v["resource_trends"];
    rt.set("gpu_mem_total_mb", json::Value(16376.0));
    rt.set("gpu_mem_pct_max", json::Value(95.0));
    rt.set("gpu_name", json::Value("NVIDIA GeForce RTX 4070 Ti SUPER"));
    v.set("resource_trends", rt);
    std::vector<std::string> warn;
    const Snapshot s = parseSnapshot(v, &warn);
    const Diagnosis d = diagnose(s, Rules::defaults(), EngineVersion::V1, guide, warn);
    bool vram = false;
    for (std::size_t i = 0; i < d.candidates.size(); i++) {
      for (std::size_t k = 0; k < d.candidates[i].evidence.size(); k++) {
        if (d.candidates[i].evidence[k].detail.find("GPU 메모리가") != std::string::npos) vram = true;
      }
    }
    check(vram, "GPU 메모리 95% 가 초점 프로그램 근거로 붙음");
  }
  {
    std::cout << "[s13] 브라우저 자동 업데이트가 '증상 직전 설치'로 보이는 노이즈 (2026-10-29 실덤프 재현)\n";
    const Rules r = Rules::defaults();
    check(r.isAutoUpdateNoise("Google Chrome") && r.isAutoUpdateNoise("Microsoft Edge WebView2 런타임") &&
              !r.isAutoUpdateNoise("Riot Vanguard"),
          "자동 업데이트 목록 판정 (Chrome·WebView2 O, Vanguard X)");
    const Diagnosis d = diagnoseFile("s13_autoupdate_noise.json", guide);
    check(d.top() && d.top()->category == "antivirus", "1순위 = 오류 모듈의 백신 훅(브라우저 업데이트가 아님)", topLabel(d));
    double chromeProb = 0;
    for (std::size_t i = 0; i < d.candidates.size(); i++) {
      if (containsNoCase(d.candidates[i].subject, "chrome")) chromeProb = d.candidates[i].probability;
    }
    check(chromeProb < 0.15, "Chrome 자동 업데이트 후보 확률 < 15%", std::to_string(chromeProb));
  }
}

// ---------------------------------------------------------------- 2차(드라이버)·3차(하드웨어) 시나리오

void testDriverHardwareScenarios() {
  ExecutionPolicy guide;
  {
    std::cout << "[s7] GPU 드라이버 블루스크린 0x116 (2차 범위)\n";
    const Diagnosis d = diagnoseFile("s7_gpu_driver_bsod.json", guide);
    check(d.layer.top == Layer::Driver, "층 판정 = DRIVER", toString(d.layer.top));
    check(d.top() && d.top()->id == "gpu_driver:nvlddmkm.sys", "1순위 = NVIDIA 드라이버", topLabel(d));
    check(d.top() && d.top()->stage == 2, "2차 범위로 표시");
    check(firstCheckTemplate(d) == "rollback_gpu_driver_quick", "첫 점검 = GPU 드라이버 롤백(7분)",
          firstCheckTemplate(d));
    check(!planUses(d, "nic_power_saving_test"), "블루스크린 증상에 랜카드 절전 점검은 쓰지 않음");
    const int power = candidateIndex(d, "power:power");
    check(power < 0 || d.candidates[power].probability < 0.2,
          "블루스크린 뒤의 Kernel-Power 41 은 전원 문제로 세지 않음");
  }
  {
    std::cout << "[s8] 랜카드 드라이버 + 네트워크 끊김 (2차 범위)\n";
    const Diagnosis d = diagnoseFile("s8_net_driver_drop.json", guide);
    check(d.layer.top == Layer::Driver, "층 판정 = DRIVER", toString(d.layer.top));
    check(d.top() && d.top()->category == "network_driver", "1순위 = 랜카드 드라이버", topLabel(d));
    check(firstCheckTemplate(d) == "nic_power_saving_test", "첫 점검 = 랜카드 절전 끄고 재현",
          firstCheckTemplate(d));
  }
  {
    std::cout << "[s9] 전원 부족 + 예고 없는 재부팅 (3차 범위)\n";
    const Diagnosis d = diagnoseFile("s9_power_reboot.json", guide);
    check(d.layer.top == Layer::Hardware, "층 판정 = HW", toString(d.layer.top));
    check(d.top() && d.top()->category == "power", "1순위 = 전원", topLabel(d));
    check(firstCheckTemplate(d) == "gpu_power_limit_test", "첫 점검 = GPU 전력 제한 낮춰 재현",
          firstCheckTemplate(d));
  }
  {
    std::cout << "[s10] 메모리 WHEA 오류 (3차 범위)\n";
    const Diagnosis d = diagnoseFile("s10_memory_whea.json", guide);
    check(d.layer.top == Layer::Hardware, "층 판정 = HW", toString(d.layer.top));
    check(d.top() && d.top()->category == "memory", "1순위 = 메모리", topLabel(d));
    check(firstCheckTemplate(d) == "xmp_off_test", "첫 점검 = XMP 끄고 재현(10분)",
          firstCheckTemplate(d));
  }
  {
    std::cout << "[s11] 저장장치 SMART 경고 + 프리징 (3차 범위)\n";
    const Diagnosis d = diagnoseFile("s11_storage_freeze.json", guide);
    check(d.layer.top == Layer::Hardware, "층 판정 = HW", toString(d.layer.top));
    check(d.top() && d.top()->category == "storage", "1순위 = 저장장치", topLabel(d));
    check(planUses(d, "storage_check"), "저장장치 점검이 순서에 포함");
  }
  {
    std::cout << "[신호] 전원 손실 판정\n";
    std::vector<std::string> warn;
    const Snapshot bsod = parseSnapshot(loadJson("s7_gpu_driver_bsod.json"), &warn);
    int lost = 0;
    for (std::size_t i = 0; i < bsod.events.size(); i++) {
      if (signals::isPowerLossEvent(bsod, bsod.events[i])) lost++;
    }
    check(lost == 0, "블루스크린 직후 41 은 전원 손실 아님", std::to_string(lost) + "건");
    const Snapshot power = parseSnapshot(loadJson("s9_power_reboot.json"), &warn);
    lost = 0;
    for (std::size_t i = 0; i < power.events.size(); i++) {
      if (signals::isPowerLossEvent(power, power.events[i])) lost++;
    }
    check(lost == 3, "버그체크 없는 41 3건 = 전원 손실 3건", std::to_string(lost) + "건");
    check(signals::hasNonZeroBugcheckCode("BugcheckCode 278") &&
              !signals::hasNonZeroBugcheckCode("BugcheckCode 0") &&
              !signals::hasNonZeroBugcheckCode(""),
          "41 이벤트의 BugcheckCode 읽기 (덤프가 없어도 블루스크린 재부팅 구분)");
  }
}

// ---------------------------------------------------------------- 실행 방식 (안내/자동)

void testExecutionPolicy() {
  std::cout << "[실행 방식]\n";
  const Rules r = Rules::defaults();
  ActionTarget t;
  t.subject = "vgk.sys";
  t.product = "Riot Vanguard";
  t.target_process = "game.exe";

  ExecutionPolicy guide;
  check(decideAction(r, "a_overlay_off", guide, t).execution == "guide", "안내 모드는 실행하지 않음");

  ExecutionPolicy autoMode;
  autoMode.mode = ExecutionMode::Auto;
  check(decideAction(r, "a_overlay_off", autoMode, t).execution == "auto",
        "자동 모드: 되돌릴 수 있고 기본 허용 → 자동");
  check(decideAction(r, "a_av_pause", autoMode, t).execution == "confirm",
        "자동 모드: 보안 공백이 생기는 조치는 기본 확인");
  check(decideAction(r, "a_reinstall", autoMode, t).execution == "confirm",
        "자동 모드: 되돌릴 수 없는 조치는 항상 확인");
  check(decideAction(r, "a_cooling", autoMode, t).execution == "manual", "물리 점검은 수동");
  check(decideAction(r, "a_anticheat_stop", autoMode, t).execution == "confirm",
        "재부팅이 필요한 조치는 확인");

  ExecutionPolicy narrow = autoMode;
  narrow.allowed_actions.push_back("a_av_pause");
  check(decideAction(r, "a_av_pause", narrow, t).execution == "auto", "허용 목록에 넣으면 자동");
  check(decideAction(r, "a_overlay_off", narrow, t).execution == "confirm",
        "허용 목록을 주면 목록 밖은 확인");

  const ActionDecision av = decideAction(r, "a_av_exclude", autoMode, t);
  check(av.automation == "av_exclude:Riot Vanguard:game.exe", "실행기 명령 자리표시자 채움",
        av.automation);
}

// ---------------------------------------------------------------- 세션: 확인 → 안내 → 해결 → 검증

void testSessionEndToEnd() {
  std::cout << "[세션] s1 안티치트: 증상 → 원인 확인 → 해결 안내 → 실제 해결\n";
  const Rules rules = Rules::defaults();
  Session s;
  std::string err;
  check(Session::start(loadJson("s1_anticheat_crash.json"), rules, EngineVersion::V1,
                       ExecutionPolicy(), "", &s, &err),
        "세션 시작", err);
  check(s.status() == SessionStatus::Checking, "상태 = 원인 확인 중");

  // 사용자가 '아님'을 보고하는 동안 안티치트 점검이 나올 때까지 진행
  int guard = 0;
  bool reachedAnticheat = false;
  while (s.status() == SessionStatus::Checking && guard < 10) {
    guard++;
    const int next = s.nextCheckIndex();
    if (next < 0) break;
    const CheckInstance& inst = s.checkInstances()[next];
    const bool isAnticheat = inst.template_id == "pause_anticheat";
    if (isAnticheat) reachedAnticheat = true;
    if (!s.reportCheck(inst.check_id, isAnticheat ? "solved" : "not_solved", &err)) {
      check(false, "점검 결과 보고", err);
      return;
    }
  }
  check(reachedAnticheat, "안티치트 점검까지 도달", std::to_string(guard) + "단계");
  check(s.status() == SessionStatus::Confirmed, "개별 점검 해결 → 원인 확정", statusText(s.status()));
  check(s.confirmedCandidateId() == "anticheat:vgk.sys", "확정 원인 = vgk.sys", s.confirmedCandidateId());

  const std::vector<RemedyOption> rem = s.remedies();
  check(!rem.empty() && rem[0].remedy_id == "r_anticheat_autostart_off",
        "1순위 해결책 = 해당 게임 할 때만 켜기", rem.empty() ? "" : rem[0].remedy_id);

  // 저장 → 복원 (도구 호출처럼 프로세스가 바뀌어도 이어지는지)
  Session restored;
  check(Session::fromJson(s.toJson(), rules, &restored, &err), "세션 저장·복원", err);
  check(restored.status() == SessionStatus::Confirmed && restored.confirmedCandidateId() == s.confirmedCandidateId(),
        "복원 후 상태 동일");

  long long applied = 0;
  json::parseIso8601("2026-10-15T20:55:00+09:00", &applied);
  check(restored.applyFix("", applied, &err), "현재 해결책 적용 기록", err);
  check(restored.status() == SessionStatus::Fixing, "상태 = 검증 대기");

  Rules learning = rules;
  VerifyResult vr;
  check(restored.verifyWithSnapshot(loadJson("s1_anticheat_after_fix.json"), &learning, &vr, &err),
        "사후 스냅샷 검증", err);
  check(vr.outcome == "resolved", "재발 없음 → 해결", vr.outcome);
  check(vr.target_ran, "적용 후 대상 프로그램을 실제로 실행함");
  check(!vr.cause_still_present, "원인(vgk)이 더 이상 상주하지 않음");
  check(std::fabs(vr.observed_minutes - 120.0) < 0.01, "관찰 시간 120분",
        std::to_string(vr.observed_minutes));
  check(restored.status() == SessionStatus::Resolved, "상태 = 해결 완료");
  const int ci = learning.findCaseIndex("app_crash", "anticheat", "vgk.sys");
  check(ci >= 0 && learning.cases[ci].solved == 1, "사례 DB에 '해결됨' 1건 반영");
}

void testSessionRecurrence() {
  std::cout << "[세션] 재발 → 다음 해결책 → 모두 실패\n";
  const Rules rules = Rules::defaults();
  Session s;
  std::string err;
  Session::start(loadJson("s1_anticheat_crash.json"), rules, EngineVersion::V1, ExecutionPolicy(),
                 "", &s, &err);
  check(s.reportCheck("pause_anticheat@anticheat:vgk.sys", "solved", &err), "추천 순서가 아닌 점검도 보고 가능", err);
  check(s.status() == SessionStatus::Confirmed, "원인 확정");

  // 사후 스냅샷에 크래시가 다시 있으면 재발
  json::Value after = loadJson("s1_anticheat_after_fix.json");
  json::Value ev = json::Value::makeObject();
  ev.set("time", json::Value("2026-10-15T22:10:00+09:00"));
  ev.set("provider", json::Value("Application Error"));
  ev.set("id", json::Value(1000));
  ev.set("subject", json::Value("othergame.exe"));
  ev.set("faulting_module", json::Value("ntdll.dll"));
  json::Value events = after["events"];
  events.push(ev);
  after.set("events", events);

  long long applied = 0;
  json::parseIso8601("2026-10-15T20:55:00+09:00", &applied);
  const int total = static_cast<int>(s.remedies().size());
  s.applyFix("", applied, &err);
  VerifyResult vr;
  s.verifyWithSnapshot(after, nullptr, &vr, &err);
  check(vr.outcome == "recurred" && vr.recurrences == 1, "적용 후 크래시 1건 → 재발", vr.outcome);
  check(s.status() == SessionStatus::Confirmed, "다음 해결책 안내로 돌아감");

  for (int i = 1; i < total; i++) {
    s.applyFix("", applied, &err);
    s.verifyWithSnapshot(after, nullptr, &vr, &err);
  }
  check(s.status() == SessionStatus::Failed, "해결책을 모두 시도하면 실패 상태", statusText(s.status()));

  std::cout << "[세션] 관찰 부족·응답 검증\n";
  Session s2;
  Session::start(loadJson("s2_finsec_input_loss.json"), rules, EngineVersion::V1, ExecutionPolicy(),
                 "", &s2, &err);
  s2.reportCheck("pause_fin_security@fin_security:nxkeyfilt.sys", "solved", &err);
  check(s2.status() == SessionStatus::Confirmed, "금융 보안모듈 원인 확정", err);
  s2.applyFix("", applied, &err);
  json::Value inputAfter = loadJson("s1_anticheat_after_fix.json");  // 증상 유형이 달라도 형식 검증용
  s2.verifyWithSnapshot(inputAfter, nullptr, &vr, &err);
  check(vr.outcome == "need_answer", "입력 누락은 로그로 셀 수 없어 사용자 응답 필요", vr.outcome);
  s2.verifyWithAnswer(false, 20, nullptr, &vr, &err);
  check(vr.outcome == "observing", "20분 관찰은 기준(60분) 미만 → 관찰 중", vr.outcome);
  s2.verifyWithAnswer(false, 90, nullptr, &vr, &err);
  check(vr.outcome == "resolved" && s2.status() == SessionStatus::Resolved, "90분 재발 없음 → 해결");
}

// 2차·3차 범위도 1차와 같은 흐름(원인 확인 → 해결 안내 → 검증)으로 끝까지 가는지 확인한다.
// 검증은 증상 종류가 아니라 '원인 신호'(드라이버 = 새 블루스크린·4101, 냉각 = 스로틀링)로 센다.
void runFixFlow(const std::string& before, const std::string& checkId, const std::string& expectId,
                const std::string& expectRemedy, const std::string& appliedAt,
                const std::string& after) {
  const Rules rules = Rules::defaults();
  Session s;
  std::string err;
  check(Session::start(loadJson(before), rules, EngineVersion::V1, ExecutionPolicy(), "", &s, &err),
        "세션 시작", err);
  check(s.reportCheck(checkId, "solved", &err), "점검 '해결됨' 보고", err);
  check(s.status() == SessionStatus::Confirmed && s.confirmedCandidateId() == expectId,
        "원인 확정 = " + expectId, s.confirmedCandidateId());
  const std::vector<RemedyOption> rem = s.remedies();
  check(!rem.empty() && rem[0].remedy_id == expectRemedy,
        "점검에서 효과를 본 조치가 1순위 해결책 = " + expectRemedy, rem.empty() ? "" : rem[0].remedy_id);
  long long applied = 0;
  json::parseIso8601(appliedAt, &applied);
  check(s.applyFix("", applied, &err), "해결책 적용 기록", err);
  VerifyResult vr;
  check(s.verifyWithSnapshot(loadJson(after), nullptr, &vr, &err), "사후 스냅샷 검증", err);
  check(vr.outcome == "resolved" && s.status() == SessionStatus::Resolved, "원인 신호 재발 없음 → 해결",
        vr.outcome);

  // 같은 사후 스냅샷에 원인 신호를 하나 넣으면 재발로 판단해야 한다
  Session s2;
  Session::start(loadJson(before), rules, EngineVersion::V1, ExecutionPolicy(), "", &s2, &err);
  s2.reportCheck(checkId, "solved", &err);
  s2.applyFix("", applied, &err);
  json::Value bad = loadJson(after);
  if (expectId.find("thermal") == 0) {
    json::Value sensors = bad["sensors"];
    json::Value samples = sensors["samples"];
    json::Value hot = json::Value::makeObject();
    hot.set("time", json::Value("2026-11-02T22:00:00+09:00"));
    hot.set("cpu_temp", json::Value(98.0));
    hot.set("gpu_temp", json::Value(91.0));
    hot.set("throttling", json::Value(true));
    samples.push(hot);
    sensors.set("samples", samples);
    bad.set("sensors", sensors);
  } else {
    json::Value events = bad["events"];
    json::Value ev = json::Value::makeObject();
    ev.set("time", json::Value("2026-11-07T21:00:00+09:00"));
    ev.set("provider", json::Value("Display"));
    ev.set("id", json::Value(4101));
    ev.set("subject", json::Value("nvlddmkm"));
    events.push(ev);
    bad.set("events", events);
  }
  s2.verifyWithSnapshot(bad, nullptr, &vr, &err);
  check(vr.outcome == "recurred", "원인 신호 1건 → 재발", vr.outcome);
}

void testDriverHardwareSessions() {
  std::cout << "[세션] s7 GPU 드라이버: 롤백 점검 → 해결 → 이틀 관찰 검증\n";
  runFixFlow("s7_gpu_driver_bsod.json", "rollback_gpu_driver_quick@gpu_driver:nvlddmkm.sys",
             "gpu_driver:nvlddmkm.sys", "r_gpu_rollback", "2026-11-06T10:00:00+09:00",
             "s7_gpu_driver_after_fix.json");
  std::cout << "[세션] s5 과열: 팬 속도 점검 → 팬 곡선 조정 → 스로틀링 재발 검증\n";
  runFixFlow("s5_thermal_fps_drop.json", "fan_curve_test@thermal:thermal", "thermal:thermal",
             "r_fan_curve", "2026-11-02T20:55:00+09:00", "s5_thermal_after_fix.json");
}

void testSessionGuards() {
  std::cout << "[세션] 잘못된 호출 막기\n";
  const Rules rules = Rules::defaults();
  Session s;
  std::string err;
  Session::start(loadJson("s3_av_launch_fail.json"), rules, EngineVersion::V1, ExecutionPolicy(), "",
                 &s, &err);
  check(!s.applyFix("", 0, &err), "원인 확정 전 해결책 적용 거부");
  check(!s.reportCheck("없는점검", "solved", &err), "없는 점검 id 거부");
  const int next = s.nextCheckIndex();
  const std::string id = next >= 0 ? s.checkInstances()[next].check_id : "";
  check(!s.reportCheck(id, "maybe", &err), "잘못된 result 값 거부");
  check(s.reportCheck(id, "skipped", &err), "할 수 없는 점검은 skipped 로 건너뜀", err);
  check(!s.reportCheck(id, "solved", &err), "같은 점검을 두 번 보고하면 거부");

  json::Value noSymptom = loadJson("s3_av_launch_fail.json");
  json::Value sym = json::Value::makeObject();
  noSymptom.set("symptom", sym);
  Session bad;
  check(!Session::start(noSymptom, rules, EngineVersion::V1, ExecutionPolicy(), "", &bad, &err),
        "증상 유형 없는 스냅샷은 세션 시작 거부");
}

void testBayes() {
  std::cout << "[베이즈 갱신]\n";
  std::vector<double> b;
  b.push_back(0.5);
  b.push_back(0.3);
  b.push_back(0.2);
  std::vector<char> in(3, 0);
  in[0] = 1;
  const std::vector<double> neg = bayesUpdate(b, in, 0.9, false);
  check(neg[0] < 0.5 && neg[1] > 0.3, "'아님' → 커버 후보 확률 감소");
  const std::vector<double> pos = bayesUpdate(b, in, 0.9, true);
  check(pos[0] > 0.85, "'해결됨' → 커버 후보 확률 증가", std::to_string(pos[0]));
  double sum = 0;
  for (std::size_t i = 0; i < neg.size(); i++) sum += neg[i];
  check(std::fabs(sum - 1.0) < 1e-9, "합 = 1 유지");
}

void testFeedback() {
  std::cout << "[피드백 학습]\n";
  Rules r = Rules::defaults();
  const Diagnosis d = diagnoseFile("s1_anticheat_crash.json", ExecutionPolicy());
  const FeedbackResult up = applyFeedback(&r, d.symptom, *d.top(), true);
  check(up.ok && up.weight_after > up.weight_before, "해결됨 → 가중치 증가");
  const FeedbackResult down = applyFeedback(&r, d.symptom, *d.top(), false);
  check(down.weight_after < down.weight_before, "아님 → 가중치 감소");
}

void testTool() {
  std::cout << "[도구 인터페이스]\n";
  json::Value specs = toolSpecs();
  check(specs.size() == 7, "도구 7종 정의", std::to_string(specs.size()));

  json::Value args = json::Value::makeObject();
  args.set("snapshot_path", json::Value(g_data + "/samples/s1_anticheat_crash.json"));
  args.set("mode", json::Value("auto"));
  json::Value result;
  std::string err;
  check(runTool("diagnose", args, &result, &err), "diagnose 도구", err);
  check(result["plan"]["steps"][0]["action"]["execution"].asString() != "",
        "단계별 action.execution 포함");

  const std::string path = "ce_test_session.json";
  json::Value start = json::Value::makeObject();
  start.set("session_path", json::Value(path));
  start.set("snapshot_path", json::Value(g_data + "/samples/s1_anticheat_crash.json"));
  check(runTool("session_start", start, &result, &err), "session_start 도구", err);
  const std::string firstCheck = result["next_check"]["check_id"].asString();
  check(!firstCheck.empty(), "첫 점검 안내");

  json::Value rep = json::Value::makeObject();
  rep.set("session_path", json::Value(path));
  rep.set("check_id", json::Value("pause_anticheat@anticheat:vgk.sys"));
  rep.set("result", json::Value("solved"));
  check(runTool("session_report", rep, &result, &err), "session_report 도구", err);
  check(result["status"].asString() == "confirmed", "도구 호출로 원인 확정",
        result["status"].asString());

  json::Value fix = json::Value::makeObject();
  fix.set("session_path", json::Value(path));
  fix.set("applied_at", json::Value("2026-10-15T20:55:00+09:00"));
  check(runTool("session_apply_fix", fix, &result, &err), "session_apply_fix 도구", err);

  json::Value ver = json::Value::makeObject();
  ver.set("session_path", json::Value(path));
  ver.set("after_snapshot_path", json::Value(g_data + "/samples/s1_anticheat_after_fix.json"));
  check(runTool("session_verify", ver, &result, &err), "session_verify 도구", err);
  check(result["verify"]["outcome"].asString() == "resolved", "도구 호출로 해결 확인");
  std::remove(path.c_str());

  json::Value bad = json::Value::makeObject();
  check(!runTool("session_status", bad, &result, &err), "필수 인자 없으면 오류");
  check(!runTool("없는도구", bad, &result, &err), "없는 도구 이름은 오류");
}

void testBench() {
  std::cout << "[검증 지표]\n";
  std::vector<std::string> paths;
  const char* names[] = {"s1_anticheat_crash.json",   "s2_finsec_input_loss.json",
                         "s3_av_launch_fail.json",    "s4_display_util_flicker.json",
                         "s5_thermal_fps_drop.json",  "s6_mvp_av_hook_crash.json",
                         "s7_gpu_driver_bsod.json",   "s8_net_driver_drop.json",
                         "s9_power_reboot.json",      "s10_memory_whea.json",
                         "s11_storage_freeze.json"};
  for (int i = 0; i < 11; i++) paths.push_back(g_data + "/samples/" + names[i]);
  const BenchSummary sum = runBench(paths, Rules::defaults());
  check(sum.n == 11, "시나리오 11건", std::to_string(sum.n));
  check(sum.n_stage[1] == 4 && sum.n_stage[2] == 3 && sum.n_stage[3] == 4,
        "단계별 1차 4 / 2차 3 / 3차 4건");
  check(sum.top1_stage[1] == 4 && sum.top1_stage[2] == 3 && sum.top1_stage[3] == 4,
        "단계별 1순위 정답 수");
  check(sum.layer_accuracy >= 0.99, "층 판정 11/11", percentText(sum.layer_accuracy));
  check(sum.top1 >= 0.99, "Top-1 11/11", percentText(sum.top1));
  check(sum.avg_cost_v1 < sum.avg_cost_base, "v1 누적 비용 < 커뮤니티 표준 순서");
  check(sum.avg_exp_v1 <= sum.avg_exp_v0 + 1e-6, "v1 기대 비용 <= v0 기대 비용");
}

}  // namespace

int main(int argc, char** argv) {
  g_data = argc > 1 ? argv[1] : "data";
  testJson();
  testRules();
  testScenarios();
  testDriverHardwareScenarios();
  testExecutionPolicy();
  testSessionEndToEnd();
  testSessionRecurrence();
  testDriverHardwareSessions();
  testSessionGuards();
  testBayes();
  testFeedback();
  testTool();
  testBench();
  std::cout << "\n결과: " << g_passed << " 통과 / " << g_failed << " 실패\n";
  return g_failed == 0 ? 0 : 1;
}
