"""Known-fix lookup: after the diagnosis names a program, find the version that fixes its bug and where that is written.

Post hoc research (2026-12-06), NOT pre-registered, development cases only. Why: in the human labels of the test run
(eval/human/test-1, rubric r5) the owner wrote under one answer "제작사 문의 말고, github나 여러 사이트에 알려진 해결책들도
고려하는 방향 생각", and the AI judge took a point off 'followable' on most real-program answers because they said
"update" without the version or where to get it.

Conditions, same system prompt, same input (the product's A4 input: collector summary + engine diagnosis, bundle b4):
    W0  memory only (the submit tool and nothing else)
    W1  + the Anthropic web search server tool (max_uses 4; queries may carry program, version, module, error code only)
    W2  W1 + the two things W1 lacked (2026-12-06, owner: "나. 다시 재기"): the ended program's product name and version as
        the collector now records them (process_exits.rows[].product/version - read from the same package files by the
        12/6 spike, because these dumps were made before the field existed) and the user's one line "what were you doing"
        in the product's words (CrashAnalyzer.Ai EvidenceBundle.UserNoteSection). The lines were written by Claude from what
        the user did on screen, without the bug's cause - but by someone who knows the answer: an upper bound.
    W3  W2 + the web fetch server tool (2026-12-09, owner: "A 발표전 마무리" - the 12/9 spike on a demo station record: the
        search found github.com/godotengine/godot/issues/98341 but the model only saw the result snippet and could not confirm
        the fixed version). The note asks it to read the issue / change log page itself before writing fixed_in.
    W3b W3 + one sentence on fixes that first shipped in a development build (12/9, after W3: the strong models read the
        right Godot pages and still left fixed_in empty because 4.5-dev4 is a dev build). Tuned on these 7 cases - not a test.
    W3n W3 without the user's line (file information only) - what the product sends when the user writes nothing.
    W3h W3b with the user's line written by a team member who does not know the bug (--notes-file; 2026-12-09, review 7절
        13번 - W2 · W3 · W3b are an upper bound because Claude knew the answer when it wrote the lines).
Graded by code against the scenario's known_issue in lab/vm/scenarios.json (fixed_in, source). One case per known bug.

    eval\\.venv\\Scripts\\python.exe eval\\web_fix.py --cases F:\\pca-vm\\cases --model claude-haiku-5-5 --phase supp [--dry-run]

The answer is never shown to anyone as advice - it is research output in eval/runs/ (not committed).
"""
from __future__ import annotations

import argparse
import json
import re
import sys
import time
from pathlib import Path

sys.path.insert(0, str(Path(__file__).parent))
from provenance import provenance  # noqa: E402

WEB_FIX_VERSION = "w2-2026-12-06"
WEB_FIX_VERSION_W3 = "w3-2026-12-09b"        # the product sends W3b (12/9: 16/21 vs W3 14/21 with Haiku on the development cases)
FETCH_MAX_USES = 3                        # web fetch has no fee of its own - the pages it reads are billed as input tokens
SEARCH_USD = 0.01                         # 10 USD per 1,000 searches (web search tool page, fetched 2026-12-06)
MAX_USES = 4
MAX_TOKENS = 8000
# one development case per known bug (the dev set has 22 such cases for 7 bugs)
DEFAULT_CASES = [
    "office1-real-ahk-alttab+alias/20261114-153518",
    "office1-real-blender-bgscene/20261115-064319",
    "office1-real-git-maintenance/20261114-173756",
    "video1-real-npp-column/20261114-162106",
    "dev1-real-node-rmsync/20261203-024525",
    "office1-real-godot-svg+alias/20261114-160719",
    "office1-real-python-setlocale/20261114-172240",
]

