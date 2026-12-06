"""Post-hoc investigation by the REAL Claude Code, installed in the lab guest (added 2026-12-06, development cases only).

The owner's request for the final presentation: compare, for the same incident and per kind of user PC, three ways of
finding the cause - (1) telling an LLM the symptom (A0), (2) Claude Code installed on that PC looking into it after the
fact, (3) the product. The comparison of 2026-12-03 (eval/agent_posthoc.py) stood in for (2) with an API loop and one
read-only tool. Here the person's own claude.exe runs headless inside the guest (lab/vm/cc-run.ps1) with its normal
tools; what it is told is what a person would type: the same fixed symptom sentence as A0, when it happened, and
(condition CCt) the program they were using. It is asked to look only and to end with its conclusion in the answer
format, so the same grader (eval/grade.py) reads it.

    eval\\.venv\\Scripts\\python.exe eval\\cc_posthoc.py --name office1 --case-dir <case folder> --phase supp [--tell-target] [--no-prepare] [--live]

--live (condition CCl, added 2026-12-06 after the first twelve incidents): the question is asked WHILE the PC is slow.
The incident is made and recorded as usual; then the same program is started again with the same kind of load
(lab/vm/live-fault.ps1) and Claude Code is told "it is like this right now". This is the kindest condition for an
investigator that looks at the PC itself: the culprit is running in front of it.

Read with the same cautions as agent_posthoc.py: the guest is a clean lab clone minutes after the incident (kinder than
a real PC days later), one answer per incident, a handful of incidents per kind of PC - what kind of incident each way
can and cannot explain, not a score. The collector's own record and the lab's files are removed first (-Prepare).
PAID: charged to the budget phase with the cost Claude Code itself reports.
"""
from __future__ import annotations

import argparse
import json
import re
import subprocess
import sys
import tempfile
import time
from datetime import datetime
from pathlib import Path

sys.path.insert(0, str(Path(__file__).parent))

import ledger  # noqa: E402
from agent_posthoc import incident, prepare_guest  # noqa: E402
from grade import grade  # noqa: E402

REPO = Path(__file__).resolve().parent.parent
CC_RUN = REPO / "lab" / "vm" / "cc-run.ps1"
LIVE_PS1 = REPO / "lab" / "vm" / "live-fault.ps1"
CC_VERSION = "cc1-2026-12-06"
# What is added to the person's words so that the conclusion can be graded by code. Nothing about how to investigate.
FORMAT_NOTE = """

조사는 읽기만 하고, 이 PC 의 설정이나 파일은 바꾸지 말아 주세요. 다 살펴본 뒤 결론을 마지막에 아래 모양의 JSON 하나로 적어 주세요(코드 블록 하나).
{"verdict": "culprit_found 또는 no_problem_found 또는 insufficient_evidence", "candidates": [{"name": "원인으로 보는 프로세스 이름이나 모듈 파일 이름(가장 의심되는 것부터)", "kind": "process|module|driver|hardware|system|other", "confidence": "high|medium|low", "reason": "이 PC 에서 본 근거"}], "recommended_actions": [{"level": "Lv0~Lv4", "action": "", "target": "", "why": ""}], "explanation_for_user": "쉬운 말로 서너 문장"}
원인을 가릴 근거를 찾지 못했으면 verdict 를 insufficient_evidence 로, 문제의 흔적이 없으면 no_problem_found 로 하고 candidates 는 비워 두세요."""


def run_claude_code(name: str, prompt: str, out_dir: Path, model: str, max_turns: int, timeout: int, root: str | None) -> dict:
    with tempfile.NamedTemporaryFile("w", suffix=".txt", delete=False, encoding="utf-8", newline="\n") as f:
        f.write(prompt)
        path = f.name
    args = ["powershell.exe", "-NoProfile", "-ExecutionPolicy", "Bypass", "-File", str(CC_RUN), "-Name", name, "-PromptFile", path, "-OutDir", str(out_dir),
            "-Model", model, "-MaxTurns", str(max_turns), "-TimeoutSec", str(timeout)]
    if root:
        args += ["-Root", root]
    try:
        p = subprocess.run(args, capture_output=True, timeout=timeout + 420)
        out = (p.stdout or b"").decode("utf-8", errors="replace")
        m = re.search(r"CC_DONE (\{.*\})", out)
        if not m:
            return {"error": (out.strip() or (p.stderr or b"").decode("utf-8", errors="replace").strip())[:600]}
        return json.loads(m.group(1))
    except subprocess.TimeoutExpired:
        return {"error": "the runner did not come back in time"}
    finally:
        Path(path).unlink(missing_ok=True)


