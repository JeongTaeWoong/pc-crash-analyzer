"""Sections A and D of docs/final-ppt-prompt.md, written from the three-way tables (eval/three_way.py) so that every
number on the slides comes from one place (added 2026-12-06).

    python eval/three_way_md.py --posthoc <threeway-table.json> [--live <table.json>] [--idle <table.json>]
                                [--cc-runs "eval/runs/20261206-*-CC*-*"] [--engine-ms 12] [--first-engine 11/12]

--posthoc takes ONE table: run three_way.py with all the repetition plans (--plan a,b,c) to get it.
Reads only - nothing is paid for. Prints markdown (Korean: it is pasted into a Korean document).
The seconds from the mark to the saved record are read from collector.log and result.json of the incidents' case folders;
--cc-runs counts in how many Claude Code runs a user-profile path came back in what its commands returned.
Development cases only: these numbers say which kind of incident which way can explain, they are not performance.
"""
import argparse
import glob
import json
import os
import re
import statistics
from collections import defaultdict
from datetime import datetime

S, H = "claude-sonnet-5-5", "claude-haiku-5-5"
ORDER = ["web-chrome-many-tabs", "mem-pressure", "hang-wait-message", "real-blender-bgscene", "crash-plugin", "cpu-hog",
         "real-node-rmsync", "real-git-maintenance", "hang-wait-process", "mem-leak-mid", "disk-hog", "hang"]
KIND = {"office1": "사무", "design1": "디자인", "dev1": "개발", "video1": "영상"}
NAME = {"web-chrome-many-tabs": ("탭 24개", "Chrome 탭 24개로 메모리 부족"), "mem-pressure": ("메모리 점유", "배경 프로그램이 메모리를 다 씀"),
        "hang-wait-message": ("기다리다 멈춤", "다른 프로그램의 답을 기다리다 멈춤"), "real-blender-bgscene": ("Blender 꺼짐", "Blender 가 꺼짐(실제 버그)"),
        "crash-plugin": ("플러그인 꺼짐", "플러그인 안에서 꺼짐"), "cpu-hog": ("CPU 점유", "배경 프로그램이 CPU 를 다 씀"),
        "real-node-rmsync": ("Node.js 꺼짐", "Node.js 가 꺼짐(실제 버그)"), "real-git-maintenance": ("Git 꺼짐", "Git 이 꺼짐(실제 버그)"),
        "hang-wait-process": ("기다리다 멈춤", "다른 프로세스를 기다리다 멈춤"), "mem-leak-mid": ("메모리 누수", "배경 프로그램의 메모리 누수"),
        "disk-hog": ("디스크 점유", "한 프로그램이 디스크를 계속 읽고 씀"), "hang": ("스스로 멈춤", "창이 스스로 응답 없음")}
SYM = {"top1": "○", "not found": "×", "wrong": "!"}
SLOW = {"web-chrome-many-tabs", "mem-pressure", "cpu-hog", "mem-leak-mid", "disk-hog"}
LOAD3 = {"mem-pressure", "cpu-hog", "disk-hog"}


def load(p):
    return [r for r in json.load(open(p, encoding="utf-8")) if r.get("made")] if p else []


def cells(rows, way, grp=None, only=None):
    out = []
    for r in rows:
        if way not in r["cells"]:
            continue
        if grp is not None and r["windows_recorded"] != grp:
            continue
        if only is not None and r["scenario"] not in only:
            continue
        out.append((r, r["cells"][way]))
    return out


def tally(cs):
    m = defaultdict(int)
    for _, c in cs:
        m[c.get("mark")] += 1
    return len(cs), m["top1"], m["wrong"]


def avg(cs, key):
    v = [c[key] for _, c in cs if isinstance(c.get(key), (int, float))]
    return sum(v) / len(v) if v else None


def cmds(cs):
    v = [len(c["commands"]) for _, c in cs if c.get("commands") is not None]
    return sum(v) / len(v) if v else None


