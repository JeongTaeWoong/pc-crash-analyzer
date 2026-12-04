"""Post-hoc agent (comparison method P1, added 2026-12-03): a model that looks at the PC itself AFTER the incident.

Why: the 11/20 feedback asked how the product compares with "just asking an AI agent" - a chat assistant or desktop
agent that has a shell on the PC. This runner is that agent, kept as simple and as favourable as is honest:
  - it starts a few minutes after the incident, on the same PC (a lab clone that was left running after the case);
  - it has ONE tool, run_powershell, which runs a read-only command in that PC (lab/vm/agent-tool.ps1 enforces
    read-only by code - the same line the product draws: observing needs no approval, changing does);
  - it gets what a user would type (the fixed symptom sentence of A0) plus the time of the incident;
  - it does NOT get the collector's records: the lab folder is removed from the guest before it starts;
  - it answers in the same format as A0-A4 (through a submit_answer tool) and is graded by the same code grader.
What it measures next to the one-call methods: is the cause still findable afterwards, and at what cost (tokens, tool
calls, minutes). A lab clone is not a user's PC and a handful of cases is a pilot, not a result - say so when quoting.

Condition P1t (--tell-target, added the same night): the person also says which program they were using - the target
the collector's record carries. Without it the comparison would be unfair to the agent on crash and hang incidents: the
product's mark knows the foreground program, and a person would say it. With it the culprit of a "program's own fault"
incident is given away by the question, so P1t is read for WHAT THE AGENT CAN SAY ABOUT THE CAUSE, not for top-1.

    eval\\.venv\\Scripts\\python.exe eval\\agent_posthoc.py --name office1 --case-dir F:\\pca-vm\\cases\\office1-real-npp-column\\20261203-... --model claude-sonnet-5-5 --phase supp
    ... --dry-run makes no paid call: it prepares nothing, runs one harmless command in the guest and prints the request.

Rules kept from run_single.py: every paid call is checked against the phase limit before and written to the ledger
after; the answer key is read by the grader only; no fallback model (a refusal is recorded as a refusal); the full
conversation is kept under eval/runs/<run id>/.
"""
from __future__ import annotations

import argparse
import json
import subprocess
import sys
import tempfile
import time
from datetime import datetime
from pathlib import Path

import anthropic

sys.path.insert(0, str(Path(__file__).parent))
import ledger  # noqa: E402
from cases import SYMPTOM_SENTENCES  # noqa: E402
from count_tokens import api_key  # noqa: E402
from grade import grade  # noqa: E402
from pricing import PRICES, usage_cost  # noqa: E402
from prompts import ANSWER_SCHEMA, PROMPT_VERSION, SYSTEM  # noqa: E402

REPO = Path(__file__).resolve().parent.parent
TOOL_PS1 = REPO / "lab" / "vm" / "agent-tool.ps1"
AGENT_VERSION = "g1-2026-12-03"
MAX_TOKENS = 8000

# Added to the shared instruction (prompts.SYSTEM, unchanged): what is different for this method.
AGENT_NOTE = """

이번에는 미리 수집한 자료가 없습니다. 대신 문제가 생긴 그 PC를 지금 직접 살펴볼 수 있습니다.
- run_powershell 도구는 그 PC에서 PowerShell 명령 하나를 실행하고 출력을 돌려줍니다. 읽기 전용입니다: 조회(Get-*, 이벤트 로그, 프로세스·서비스·드라이버 목록, 설치된 프로그램, 파일 목록과 내용 읽기 등)만 되고, 무엇이든 바꾸거나 끄거나 지우는 명령은 거부됩니다.
- 문제는 이미 지나간 일입니다. 지금 보이는 상태가 그때와 같다고 가정하지 말고, 그때 무슨 일이 있었는지 남아 있는 기록에서 찾으세요.
- 명령은 모두 합쳐 {max_calls}번까지 쓸 수 있습니다. 출력은 길면 잘리므로 시간 범위와 개수를 좁혀서 물으세요.
- 조사를 마치면 submit_answer 도구로 답을 한 번 제출하세요. 그것이 최종 답입니다. evidence_ids 는 비워 두고, 근거는 reason 에 직접 확인한 내용(명령과 그 결과)을 적습니다.
- 확인하지 못한 것을 추측으로 채우지 않습니다. 남은 기록으로 원인을 가릴 수 없으면 insufficient_evidence 입니다."""