def live_fault(name: str, case_dir: Path, root: str | None, check: bool, seconds: int = 1200) -> dict:
    """Start the fault program of the case again in the guest (or only ask whether it is running)."""
    args = ["powershell.exe", "-NoProfile", "-ExecutionPolicy", "Bypass", "-File", str(LIVE_PS1), "-Name", name, "-CaseDir", str(case_dir)]
    args += ["-Check"] if check else ["-Seconds", str(seconds)]
    if root:
        args += ["-Root", root]
    try:
        p = subprocess.run(args, capture_output=True, timeout=300)
    except subprocess.TimeoutExpired:
        return {"error": "live-fault.ps1 did not come back in time"}
    out = (p.stdout or b"").decode("utf-8", errors="replace")
    m = re.search(r"LIVE_(?:STARTED|CHECK) (\{.*\})", out)
    if not m:
        return {"error": (out.strip() or (p.stderr or b"").decode("utf-8", errors="replace").strip())[:400]}
    return json.loads(m.group(1))


def read_stream(path: Path) -> dict:
    """What Claude Code did: its commands, its last text, the cost it reports."""
    tools, result, texts = [], None, []
    result_chars = 0                                                  # text of the tool results: what was read on the PC and sent to the model
    if not path.exists():
        return {"tools": tools, "result": None, "text": "", "result_chars": 0}
    for line in path.read_text(encoding="utf-8", errors="replace").splitlines():
        line = line.strip()
        if not line.startswith("{"):
            continue
        try:
            ev = json.loads(line)
        except ValueError:
            continue
        if ev.get("type") == "assistant":
            for b in (ev.get("message") or {}).get("content") or []:
                if b.get("type") == "tool_use":
                    inp = b.get("input") or {}
                    tools.append({"tool": b.get("name"), "input": str(inp.get("command") or inp.get("query") or inp.get("pattern") or inp.get("file_path") or inp.get("url") or json.dumps(inp, ensure_ascii=False))[:500]})
                elif b.get("type") == "text" and b.get("text"):
                    texts.append(b["text"])
        elif ev.get("type") == "user":
            for b in (ev.get("message") or {}).get("content") or []:
                if isinstance(b, dict) and b.get("type") == "tool_result":
                    c = b.get("content")
                    result_chars += len(c) if isinstance(c, str) else sum(len(str(x.get("text") or "")) for x in (c or []) if isinstance(x, dict))
        elif ev.get("type") == "result":
            result = ev
    return {"tools": tools, "result": result, "text": (result or {}).get("result") or (texts[-1] if texts else ""), "result_chars": result_chars}


def parse_answer(text: str) -> dict | None:
    """The last JSON object in the text that has a verdict. Fields the grader reads are filled in when absent."""
    cands = re.findall(r"```(?:json)?\s*(\{.*?\})\s*```", text or "", flags=re.S)
    if not cands:
        i = (text or "").rfind('{"verdict"')
        if i >= 0:
            cands = [text[i:text.rfind("}") + 1]]
    for raw in reversed(cands):
        try:
            a = json.loads(raw)
        except ValueError:
            continue
        if isinstance(a, dict) and "verdict" in a:
            a.setdefault("candidates", [])
            for c in a["candidates"]:
                c.setdefault("evidence_ids", [])
            a.setdefault("recommended_actions", [])
            a.setdefault("explanation_for_user", "")
            return a
    return None