def won(usd):
    return usd * 1450


def dump_seconds(rows):
    """Seconds from each mark to its record being saved, for the incidents whose case folder is still there."""
    vals = []
    for r in rows:
        folder = r.get("case_dir")
        if not folder or not os.path.isdir(folder):
            continue
        try:
            log = open(os.path.join(folder, "collector.log"), encoding="utf-8", errors="replace").read()
            res = json.load(open(os.path.join(folder, "result.json"), encoding="utf-8-sig"))
        except (OSError, ValueError):
            continue
        marks = {d.get("name"): d.get("mark_time") for d in res.get("dumps") or []}

        def ts(s):
            return datetime.fromisoformat(s[:26] + s[-6:] if len(s) > 32 else s)
        for m in re.finditer(r"\[dump\] (\{.*\})", log):
            try:
                d = json.loads(m.group(1))
                mt = marks.get(re.split(r"[\\/]", d["dir"])[-1])
                if mt:
                    vals.append((ts(d["completedAt"]) - ts(mt)).total_seconds())
            except (ValueError, KeyError):
                continue
    return sorted(vals)


def up_minutes(rows):
    """Minutes from the clone's boot to the (last) mark of each incident."""
    vals = []
    for r in rows:
        try:
            res = json.load(open(os.path.join(r.get("case_dir") or "", "result.json"), encoding="utf-8-sig"))
        except (OSError, ValueError):
            continue
        marks = sorted(d["mark_time"] for d in res.get("dumps") or [] if d.get("mark_time"))
        if not res.get("boot_at") or not marks:
            continue

        def ts(s):
            return datetime.fromisoformat(s[:26] + s[-6:] if len(s) > 32 else s)
        vals.append((ts(marks[-1]) - ts(res["boot_at"])).total_seconds() / 60)
    return sorted(vals)