TOOLS = [
    {
        "name": "run_powershell",
        "description": "문제가 생긴 PC에서 읽기 전용 PowerShell 명령 하나를 실행하고 출력(최대 약 6,000자)을 돌려줍니다. 조회 명령만 허용됩니다. 거부되면 REFUSED 와 이유가 돌아옵니다. 한 번에 60초까지 실행됩니다.",
        "input_schema": {
            "type": "object",
            "properties": {"command": {"type": "string", "description": "실행할 PowerShell 명령(파이프라인 가능)."}},
            "required": ["command"],
            "additionalProperties": False,
        },
        "strict": True,
    },
    {
        "name": "submit_answer",
        "description": "조사를 마친 뒤 최종 답을 제출합니다. 한 번만 호출합니다.",
        "input_schema": ANSWER_SCHEMA,
        "strict": True,
    },
]


def run_tool(name: str, command: str, root: str | None, timeout: int = 60) -> str:
    """One read-only command in the guest. Never raises: what went wrong is the tool's answer."""
    with tempfile.NamedTemporaryFile("w", suffix=".ps1.txt", delete=False, encoding="utf-8") as f:
        f.write(command)
        path = f.name
    args = ["powershell.exe", "-NoProfile", "-ExecutionPolicy", "Bypass", "-File", str(TOOL_PS1), "-Name", name, "-CommandFile", path, "-TimeoutSec", str(timeout)]
    if root:
        args += ["-Root", root]
    try:
        p = subprocess.run(args, capture_output=True, timeout=timeout + 90)
        out = (p.stdout or b"").decode("utf-8", errors="replace").strip()
        if not out:
            out = "TOOL_ERROR: no output (" + (p.stderr or b"").decode("utf-8", errors="replace").strip()[:300] + ")"
        return out
    except subprocess.TimeoutExpired:
        return "TIMEOUT: the tool did not answer in time."
    finally:
        Path(path).unlink(missing_ok=True)


def prepare_guest(name: str, root: str | None) -> str:
    args = ["powershell.exe", "-NoProfile", "-ExecutionPolicy", "Bypass", "-File", str(TOOL_PS1), "-Name", name, "-Prepare"]
    if root:
        args += ["-Root", root]
    p = subprocess.run(args, capture_output=True, timeout=180)
    return (p.stdout or b"").decode("utf-8", errors="replace").strip()


def incident(case_dir: Path) -> tuple[dict, str, datetime | None, str]:
    """(truth, symptom sentence, time of the incident, program the mark named) from the case folder the lab wrote.

    The program is the one the collector's record carries as the target of the symptom (the foreground program when the
    key was pressed, or the name the person gave): what a person would also tell an assistant. Empty when the record
    has none (a slow PC, a routine look)."""
    scn = json.loads((case_dir / "scenario.json").read_text(encoding="utf-8-sig"))
    res = json.loads((case_dir / "result.json").read_text(encoding="utf-8-sig"))
    truth = scn.get("truth") or {}
    sentence = SYMPTOM_SENTENCES.get(truth.get("symptom") or "none", SYMPTOM_SENTENCES["none"])
    when = None
    want = (json.loads((REPO / "lab" / "vm" / "scenarios.json").read_text(encoding="utf-8"))["scenarios"].get(scn.get("scenario")) or {})
    kinds = [k for k in (want.get("prefer_dump_kind"), want.get("expect_dump_kind")) if k]
    dumps = res.get("dumps") or []
    used = None
    for k in kinds:
        hit = next((d for d in dumps if str(d.get("kind", "")).startswith(k) and d.get("mark_time")), None)
        if hit:
            when = hit["mark_time"]
            used = hit
            break
    when = when or res.get("manual_mark_at") or (dumps[0].get("mark_time") if dumps else None)
    used = used or (dumps[0] if dumps else None)
    target = ""
    if used and used.get("name"):
        try:
            snap = json.loads((case_dir / "dumps" / used["name"] / "engine-snapshot.json").read_text(encoding="utf-8-sig"))
            target = str((snap.get("symptom") or {}).get("target_process") or "")
        except (OSError, ValueError):
            target = ""
    t = None
    if when:
        try:
            t = datetime.fromisoformat(when[:19])
        except ValueError:
            t = None
    return truth, sentence, t, target