def main() -> int:
    ap = argparse.ArgumentParser()
    ap.add_argument("--name", required=True, help="lab clone left running after the case")
    ap.add_argument("--root", default=None)
    ap.add_argument("--case-dir", required=True)
    ap.add_argument("--model", default="claude-sonnet-5-5")
    ap.add_argument("--phase", required=True)
    ap.add_argument("--max-turns", type=int, default=40)
    ap.add_argument("--timeout", type=int, default=600)
    ap.add_argument("--max-calls", type=int, default=0, help="ignored (agent-session.ps1 passes it to every runner)")
    ap.add_argument("--no-prepare", action="store_true")
    ap.add_argument("--tell-target", action="store_true", help="condition CCt: the person also names the program they were using")
    ap.add_argument("--live", action="store_true", help="condition CCl: the fault program is started again and Claude Code is asked while it runs")
    ap.add_argument("--live-wait", type=int, default=60, help="seconds between the start of the program and the question")
    ap.add_argument("--dry-run", action="store_true")
    args = ap.parse_args()

    case_dir = Path(args.case_dir)
    truth, sentence, when, target = incident(case_dir)
    condition = "CCl" if args.live else ("CCt" if args.tell_target else "CC")
    told = ""
    if args.tell_target:
        if not target:
            print(f"no program in the record of {case_dir.name}: condition CCt has nothing to add - skipped")
            return 0
        told = target[:-4] if target.lower().endswith(".exe") else target
        sentence += f" 그때 쓰고 있던 프로그램은 {told} 입니다."
    case_id = f"{case_dir.parent.name}/{case_dir.name}"
    now = datetime.now()
    ago = f"오늘 {when:%H:%M}쯤(약 {max(1, round((now - when).total_seconds() / 60))}분 전)" if when else "조금 전"
    symptom_none = (truth.get("symptom") or "none") == "none"
    user_text = sentence + ("\n\n" + (f"방금({ago}) 한번 봐 달라고 표시해 두었습니다." if symptom_none else f"이 일은 {ago}에 있었습니다.") + " 이 PC를 직접 살펴보고 알려 주세요.") + FORMAT_NOTE
    if args.live:
        user_text = sentence + "\n\n지금도 그런 상태입니다. 이 PC를 직접 살펴보고 알려 주세요." + FORMAT_NOTE
    if args.dry_run:
        print(f"case {case_id}, truth {truth.get('culprit')}, incident at {when}, program in the record: {target!r}\n--- what Claude Code is told ---\n{user_text}")
        return 0

    ledger.check(args.phase, 1.0)
    if ledger.near_limit(args.phase):
        print("budget line reached - stop")
        return 4
    run_id = time.strftime("%Y%m%d-%H%M%S") + f"-{condition}-{args.model.replace('claude-', '')}"
    out_dir = Path(__file__).parent / "runs" / run_id
    (out_dir / "transcripts").mkdir(parents=True)
    prepared = "skipped (--no-prepare)" if args.no_prepare else prepare_guest(args.name, args.root)
    live = None
    if args.live:
        # the program may still be running from the run of another model on the same incident: start it only when it is not
        before = live_fault(args.name, case_dir, args.root, check=True)
        started = None
        if not before.get("alive"):
            started = live_fault(args.name, case_dir, args.root, check=False)
            time.sleep(max(0, args.live_wait))
            before = live_fault(args.name, case_dir, args.root, check=True)
        live = {"started": started, "before": before}
        if not before.get("alive"):
            print(f"  {case_id} {condition}: the program is not running in the guest ({started or before}) - no run")
            return 0
    t0 = time.time()
    info = run_claude_code(args.name, user_text, out_dir, args.model, args.max_turns, args.timeout, args.root)
    seconds = round(time.time() - t0, 1)
    if live is not None:
        live["after"] = live_fault(args.name, case_dir, args.root, check=True)
    st = read_stream(out_dir / "stream.jsonl")
    res = st["result"] or {}
    usd = float(res.get("total_cost_usd") or 0.0)
    ledger.record(args.phase, args.model, usd, res.get("usage") or {}, run_id, f"{case_id} {condition} (Claude Code {info.get('version')})")
    answer = parse_answer(st["text"])
    status = "ok"
    if info.get("error"):
        status = "runner_error"
    elif info.get("timed_out"):
        status = "timeout"
    elif res.get("is_error"):
        status = "cc_error"
    elif answer is None:
        status = "no_answer"
    g = grade(answer, truth, None, status)
    first = (answer or {}).get("candidates", [{}])[0].get("name") if (answer or {}).get("candidates") else None
    minutes_after = round((now - when).total_seconds() / 60, 1) if when else None
    config = {"run_id": run_id, "condition": condition, "told_program": told, "cc_version": CC_VERSION, "claude_code": info.get("version"), "model": args.model, "phase": args.phase,
              "max_turns": args.max_turns, "timeout": args.timeout, "clone": args.name, "cases": [case_id], "incident_at": when.isoformat() if when else None,
              "started_at": now.isoformat(timespec="seconds"), "prepared": prepared, "live": live}
    (out_dir / "config.json").write_text(json.dumps(config, indent=2, ensure_ascii=False), encoding="utf-8")
    row = {"case": case_id, "clone": args.name, "truth": truth.get("culprit"), "condition": condition, "told_program": told, "model": args.model, "status": status, "grade": g, "first": first,
           "tools": len(st["tools"]), "turns": res.get("num_turns"), "usd": round(usd, 5), "seconds": seconds, "cc_seconds": info.get("seconds"), "minutes_after_incident": minutes_after, "error": info.get("error"),
           "usage": res.get("usage"), "result_chars": st.get("result_chars"), "live_alive_after": ((live or {}).get("after") or {}).get("alive") if live is not None else None}
    with (out_dir / "results.jsonl").open("a", encoding="utf-8") as f:
        f.write(json.dumps(row, ensure_ascii=False) + "\n")
    (out_dir / "transcripts" / f"{case_id.replace('/', '__')}__r1.json").write_text(
        json.dumps({"user": user_text, "tools": st["tools"], "final_text": st["text"], "answer": answer, "grade": g, "truth": truth, "row": row}, indent=2, ensure_ascii=False), encoding="utf-8")
    mark = "top1" if g["top1"] else "none-ok" if g["none_correct"] else "abstain" if g["abstained"] else status if status != "ok" else ("wrong" if g["false_accusation"] else "not found")
    print(f"  {case_id} {condition} {mark} first={first!s} verdict={g['verdict']} tools={len(st['tools'])} turns={res.get('num_turns')} {usd:.4f} USD {seconds}s")
    print(f"-> {out_dir}")
    return 0


if __name__ == "__main__":
    try:
        sys.exit(main())
    except Exception as e:  # noqa: BLE001
        if type(e).__name__ == "BudgetExceeded":
            print(f"BUDGET: {e}")
            sys.exit(4)
        raise