def count_paths(pattern):
    """(runs with a user-profile path in what the commands returned, runs) over the Claude Code run folders."""
    pat = re.compile(r"Users[\\/]+([A-Za-z0-9_.-]+)")
    tot = hit = 0
    for d in sorted(glob.glob(pattern)):
        try:
            lines = open(os.path.join(d, "stream.jsonl"), encoding="utf-8", errors="replace").read().splitlines()
        except OSError:
            continue
        tot += 1
        results = []
        for ln in lines:
            ln = ln.strip()
            if not ln.startswith("{"):
                continue
            try:
                o = json.loads(ln)
            except ValueError:
                continue
            content = (o.get("message") or {}).get("content")
            for c in content if isinstance(content, list) else []:
                if isinstance(c, dict) and c.get("type") == "tool_result":
                    results.append(json.dumps(c.get("content"), ensure_ascii=False))
        if [x for x in pat.findall(" ".join(results)) if x.lower() not in ("public", "default", "all")]:
            hit += 1
    return hit, tot


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--posthoc", required=True)
    ap.add_argument("--live")
    ap.add_argument("--idle")
    ap.add_argument("--cc-runs", default="", help="glob of Claude Code run folders, to count user-profile paths in what the commands returned")
    ap.add_argument("--engine-ms", type=float, default=12)
    ap.add_argument("--first-engine", default="11/12", help="what the engine of that hour scored on the first twelve incidents")
    a = ap.parse_args()
    rows, live, idle = load(a.posthoc), load(a.live), load(a.idle)
    dumps = dump_seconds(rows + live + idle)
    paths = count_paths(a.cc_runs) if a.cc_runs else None
    up, up_idle = up_minutes(rows), up_minutes(idle)
    N = len(rows)
    plans = sorted({r["plan"] for r in rows})
    reps = len(plans)
    first = [r for r in rows if r["plan"] == plans[0]]
    later = [r for r in rows if r["plan"] != plans[0]]
    rec_n = sum(1 for r in rows if r["windows_recorded"])
    un_n = N - rec_n

    def t(way, grp=None, rs=rows, only=None):
        return tally(cells(rs, way, grp, only))
    a0s, a0h = t(f"A0:{S}"), t(f"A0:{H}")
    ccs, cch = t(f"CC:{S}"), t(f"CC:{H}")
    a4h, a4s = t(f"A4:{H}"), t(f"A4:{S}")
    eng_later = t("engine", rs=later)
    ccts, ccth = t(f"CCt:{S}"), t(f"CCt:{H}")
    a0ts, a0th = t(f"A0t:{S}"), t(f"A0t:{H}")
    # what Claude Code (Sonnet) named when wrong
    victim = defender = other = 0
    for r, c in cells(rows, f"CC:{S}"):
        if c.get("mark") != "wrong":
            continue
        f = str(c.get("first") or "").lower()
        v = str(r.get("victim") or "").lower().replace(".exe", "")
        if v and v in f:
            victim += 1
        elif "msmpeng" in f or "defender" in f:
            defender += 1
        else:
            other += 1
    hv = dv = ho = 0
    for r, c in cells(rows, f"CC:{H}"):
        if c.get("mark") != "wrong":
            continue
        f = str(c.get("first") or "").lower()
        v = str(r.get("victim") or "").lower().replace(".exe", "")
        if v and v in f:
            hv += 1
        elif "msmpeng" in f or "defender" in f:
            dv += 1
        else:
            ho += 1
    P = print
    P("### A. 같은 사고에 세 방법 (개발용 · 12/6 · 실험실 가상 PC)")
    P()
    P("개발용 · 사후의 숫자다. 성능이 아니라 \"어떤 종류의 사고를 어느 방식이 설명할 수 있는가\"를 보인다. 본편 슬라이드는 **같은 모델(Sonnet)끼리**의 값을 쓰고, 제품의 기본 모델(Haiku)의 값은 그 옆에 작게 적는다.")
    P()
    P(f"- A-0 실험의 크기: 사용자 PC 유형 넷(사무 · 디자인 · 개발 · 영상)의 가상 PC × 사고 3종 = 12종을 {reps}번씩 만들어 **{N}건**. 사고마다 세 방법을 모두 걸고 같은 채점 코드로 채점했다.")
    P("  ②는 흉내가 아니라 실제 Claude Code(2.1.325)를 그 가상 PC 안에서 돌린 것이고, 사고가 끝나고 1~2분 뒤에 물었다(사람이 보통 묻는 때). 들은 말은 ①과 같은 한 문장이다.")
    P(f"- A-1 ① 증상만 들은 AI: 범인을 1순위로 **{a0s[1]}/{a0s[0]}**(Sonnet), {a0h[1]}/{a0h[0]}(Haiku). 틀린 지목도 {a0s[2] + a0h[2]} — 모두 \"이 설명만으로는 알 수 없다, 작업 관리자를 열어 보라\"고 답했다.")
    P(f"- A-2 ② 그 PC 에 깔린 Claude Code(Sonnet): 범인을 1순위로 **{ccs[1]}/{ccs[0]}**, 다른 프로그램을 범인으로 지목 **{ccs[2]}건**." + (f" Haiku 로 돌리면 {cch[1]}/{cch[0]} · 틀린 지목 {cch[2]}건." if cch[0] else ""))
    P(f"- A-3 ③ 제품(기록 + 엔진 + AI): Sonnet **{a4s[1]}/{a4s[0]}** · Haiku **{a4h[1]}/{a4h[0]}**(제품의 기본 모델). 틀린 지목 {a4s[2] + a4h[2]}."
      + (f" Sonnet 이 못 찾은 {a4s[0] - a4s[1] - a4s[2]}건은 디스크 점유다 — 엔진은 그 프로그램을 1순위로 냈지만 AI 단계가 \"디스크가 포화되지 않았다\"며 지목하지 않았다." if a4s[0] - a4s[1] - a4s[2] else ""))
    P(f"  엔진만(AI 없이 · 요금 0): 처음 12건에서 {a.first_engine} — 놓친 1건(디스크 점유)으로 규칙을 고쳤고(C-3), 그 뒤 새로 만든 {eng_later[0]}건에서는 **{eng_later[1]}/{eng_later[0]}**.")
    P("- A-4 묶음별. 묶음은 답이 아니라 수집기의 기록에 Windows 의 Application Error(1000) · Application Hang(1002) 이벤트가 있는가로 나눈다.")
    for label, g, n in (("Windows 가 적어 둔 사고", True, rec_n), ("기록이 없는 사고(느려짐 · 스스로 처리한 크래시 · 종료 코드만 남긴 종료)", False, un_n)):
        x0, xc, x4 = t(f"A0:{S}", g), t(f"CC:{S}", g), t(f"A4:{S}", g)
        h0, hc, h4 = t(f"A0:{H}", g), t(f"CC:{H}", g), t(f"A4:{H}", g)
        kinds = len({(r["clone"], r["scenario"]) for r in rows if r["windows_recorded"] == g})
        P(f"  - {label}({kinds}종 · {n}건) — Sonnet: ① {x0[1]}/{x0[0]} · ② **{xc[1]}/{xc[0]}**(틀린 지목 {xc[2]}) · ③ **{x4[1]}/{x4[0]}**. Haiku: ② {hc[1]}/{hc[0]}(틀린 지목 {hc[2]}) · ③ {h4[1]}/{h4[0]}.")
    P(f"  - ②(Sonnet)의 틀린 지목 {ccs[2]}건의 내용: 기다리다 멈춘 사고 {sum(1 for r, _ in cells(rows, f'CC:{S}') if r['scenario'].startswith('hang-wait'))}건 중 {victim}건에서 **멈춘 쪽(피해자)** 을 지목 — Windows 의 \"응답 없음\" 기록에 적힌 이름이 피해자다. **Defender** 를 지목 {defender}건 — 사고가 끝난 PC 에서 CPU 누적 시간이 가장 큰 프로세스다."
      + (f" 그 밖 {other}건." if other else ""))
    if live:
        ls, lh = tally(cells(live, f"CCl:{S}")), tally(cells(live, f"CCl:{H}"))
        la4, le = tally(cells(live, f"A4:{H}")), tally(cells(live, "engine"))
        ps = t(f"CC:{S}", only=LOAD3)
        P(f"- A-5 느린 중에 물으면(같은 부하를 걸어 둔 채 \"지금도 그렇다\"고 물음 — 메모리 · CPU · 디스크 점유를 2건씩, {len(live)}건): ② **{ls[1]}/{ls[0]}**(Sonnet) · {lh[1]}/{lh[0]}(Haiku). 같은 세 종류를 끝난 뒤에 물으면 ② {ps[1]}/{ps[0]}.")
        P(f"  → ②가 못 찾는 까닭은 조사 능력이 아니다. 사고가 끝나면 PC 에 남는 것이 없다. 같은 {len(live)}건에서 ③은 끝난 뒤의 기록으로 {la4[1]}/{la4[0]}(엔진만 {le[1]}/{le[0]}).")
    if idle:
        i_s = tally(cells(idle, f"CC:{S}"))
        i4, i4s, ie = tally(cells(idle, f"A4:{H}")), tally(cells(idle, f"A4:{S}")), tally(cells(idle, "engine"))
        missed = [NAME[r["scenario"]][0] for r, c in cells(idle, f"A4:{S}") if c.get("mark") != "top1"]
        ps = t(f"CC:{S}", only=SLOW)
        P(f"- A-5b 켠 지 오래된 PC 에서(사고 전에 15~30분 켜 둠" + (f" · 사고가 표시된 때는 켠 지 {up_idle[0]:.0f}~{up_idle[-1]:.0f}분 뒤" if up_idle else "") + f" — 느려짐 {len(idle)}건): ② {i_s[1]}/{i_s[0]} · 틀린 지목 {i_s[2]}(방금 켠 PC 의 같은 종류 {ps[1]}/{ps[0]} · 틀린 지목 {ps[2]}). ③ Sonnet {i4s[1]}/{i4s[0]} · Haiku {i4[1]}/{i4[0]}"
          + (f"(Sonnet 이 못 찾은 것: {' · '.join(missed)} — A-3 과 같은 종류)" if missed else "") + f", 엔진만 {ie[1]}/{ie[0]}.")
    P(f"- A-6 사용자가 \"쓰던 프로그램 이름\"까지 말해 주면(기록에 그 이름이 있는 {ccts[0]}건): ② {ccts[1]}/{ccts[0]}(Sonnet)" + (f" · {ccth[1]}/{ccth[0]}(Haiku)" if ccth[0] else "") + f", ① {a0ts[1]}/{a0ts[0]}(Sonnet) · {a0th[1]}/{a0th[0]}(Haiku). 느려짐 사고에는 말해 줄 이름이 없다(범인은 사용자가 쓰던 프로그램이 아니다).")
    unread = sum(1 for _, c in cells(rows, f"CCt:{S}") if c.get("mark") == "no_answer")
    if unread:
        P(f"  ②(Sonnet)의 못 맞힌 {ccts[0] - ccts[1]}건 가운데 {unread}건은 답의 형식(JSON)이 깨져 채점 코드가 읽지 못한 것이다 — 사람이 읽으면 둘 다 \"알 수 없다\"(후보 없음)여서 못 찾음으로 센다.")
    P(f"- A-7 사고별(6장의 점 격자 — Sonnet 끼리, 한 글자가 반복 한 번: ○ 맞힘 · × 못 찾음 · ! 틀린 지목(괄호 안은 지목한 것). ◆ = Windows 가 적어 둔 사고):")
    P()
    P("  | 유형 | 화면의 짧은 이름 | 사고 | ① | ② | ③ |")
    P("  |---|---|---|---|---|---|")
    by = defaultdict(list)
    for r in sorted(rows, key=lambda r: (r["plan"], r["job"])):
        by[(r["clone"], r["scenario"])].append(r)

    def named(r, c):
        f = str(c.get("first") or "").lower()
        v = str(r.get("victim") or "").lower().replace(".exe", "")
        if v and v in f:
            return "멈춘 쪽"
        if "msmpeng" in f or "defender" in f:
            return "Defender"
        return "다른 프로그램"
    for key in sorted(by, key=lambda k: ORDER.index(k[1])):
        rs = by[key]
        rec = " ◆" if all(r["windows_recorded"] for r in rs) else (" (섞임)" if any(r["windows_recorded"] for r in rs) else "")

        def marks(way):
            out = []
            for r in rs:
                c = r["cells"].get(way)
                if c is None:
                    out.append("·")
                elif c.get("mark") == "wrong":
                    out.append(f"!({named(r, c)})")
                else:
                    out.append(SYM.get(c.get("mark"), "?"))
            return " ".join(out)
        P(f"  | {KIND[key[0]]} | {NAME[key[1]][0]} | {NAME[key[1]][1]}{rec} | {marks('A0:' + S)} | {marks('CC:' + S)} | {marks('A4:' + S)} |")
    P()
    P("- A-8 단서(각 장의 출처 줄과 부록 2 에 쓴다):")
    P(f"  - 개발용이다 — 발표에서 \"성능\"이라고 부르는 숫자는 B 절(시험용)뿐이다. {N}건은 12종을 {reps}번씩 되풀이한 것이라 서로 독립이 아니다.")
    P("  - 가상 PC 는 저장 지점에서 켜진 지 " + (f"{up[0]:.0f}~{up[-1]:.0f}분(중앙값 {statistics.median(up):.0f}분)" if up else "몇 분") + " 뒤에 사고가 표시됐고, ②는 그 1~2분 뒤에 보았다. ②는 \"방금 부팅했다\"를 보았고 그것이 Defender 쪽 추정의 근거가 됐다" + ("(켠 지 오래된 PC 의 결과는 A-5b)." if idle else "(오래 켜 둔 PC 에서는 재지 않았다)."))
    P("  - 12종 중 8종은 가짜 제품 이름을 붙인 시험 프로그램이고, 실제 프로그램은 4종(Chrome · Blender · Node.js · Git)이다.")
    xr, x4r = t(f"CC:{S}", True), t(f"A4:{S}", True)
    P(f"  - Windows 가 적어 둔 사고에서도 ②는 {xr[1]}/{xr[0]}, ③은 {x4r[1]}/{x4r[0]} 이다. \"이 종류에서는 제품이 더 맞히는 것이 없다\"고 말하지 않고 \"Claude Code 도 {xr[0]}건 중 {xr[1]}건을 찾는다\"고 말한다.")
    P("  - ②에게 유리하게 둔 것: Claude Code 를 미리 깔아 두었고 명령 승인을 꺼 두었다. ②에게 불리한 것: 사고가 끝난 뒤에 물었다(A-5 가 그 반대 조건).")
    P("  - 꺼짐 · 멈춤 사고에서 제품의 기록에는 대상 프로그램이 들어 있다(제품에서는 사용자가 증상 창에서 고른다). 그 사고들은 A-6 과 견주는 것이 공정하다.")
    P("  - 엔진의 디스크 규칙(C-3)은 이 실험의 첫 12건에서 놓친 1건을 보고 넣었다. 그 1건에서 맞히는 것은 근거가 아니고, 근거는 그 뒤에 새로 만든 디스크 점유 사고들이다.")
    P()
    P("### D. 비용 · 시간 · 사용자가 한 일")
    P()
    c = {k: avg(cells(rows, k), "usd") for k in (f"A0:{H}", f"A0:{S}", f"CC:{H}", f"CC:{S}", f"A4:{H}", f"A4:{S}")}
    P(f"- D-1 답 하나의 요금(달러 — A 절 {N}건의 평균. Claude Code 는 스스로 보고한 값" + (f", Haiku 는 {cch[0]}건" if cch[0] != N else "") + "):")
    P()
    P("  | | Haiku | Sonnet |")
    P("  |---|---|---|")
    P(f"  | ① 증상만 들은 AI | {c['A0:' + H]:.4f} | {c['A0:' + S]:.3f} |")
    P(f"  | ② Claude Code | {c['CC:' + H]:.3f} | **{c['CC:' + S]:.3f}** |")
    P(f"  | ③ 제품(엔진 진단은 0, AI 설명을 누르면) | **{c['A4:' + H]:.4f}** | {c['A4:' + S]:.3f} |")
    P()
    P(f"  같은 모델끼리 견주면 ②는 ③의 약 **{c['CC:' + H] / c['A4:' + H]:.0f}배**(Haiku) · 약 **{c['CC:' + S] / c['A4:' + S]:.1f}배**(Sonnet). 제품의 기본값(Haiku)과 Claude Code(Sonnet) 사이는 약 {c['CC:' + S] / c['A4:' + H]:.0f}배.")
    P(f"  원화로(1달러 1,450원 어림): ③ 약 {won(c['A4:' + H]):.0f}원 · ② Haiku 약 {won(c['CC:' + H]):.0f}원 · ② Sonnet 약 {won(c['CC:' + S]):.0f}원. 화면에 쓸 때는 \"약 3원 대 약 {round(won(c['CC:' + S]), -1):.0f}원\".")
    P("  까닭: ②는 명령을 하나씩 돌리며 그때마다 문맥을 다시 보낸다(D-5). ①은 싸지만 답이 \"알 수 없다\"이다.")
    s_cc, s_cch = avg(cells(rows, f"CC:{S}"), "seconds"), avg(cells(rows, f"CC:{H}"), "seconds")
    s_a4 = avg(cells(rows, f"A4:{H}"), "seconds")
    s_a0 = avg(cells(rows, f"A0:{S}"), "seconds")
    P(f"- D-2 걸린 시간: ① 약 {s_a0:.0f}초(답은 \"알 수 없다\") · ② 물은 뒤 평균 **{s_cc:.0f}초**(Sonnet)" + (f" · {s_cch:.0f}초(Haiku)" if s_cch else "")
      + (f" · ③ 표시한 뒤 **{statistics.median(dumps):.0f}초**에 진단 화면(사고 뒤 30초를 마저 기록하는 시간 — 측정 중앙값 {statistics.median(dumps):.1f}초 · {dumps[0]:.1f}~{dumps[-1]:.1f}초 · 기록 {len(dumps)}개. 엔진 계산은 {a.engine_ms / 1000:.3f}초)" if dumps else " · ③ 표시한 뒤 약 30초에 진단 화면(사고 뒤 30초를 마저 기록하는 시간)")
      + f", AI 설명을 누르면 + {s_a4:.0f}초.")
    P("  → 시간은 ②와 ③이 비슷하다. **제품이 더 빠르다고 쓰지 않는다.**")
    n_cmd, n_cmdh = cmds(cells(rows, f"CC:{S}")), cmds(cells(rows, f"CC:{H}"))
    P("- D-4 사용자가 한 일(단계를 센 것이다 — 사용성 평가를 한 것이 아니다):")
    P()
    P("  | | 미리 | 사고가 났을 때 | 그 뒤 |")
    P("  |---|---|---|---|")
    P("  | ① 증상만 들은 AI | 없음 | 증상을 글로 적는다 | AI 가 시킨 확인(작업 관리자 등)을 직접 하고 다시 묻는다 |")
    P(f"  | ② Claude Code | 설치 · 로그인(구독이나 API 키) | 터미널을 열고 증상을 적는다 — 사고가 끝난 뒤면 늦다(A-5) | 명령 실행을 승인한다: 조사 한 번에 명령 평균 {n_cmd:.1f}번" + (f"(Haiku {n_cmdh:.1f}번)" if n_cmdh else "") + " — 실험에서는 승인을 꺼 두었다 |")
    P("  | ③ 제품 | 설치 한 번(관리자 권한 없이 — D-7) | 단축키 한 번. 꺼짐 · 멈춤은 수집기가 스스로 표시한다 | 증상을 고르고 진단을 읽는다. AI 설명 · 조치는 누를 때만 |")
    P()
    P("  화면에는 칸마다 낱말 둘셋으로 줄여 쓴다(예: ① \"직접 조사\" · ② \"터미널 + 명령 승인 4번\" · ③ \"단축키 1번\").")
    rc, tok = avg(cells(rows, f"CC:{S}"), "result_chars"), avg(cells(rows, f"CC:{S}"), "in_tokens")
    sc, tok4 = avg(cells(rows, f"A4:{H}"), "sent_chars"), avg(cells(rows, f"A4:{H}"), "in_tokens")
    P(f"- D-5 모델로 간 것: ②(Sonnet)는 조사 한 번에 명령 결과 평균 {rc / 1000:.0f}천 자를 읽어 보냈고, 오가는 동안 입력 토큰 합계는 평균 {tok / 1000:.0f}천. ③은 가린 요약 평균 {sc / 1000:.0f}천 자를 한 번 보낸다(입력 {tok4 / 1000:.0f}천 토큰).")
    P("  ③은 보내기 전에 보낼 내용과 예상 요금을 화면에 보여 주고, 사용자 폴더 경로의 사용자 이름을 가린다." + (f" ②의 명령 결과에는 조사 {paths[1]}번 중 {paths[0]}번 사용자 폴더 경로가 그대로 들어 있었다." if paths else ""))


main()