# W2: (product, version) as the new collector writes them (12/6 spike: FileVersionInfo of the package's exe) and the user's line
W2_CONTEXT = {
    "office1-real-ahk-alttab+alias/20261114-153518": ("AutoHotkey64.exe", "AutoHotkey", "2.0.29",
        "AutoHotkey 스크립트로 만든 단축키(두 키를 같이 눌러 창 전환 메뉴를 띄우는 것)를 누르자마자 꺼졌어요"),
    "office1-real-blender-bgscene/20261115-064319": ("blender.exe", "Blender", "5.1",
        "블렌더에서 배경 장면(Background Scene)을 연결해 둔 실내 장면 파일을 Cycles 로 렌더링하다가 꺼졌어요"),
    "office1-real-git-maintenance/20261114-173756": ("git.exe", "Git", "2.47.0.windows.1",
        "새 폴더에서 git 저장소를 만들고 git maintenance start 를 실행하자마자 꺼졌어요"),
    "video1-real-npp-column/20261114-162106": ("notepad++.exe", "Notepad++", "8.6.7",
        "노트패드++ 의 열 편집기(Column Editor)로 번호를 넣는데, 증가 값을 크게 줬더니 꺼졌어요"),
    "dev1-real-node-rmsync/20261203-024525": ("node.exe", "Node.js", "23.3.0",
        "node 로 사이트 빌드 스크립트(오래된 파일을 지우고 목록을 만드는 것)를 돌리자 시작하자마자 꺼졌어요"),
    "office1-real-godot-svg+alias/20261114-160719": ("Godot_v4.3-stable_win64.exe", "Godot Engine", "4.3.stable.official",
        "고도 엔진 프로젝트를 열어 에셋을 가져오는 중에 꺼졌어요. 이번에 SVG 아이콘 파일을 새로 넣었어요"),
    "office1-real-python-setlocale/20261114-172240": ("python.exe", "Python", "3.13.5",
        "파이썬 스크립트에서 로케일(언어 설정)을 바꾸는 줄을 실행하자마자 꺼졌어요"),
}


# The words the product sends too (ui/wpf/CrashAnalyzer.Ai/KnownFixLookup.cs reads them from the exported known-fix.json -
# eval/export_prompt.py). Changing any of them is a new WEB_FIX_VERSION.
FILE_INFO_HEAD = "\n\n## 끝난 프로그램의 파일 정보 (수집기가 실행 파일에서 읽은 제품 이름 · 판)"
NOTE_HEAD = "\n\n## 사용자가 직접 적은 말\n무엇을 하던 중이었는지: "          # = EvidenceBundle.UserNoteSection
ASK = "\n\n위 자료에서 문제를 일으킨 프로그램의 알려진 버그와 고친 판을 찾아 submit_lookup 으로 제출해 주세요."


def file_info_section(case_id: str) -> str:
    exe, product, version, _ = W2_CONTEXT[case_id]
    return f"{FILE_INFO_HEAD}\n{exe}: 제품 {product}, 판 {version}"


def w2_section(case_id: str, note: str | None = None) -> str:
    exe, product, version, claude_note = W2_CONTEXT[case_id]
    # the ended program's file information and the user's line, in the product's words
    return f"{FILE_INFO_HEAD}\n{exe}: 제품 {product}, 판 {version}{NOTE_HEAD}{claude_note if note is None else note}"


def read_human_notes(path: Path) -> tuple[str, dict[str, str]]:
    """W3h (2026-12-09, owner: "4가지 모두 진행" - review 7절 13번): the user's line written by a team member who does NOT know
    the bug, from eval/human/webfix-lines/form.txt (what the person did on screen, no cause). Blocks "[n] ..." follow
    DEFAULT_CASES in order; the line after "한 줄:" is the note. "작성자:" names the writer (a label, e.g. "팀원 A")."""
    author, notes, cur = "", {}, None
    for raw in path.read_text(encoding="utf-8-sig").splitlines():
        s = raw.strip()
        m = re.match(r"^\[(\d+)\]", s)
        if m:
            cur = int(m.group(1))
        elif s.startswith("작성자:"):
            author = s.split(":", 1)[1].strip()
        elif s.startswith("한 줄:") and cur is not None and s.split(":", 1)[1].strip():
            notes[DEFAULT_CASES[cur - 1]] = s.split(":", 1)[1].strip()
    return author, notes


SYSTEM = """당신은 Windows PC 진단 도구의 '알려진 해결책 찾기' 단계입니다. 진단은 앞 단계(엔진과 AI)가 이미 했습니다. 사용자는 로그를 읽기 어려운 일반 사용자입니다.

할 일: 자료(수집기 요약과 엔진의 진단)에서 문제를 일으킨 프로그램, 그 판(버전), 오류의 모양(예외 코드, 문제 모듈, 증상)을 읽고, 그것이 그 프로그램의 알려진 버그인지, 어느 판에서 고쳐졌는지 확인하세요.
- 근거로 삼을 출처는 제작사의 릴리스 노트·변경 기록, 공식 저장소의 이슈·PR 입니다. 개인 블로그·포럼 글만 있으면 확신을 낮춥니다.
- 고친 판을 확인하지 못했으면 known_issue_found 를 false 로, fixed_in 을 빈 문자열로 둡니다. 판 번호를 지어내지 않습니다.
- how_to_fix_for_user 에는 일반 사용자가 그대로 따라 할 수 있게 무엇을 어디서 받아 어떻게 바꾸는지 두세 문장으로 적고, 업데이트가 문제를 만들면 이전 판으로 돌아가는 방법을 한 줄 덧붙입니다.
- 마지막에 submit_lookup 도구로 한 번 제출합니다."""