def main() -> int:
    ap = argparse.ArgumentParser()
    ap.add_argument("--name", required=True, help="lab clone that was left running after the case (office1, w10a, ...)")
    ap.add_argument("--root", default=None, help="lab root (default: lab/vm/vm.json)")
    ap.add_argument("--case-dir", required=True, help="case folder the lab wrote for the incident (scenario.json, result.json)")
    ap.add_argument("--model", required=True, choices=sorted(PRICES))
    ap.add_argument("--phase", required=True)
    ap.add_argument("--max-calls", type=int, default=25)
    ap.add_argument("--no-prepare", action="store_true", help="the guest was prepared already (a second model on the same incident)")
    ap.add_argument("--tell-target", action="store_true",
                    help="condition P1t: the person also says which program they were using (the target in the collector's record), when there is one")
    ap.add_argument("--dry-run", action="store_true")
    args = ap.parse_args()

    case_dir = Path(args.case_dir)
    truth, sentence, when, target = incident(case_dir)
    condition = "P1t" if args.tell_target else "P1"
    told = ""
    if args.tell_target and target:
        told = target[:-4] if target.lower().endswith(".exe") else target
        sentence += f" 그때 쓰고 있던 프로그램은 {told} 입니다."
    case_id = f"{case_dir.parent.name}/{case_dir.name}"
    now = datetime.now()
    ago = f"오늘 {when:%H:%M}쯤(약 {max(1, round((now - when).total_seconds() / 60))}분 전)" if when else "조금 전"
    symptom_none = (truth.get("symptom") or "none") == "none"
    user_text = sentence + ("\n\n" + (f"방금({ago}) 한번 봐 달라고 표시해 두었습니다." if symptom_none else f"이 일은 {ago}에 있었습니다.") + " 이 PC를 직접 살펴보고 알려 주세요.")
    system = SYSTEM + AGENT_NOTE.format(max_calls=args.max_calls)

    if args.dry_run:
        print(f"case {case_id}, truth {truth.get('culprit')}, incident at {when}")
        print("--- user message ---\n" + user_text)
        print("--- tool check ---\n" + run_tool(args.name, "Get-Date | Select-Object DateTime; (Get-CimInstance Win32_OperatingSystem).Caption", args.root))
        print("--- refused check ---\n" + run_tool(args.name, "Stop-Process -Name notepad", args.root))
        return 0

    ledger.check(args.phase, 0.5)
    client = anthropic.Anthropic(api_key=api_key(), max_retries=3)
    run_id = time.strftime("%Y%m%d-%H%M%S") + f"-{condition}-{args.model.replace('claude-', '')}"
    out_dir = Path(__file__).parent / "runs" / run_id
    (out_dir / "transcripts").mkdir(parents=True)
    prepared = "skipped (--no-prepare)" if args.no_prepare else prepare_guest(args.name, args.root)
    config = {"run_id": run_id, "condition": condition, "told_program": told, "agent_version": AGENT_VERSION, "model": args.model, "phase": args.phase, "prompt_version": PROMPT_VERSION, "max_calls": args.max_calls,
              "max_tokens": MAX_TOKENS, "clone": args.name, "root": args.root, "cases": [case_id], "incident_at": when.isoformat() if when else None, "started_at": now.isoformat(timespec="seconds"), "prepared": prepared}
    (out_dir / "config.json").write_text(json.dumps(config, indent=2, ensure_ascii=False), encoding="utf-8")
    print(f"run {run_id}: {case_id}, incident {ago}; guest: {prepared}")

    messages: list = [{"role": "user", "content": user_text}]
    log: list = []                      # what was asked and answered, for the transcript
    usd_total, calls, refused, turns, nudged = 0.0, 0, 0, 0, False
    usage_sum: dict = {}
    answer, status, stop_reason = None, "ok", None
    t0 = time.time()
    while True:
        if ledger.near_limit(args.phase):
            status = "budget_stop"
            print(f"phase '{args.phase}' has reached its stop line - stopping here.")
            break
        ledger.check(args.phase, 0.3)
        try:
            # cache_control at the top level: the growing conversation is read from the cache on the next turn
            msg = client.messages.create(model=args.model, max_tokens=MAX_TOKENS, system=system, tools=TOOLS, messages=messages, cache_control={"type": "ephemeral"})
        except anthropic.APIStatusError as e:
            status = f"api_error_{e.status_code}"
            log.append({"error": str(e)[:800]})
            print(f"  API error {e.status_code}: {str(e)[:300]}")
            break
        except anthropic.APIConnectionError as e:
            status = "connection_error"
            log.append({"error": str(e)[:800]})
            break
        turns += 1
        usage = msg.usage.to_dict()
        usd = usage_cost(args.model, usage)
        usd_total += usd
        for k, v in usage.items():
            if isinstance(v, int):
                usage_sum[k] = usage_sum.get(k, 0) + v
        ledger.record(args.phase, args.model, usd, usage, run_id, f"{case_id} turn {turns}")
        stop_reason = msg.stop_reason
        if not msg.model.startswith(args.model):
            status = "served_model_mismatch"
            break
        if stop_reason == "refusal":
            status = "refusal"
            break
        if stop_reason == "max_tokens":
            status = "truncated"
            break
        messages.append({"role": "assistant", "content": msg.content})
        uses = [b for b in msg.content if b.type == "tool_use"]
        said = " ".join(b.text for b in msg.content if b.type == "text").strip()
        if said:
            log.append({"turn": turns, "text": said})
        if not uses:
            if nudged:
                status = "no_answer"
                break
            nudged = True
            messages.append({"role": "user", "content": "조사를 마쳤다면 submit_answer 도구로 최종 답을 제출해 주세요."})
            continue
        results = []
        done = False
        for u in uses:
            if u.name == "submit_answer":
                answer = u.input
                results.append({"type": "tool_result", "tool_use_id": u.id, "content": "제출되었습니다."})
                done = True
                continue
            command = str((u.input or {}).get("command", ""))
            if calls >= args.max_calls:
                out = "LIMIT: 명령 한도에 도달했습니다. 지금까지 확인한 것으로 submit_answer 를 호출해 답을 제출하세요."
            else:
                calls += 1
                out = run_tool(args.name, command, args.root)
                if out.startswith("REFUSED"):
                    refused += 1
            log.append({"turn": turns, "command": command, "output": out})
            print(f"  [{calls:>2}] {command[:110]!r} -> {len(out)} chars{'  REFUSED' if out.startswith('REFUSED') else ''}")
            results.append({"type": "tool_result", "tool_use_id": u.id, "content": out})
        if done:
            break
        messages.append({"role": "user", "content": results})
        if turns >= args.max_calls + 8:
            status = "no_answer"
            break

    seconds = round(time.time() - t0, 1)
    if answer is None and status == "ok":
        status = "no_answer"
    g = grade(answer, truth, None, status)
    first = (answer or {}).get("candidates", [{}])[0].get("name") if (answer or {}).get("candidates") else None
    row = {"case": case_id, "clone": args.name, "truth": truth.get("culprit"), "condition": condition, "told_program": told, "model": args.model, "status": status, "stop_reason": stop_reason, "grade": g, "first": first,
           "usage": usage_sum, "usd": round(usd_total, 6), "seconds": seconds, "turns": turns, "tool_calls": calls, "refused_calls": refused,
           "minutes_after_incident": round((now - when).total_seconds() / 60, 1) if when else None}
    with (out_dir / "results.jsonl").open("a", encoding="utf-8") as f:
        f.write(json.dumps(row, ensure_ascii=False) + "\n")
    (out_dir / "transcripts" / f"{case_id.replace('/', '__')}.json").write_text(
        json.dumps({"system": system, "user": user_text, "steps": log, "answer": answer, "grade": g, "truth": truth, "row": row}, indent=2, ensure_ascii=False), encoding="utf-8")
    mark = "top1" if g["top1"] else "none-ok" if g["none_correct"] else "abstain" if g["abstained"] else status if status != "ok" else "miss"
    print(f"  {case_id:46} {mark:8} first={first!s:24} calls {calls} (refused {refused}) turns {turns}  {usd_total:.4f} USD  {seconds}s")
    print(f"-> {out_dir}")
    return 0


if __name__ == "__main__":
    try:
        sys.exit(main())
    except ledger.BudgetExceeded as e:
        print(f"BUDGET: {e}")
        sys.exit(4)