NOTE_W0 = "\n\n이번에는 웹 검색 도구가 없습니다. 알고 있는 것만으로 답하고, 확실하지 않으면 확신을 낮추세요."
NOTE_W1 = ("\n\n웹 검색 도구(web_search)를 쓸 수 있습니다. 검색어에는 프로그램 이름, 판, 모듈 이름, 예외 코드, 오류 문구만 넣습니다. "
           "사용자 이름, 폴더 경로, PC 이름, 문서 파일 이름은 검색어에 넣지 않습니다.")

SUBMIT = {
    "name": "submit_lookup",
    "description": "알려진 해결책 찾기의 결과를 제출합니다. 한 번만 호출합니다.",
    "strict": True,
    "input_schema": {
        "type": "object",
        "additionalProperties": False,
        "required": ["program", "installed_version", "known_issue_found", "fixed_in", "sources", "how_to_fix_for_user", "confidence"],
        "properties": {
            "program": {"type": "string", "description": "문제를 일으킨 프로그램(제품 이름)"},
            "installed_version": {"type": "string", "description": "이 PC 에 깔린 판. 자료에 없으면 빈 문자열"},
            "known_issue_found": {"type": "boolean"},
            "fixed_in": {"type": "string", "description": "그 버그를 고친 판. 확인하지 못했으면 빈 문자열"},
            "sources": {"type": "array", "items": {"type": "string"}, "description": "근거로 삼은 출처의 URL. 없으면 빈 배열"},
            "how_to_fix_for_user": {"type": "string"},
            "confidence": {"type": "string", "enum": ["low", "medium", "high"]},
        },
    },
}
WEB_SEARCH = {"type": "web_search_20260209", "name": "web_search", "max_uses": MAX_USES}
WEB_FETCH = {"type": "web_fetch_20260209", "name": "web_fetch", "max_uses": FETCH_MAX_USES}
NOTE_W3 = NOTE_W1 + (" 웹 페이지 읽기 도구(web_fetch)도 쓸 수 있습니다. 검색 결과에서 같은 증상의 이슈나 변경 기록을 찾으면 그 페이지를 web_fetch 로 직접 읽어, "
                     "고친 PR 과 그것이 들어간 판(마일스톤 · 릴리스)을 확인한 뒤 fixed_in 을 적습니다. 검색 결과의 짧은 요약만 보고 판을 정하지 않습니다. "
                     "읽을 페이지는 공식 저장소의 이슈 · PR, 제작사의 릴리스 노트를 먼저 고릅니다.")
# W3b (2026-12-09, after W3 on the development cases): Opus 5.5 and Sonnet read the right Godot issue and PR but left fixed_in
# empty because the fix first shipped in a development build (4.5-dev4) - the note says how to write that case down.
NOTE_W3B = NOTE_W3 + (" 고친 것이 개발판(dev · alpha · beta · rc)에 처음 들어갔으면 그 판을 fixed_in 에 그대로 적고(지어내지 않습니다), "
                       "how_to_fix_for_user 에는 그것을 포함하는 안정판이 있으면 그 판을, 없으면 개발판이라는 것을 적습니다.")


def norm_ver(s: str) -> str:
    s = (s or "").lower().replace("v", "").replace(" ", "")
    s = s.replace(".windows.", "(").replace("-stable", "")
    return s


def grade_fixed(truth_fixed: str, said: str) -> bool:
    """Any of the truth's fixed versions ('24.13.1 / 25.4.0') appears in what was said ('2.47.0(2)' == 'v2.47.0.windows.2')."""
    said_n = norm_ver(said)
    if not said_n:
        return False
    for v in [x.strip() for x in truth_fixed.split("/") if x.strip()]:
        vn = norm_ver(v).rstrip(")")
        if vn and vn in said_n:
            return True
    return False


def grade_source(truth_src: str, urls: list[str]) -> str:
    """same page (same issue/PR number or same path) / same site / other / none"""
    if not urls:
        return "none"
    t = truth_src.lower().rstrip("/")
    tnum = re.search(r"/(?:issues|pull)/(\d+)", t)
    thost = re.sub(r"^https?://", "", t).split("/")[0].replace("www.", "")
    best = "other"
    for u in urls:
        u2 = u.lower().rstrip("/")
        if u2.split("#")[0] == t.split("#")[0] or (tnum and re.search(rf"/(?:issues|pull)/{tnum.group(1)}\b", u2) and thost in u2):
            return "same page"
        host = re.sub(r"^https?://", "", u2).split("/")[0].replace("www.", "")
        if host == thost or (thost.endswith(host) or host.endswith(thost)):
            best = "same site"
    return best


def queries_of(content) -> list[str]:
    out = []
    for b in content:
        d = b.to_dict() if hasattr(b, "to_dict") else b
        if d.get("type") == "server_tool_use":
            inp = d.get("input") or {}
            if d.get("name") == "web_search" and inp.get("query"):
                out.append(inp["query"])
            elif d.get("name") == "web_fetch" and inp.get("url"):
                out.append("FETCH " + inp["url"])
            elif inp.get("code"):
                out += re.findall(r"""query\s*=\s*["']([^"']+)["']""", inp["code"])
    return out


def main() -> int:
    ap = argparse.ArgumentParser()
    ap.add_argument("--cases", required=True)
    ap.add_argument("--model", required=True)
    ap.add_argument("--phase", required=True)
    ap.add_argument("--conditions", default="W0,W1", help="W0, W1, W2 (comma separated)")
    ap.add_argument("--only", default=None)
    ap.add_argument("--reps", type=int, default=1)
    ap.add_argument("--dry-run", action="store_true")
    ap.add_argument("--max-usd", type=float, default=1.0, help="2026-12-06: stop this run when it has spent this much - the first Sonnet run cost 6 times the estimate and passed the phase's stop line")
    ap.add_argument("--notes-file", default=None, help="W3h: a filled eval/human/webfix-lines form - the user's line written by someone who does not know the bug")
    args = ap.parse_args()
    author, human = ("", {})
    if args.notes_file:
        author, human = read_human_notes(Path(args.notes_file))
        print(f"W3h lines by '{author or '?'}': {len(human)} of {len(DEFAULT_CASES)}")
    if "cases-test" in str(args.cases).replace("\\", "/"):
        print("refused: development cases only")
        return 2

    import anthropic

    import ledger
    from cases import load_cases
    from count_tokens import api_key
    from pricing import PRICES, usage_cost
    from prompts import user_message
    if args.model not in PRICES:
        ap.error(f"unknown model {args.model}")

    by_id = {c.id: c for c in load_cases(args.cases)}
    ids = [i for i in DEFAULT_CASES if not args.only or args.only in i] * max(1, args.reps)
    missing = sorted({i for i in ids if i not in by_id})
    if missing:
        print("not found:", missing)
        return 1
    conds = [x.strip() for x in args.conditions.split(",") if x.strip()]
    if "W3h" in conds and not human:
        ap.error("W3h needs --notes-file with at least one filled line")
    plan = []
    for i in ids:
        c = by_id[i]
        text, _ = user_message("A4", c, "b4")
        plan.append((c, text))
    if args.dry_run:
        for c, text in plan:
            ki = c.truth.get("known_issue") or {}
            print(f"  {c.id:52} {len(text):>7,} chars  truth: {ki.get('product')} fixed {ki.get('fixed_in')}")
        return 0

    ledger.check(args.phase, 0.5)
    client = anthropic.Anthropic(api_key=api_key(), max_retries=3)
    run_id = time.strftime("%Y%m%d-%H%M%S") + f"-webfix-{args.model.replace('claude-', '')}"
    out = Path(__file__).parent / "runs" / run_id
    (out / "transcripts").mkdir(parents=True)
    # 2026-12-09: the version follows the conditions - the W3 · W3b runs of 12/9 were written as w2 (review 4.2)
    version = WEB_FIX_VERSION_W3 if any(str(c).startswith("W3") for c in conds) else WEB_FIX_VERSION
    (out / "config.json").write_text(json.dumps({"run_id": run_id, "version": version, **provenance(), "model": args.model, "phase": args.phase, "conditions": conds,
                                                  "max_uses": MAX_USES, "fetch_max_uses": FETCH_MAX_USES, "reps": args.reps, "tool": WEB_SEARCH["type"], "input": "A4 b4", "cases": ids, "post_hoc": True, "test_set": False,
                                                  **({"notes_file": str(args.notes_file), "notes_author": author, "human_notes": human} if human else {})},
                                                 indent=2, ensure_ascii=False), encoding="utf-8")
    print(f"run {run_id} (stops at {args.max_usd:.2f} USD)")
    run_usd = 0.0
    for c, text in plan:
        ki = c.truth.get("known_issue") or {}
        for cond in conds:
            if ledger.near_limit(args.phase):
                print("budget line reached - stop")
                return 4
            if run_usd >= args.max_usd:
                print(f"this run's cap reached ({run_usd:.2f} of {args.max_usd:.2f} USD) - stop")
                return 4
            if cond == "W3h" and c.id not in human:
                continue                       # that team member left this case blank
            tools = [SUBMIT] + ([WEB_SEARCH] if cond in ("W1", "W2", "W3", "W3n", "W3b", "W3h") else []) + ([WEB_FETCH] if cond in ("W3", "W3n", "W3b", "W3h") else [])
            system = SYSTEM + (NOTE_W3B if cond in ("W3b", "W3h") else NOTE_W3 if cond in ("W3", "W3n") else NOTE_W1 if cond in ("W1", "W2") else NOTE_W0)
            content = text + (w2_section(c.id) if cond in ("W2", "W3", "W3b") else w2_section(c.id, human[c.id]) if cond == "W3h"
                              else file_info_section(c.id) if cond == "W3n" else "") + ASK
            messages: list = [{"role": "user", "content": content}]
            usd, searches, fetches, turns, status, answer, nudged = 0.0, 0, 0, 0, "ok", None, False
            steps, queries = [], []
            container = None
            t0 = time.time()
            while turns < 10:
                kw = {"container": container} if container else {}
                try:
                    msg = client.messages.create(model=args.model, max_tokens=MAX_TOKENS, system=system, tools=tools, messages=messages, **kw)
                except anthropic.APIStatusError as e:
                    status = f"api_error_{e.status_code}"
                    steps.append({"error": str(e)[:1500]})
                    print(f"  API error {e.status_code}: {str(e)[:400]}")
                    break
                turns += 1
                u = msg.usage.to_dict()
                n_search = ((u.get("server_tool_use") or {}).get("web_search_requests") or 0)
                cost = usage_cost(args.model, u) + n_search * SEARCH_USD
                usd += cost
                searches += n_search
                fetches += ((u.get("server_tool_use") or {}).get("web_fetch_requests") or 0)
                ledger.record(args.phase, args.model, cost, u, run_id, f"{c.id} {cond} turn {turns}")
                if getattr(msg, "container", None):
                    container = msg.container.id
                queries += queries_of(msg.content)
                steps.append({"turn": turns, "stop": msg.stop_reason, "blocks": [b.to_dict() for b in msg.content], "usage": u})
                if msg.stop_reason == "pause_turn":
                    messages.append({"role": "assistant", "content": msg.content})
                    continue
                if msg.stop_reason in ("refusal", "max_tokens"):
                    status = msg.stop_reason
                    break
                sub = [b for b in msg.content if b.type == "tool_use" and b.name == "submit_lookup"]
                if sub:
                    answer = sub[0].input
                    break
                if nudged:
                    status = "no_answer"
                    break
                nudged = True
                messages.append({"role": "assistant", "content": msg.content})
                messages.append({"role": "user", "content": "submit_lookup 도구로 결과를 제출해 주세요."})
            g = {}
            if answer:
                g = {"found": bool(answer.get("known_issue_found")), "fixed_ok": grade_fixed(ki.get("fixed_in") or "", answer.get("fixed_in") or ""),
                     "source": grade_source(ki.get("source") or "", answer.get("sources") or [])}
            run_usd += usd
            row = {"case": c.id, "condition": cond, "status": status, "truth": {k: ki.get(k) for k in ("product", "affected", "fixed_in", "source")},
                   "answer": answer, "grade": g, "searches": searches, "fetches": fetches, "queries": queries, "usd": round(usd, 5), "seconds": round(time.time() - t0, 1), "turns": turns}
            with (out / "results.jsonl").open("a", encoding="utf-8") as f:
                f.write(json.dumps(row, ensure_ascii=False) + "\n")
            (out / "transcripts" / f"{c.id.replace('/', '__')}__{cond}.json").write_text(json.dumps({"system": system, "user": content, "steps": steps, "row": row}, indent=1, ensure_ascii=False, default=str), encoding="utf-8")
            said = (answer or {}).get("fixed_in")
            print(f"  {c.id[:44]:44} {cond} {status:10} found={g.get('found')!s:5} fixed={said!s:18} ok={g.get('fixed_ok')!s:5} src={g.get('source')!s:9} "
                  f"searches={searches} fetches={fetches} {usd:.4f} USD  truth {ki.get('fixed_in')}", flush=True)
    print(f"-> {out}")
    return 0


if __name__ == "__main__":
    try:
        sys.exit(main())
    except Exception as e:  # noqa: BLE001
        if type(e).__name__ == "BudgetExceeded":
            print(f"BUDGET: {e}")
            sys.exit(4)
        raise
