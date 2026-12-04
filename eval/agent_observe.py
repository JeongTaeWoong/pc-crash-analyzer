"""Record + observation tool (method P2, added 2026-12-04): the model reads the product's record and, when the record
does not show the cause, may ask for ONE kind of follow-up observation from a fixed list - the same list the executor
knows (executor/README.md, engine follow_up.observe). Development runs only.

Why: A3/A4 give the model the record and nothing else; when the record lacks the one fact that separates the causes
(12/4: a program that stopped responding because it WAITED for another program - the wait chain was not in the record),
every model either guesses or says it cannot tell. P1 (agent_posthoc.py) is the other extreme: no record, a shell.
P2 is the product's own shape: record first, then a read-only observation the code allows, then the answer.

What the tool returns here is NOT read live: these runs are replays of lab cases, the PC is gone. The lab ran the same
observation inside the guest while the window was still hung (lab scenario loop-observe-*, ce-exec observe) and kept
what it read in the case folder (loop/snapshot-observed.json). The tool hands that recorded observation to the model.
A case without a recorded observation answers "not recorded" - the model must then answer from the record alone.

    eval\\.venv\\Scripts\\python.exe eval\\agent_observe.py --cases F:\\pca-vm\\cases --only loop-observe --model claude-haiku-5-5 --phase supp --dry-run

What is reported per run: did the model ask (and for what), the grade of the final answer, turns, cost.
Rules kept from run_single.py: every paid call is checked against the phase limit before and written to the ledger
after; the answer key is read by the grader only; no fallback model; the full conversation is kept under eval/runs/.
"""
from __future__ import annotations

import argparse
import json
import sys
import time
from pathlib import Path

import anthropic

sys.path.insert(0, str(Path(__file__).parent))
import ledger  # noqa: E402
from cases import BUNDLE_VERSIONS, load_cases  # noqa: E402
from count_tokens import api_key  # noqa: E402
from grade import grade  # noqa: E402
from pricing import PRICES, usage_cost  # noqa: E402
from prompts import ANSWER_SCHEMA, PROMPT_VERSION, SYSTEM, user_message  # noqa: E402

# o1  first version (runs 20261204-0545xx .. -0549xx).
# o2  each observed row also says whether the window was ALREADY hung when the observation began
#     (hung_when_observation_began) and the head sentence says what hung_sec counts. Why: one o1 answer read
#     "hung_sec 10" as a ten-second hang and declined to name the cause (run 20261204-054726, r1). The row gave the
#     seconds seen during the 13 s of watching, and nothing said the window had been hung before that.
#     The executor writes the same field into what it adds to the snapshot (executor/CeExec/Observer.cs); for cases
#     recorded before that, it is computed here with the same arithmetic.
AGENT_VERSION = "o2-2026-12-04"
MAX_TOKENS = 6000
MAX_TURNS = 4

# The observations the executor can do today (executor/CeExec/Observer.cs: Implemented). Nothing else is offered.
OBSERVATIONS = {
    "hung_windows": "지금 응답이 없는 창과, 그 창의 스레드가 무엇을 기다리는지(Windows 의 대기 사슬)·스레드의 상태를 13초 동안 읽습니다.",
}

OBSERVE_NOTE = """

이번에는 자료에 더해, 필요하면 추가 관찰을 한 번 청할 수 있습니다.
- request_observation 도구는 사용자가 표시한 직후의 그 PC 에서 정해진 관찰 하나를 하고 결과를 돌려줍니다. 읽기 전용입니다(PC 를 바꾸지 않습니다).
- 청할 수 있는 관찰: hung_windows — """ + OBSERVATIONS["hung_windows"] + """
- 자료만으로 원인이 가려지면 청하지 마세요. 자료에 원인을 가리키는 기록이 없고, 그 관찰이 그것을 가를 수 있을 때만 청하세요.
- 관찰 결과가 "기록 없음"이면 자료만으로 답하세요. 확인하지 못한 것을 추측으로 채우지 않습니다.
- 마지막에 submit_answer 도구로 답을 한 번 제출하세요. 관찰 결과에서 확인한 것은 evidence_ids 에 "obs" 로 적고, reason 에 무엇을 읽었는지 적습니다."""

TOOLS = [
    {
        "name": "request_observation",
        "description": "사용자가 표시한 직후의 PC 에서 읽기 전용 추가 관찰 하나를 하고 결과를 돌려줍니다. 정해진 종류만 됩니다.",
        "input_schema": {
            "type": "object",
            "properties": {
                "kind": {"type": "string", "enum": sorted(OBSERVATIONS), "description": "관찰의 종류."},
                "why": {"type": "string", "description": "자료의 무엇이 모자라 이 관찰을 청하는지 한 문장."},
            },
            "required": ["kind", "why"],
            "additionalProperties": False,
        },
        "strict": True,
    },
    {
        "name": "submit_answer",
        "description": "최종 답을 제출합니다. 한 번만 호출합니다.",
        "input_schema": ANSWER_SCHEMA,
        "strict": True,
    },
]


def _watch_began_after_mark(marked_at, after: dict):
    """Seconds after the mark at which the observation began: its end time minus the seconds watched. None if unreadable."""
    from datetime import datetime

    def ts(x):
        x = str(x)
        head, _, rest = x.partition(".")
        if rest:                                   # .NET writes 7 fraction digits; fromisoformat takes up to 6
            frac = "".join(ch for ch in rest[:7] if ch.isdigit())
            zone = rest[len(frac):]
            x = head + "." + frac[:6] + zone
        return datetime.fromisoformat(x.replace("Z", "+00:00"))
    try:
        return (ts(after["at"]) - ts(marked_at)).total_seconds() - float(after.get("seconds", 13))
    except (KeyError, TypeError, ValueError):
        return None


def recorded_observation(case, kind: str) -> tuple[str, bool]:
    """(text for the model, was there a recorded observation). Reads what the lab's in-guest observation kept."""
    case_dir = case.dump_dir.parent.parent
    snap = case_dir / "loop" / "snapshot-observed.json"
    if kind != "hung_windows" or not snap.exists():
        return "기록 없음: 이 사례에서는 그 관찰을 하지 않았습니다. 자료만으로 답하세요.", False
    observed = json.loads(snap.read_text(encoding="utf-8-sig"))
    hw = (observed.get("hang_waits") or {})
    began = _watch_began_after_mark(observed.get("marked_at"), hw.get("observed_after_mark") or {})
    rows = []
    for row in hw.get("windows") or []:
        slim = {k: v for k, v in row.items() if k != "tid"}
        first = slim.get("first_seen_sec_before_mark")
        if "hung_when_observation_began" not in slim and began is not None and isinstance(first, (int, float)):
            slim["hung_when_observation_began"] = (-first - began) <= 3.0      # Observer.MergeHungWindows, same rule
        if isinstance(slim.get("chain"), list):
            slim["chain"] = [{k: v for k, v in node.items() if k != "tid"} for node in slim["chain"]]
        rows.append(slim)
    if not rows:
        return "관찰 결과: 13초 동안 응답이 없는 창이 없었습니다(이미 풀렸거나 창이 닫혔습니다).", True
    after = hw.get("observed_after_mark") or {}
    head = (f"관찰 결과 [obs] — 표시 뒤 {after.get('seconds', 13)}초 동안 읽은 것입니다. "
            "행 하나 = 응답이 없는 창 하나. first/last_seen_sec_before_mark 가 음수이면 표시 뒤라는 뜻입니다. "
            "hung_sec 는 이 관찰을 하는 동안 멈춰 있던 시간만 센 값입니다(창이 멈춘 전체 시간이 아닙니다). "
            "hung_when_observation_began 이 true 이면 관찰을 시작한 순간 이미 멈춰 있던 창입니다 — 그 전 언제부터 멈췄는지는 이 관찰로 알 수 없습니다. "
            "chain = 그 창의 스레드에서 시작한 대기 사슬(첫 칸이 창의 스레드, 그 뒤로 '기다리는 대상'과 '그것을 쥔 스레드'가 번갈아 온다). "
            "사슬에 다른 프로세스의 스레드가 있으면 멈춘 프로그램은 그 프로세스를 기다리고 있다. "
            "thread_seen = 창 스레드의 상태와 읽은 횟수(Wait/ExecutionDelay = 스스로 잠듦, Running = 실행 중).")
    return head + "\n" + "\n".join(json.dumps(r, ensure_ascii=False) for r in rows), True


def main() -> int:
    ap = argparse.ArgumentParser()
    ap.add_argument("--cases", required=True)
    ap.add_argument("--only", default=None)
    ap.add_argument("--model", required=True, choices=sorted(PRICES))
    ap.add_argument("--phase", required=True)
    ap.add_argument("--reps", type=int, default=1)
    ap.add_argument("--bundle", default="b4", choices=sorted(BUNDLE_VERSIONS))
    ap.add_argument("--dry-run", action="store_true")
    args = ap.parse_args()

    cases = [c for c in load_cases(args.cases) if not c.leaky and (not args.only or args.only in c.id)]
    if not cases:
        print("no cases selected")
        return 1
    system = SYSTEM + OBSERVE_NOTE
    plan = []
    for c in cases:
        text, ids = user_message("A3", c, args.bundle)
        _, has = recorded_observation(c, "hung_windows")
        plan.append((c, text, set(ids or ()) | {"obs"}, has))
    if args.dry_run:
        for c, text, ids, has in plan:
            print(f"  {c.id:56} chars {len(text):>7,}  ids {len(ids)}  recorded observation: {has}")
        print("--- system note ---" + OBSERVE_NOTE)
        return 0

    ledger.check(args.phase, 0.3)
    client = anthropic.Anthropic(api_key=api_key(), max_retries=3)
    run_id = time.strftime("%Y%m%d-%H%M%S") + f"-P2-{args.model.replace('claude-', '')}-{args.bundle}"
    out_dir = Path(__file__).parent / "runs" / run_id
    (out_dir / "transcripts").mkdir(parents=True)
    config = {"run_id": run_id, "condition": "P2", "agent_version": AGENT_VERSION, "model": args.model, "phase": args.phase, "prompt_version": PROMPT_VERSION,
              "bundle_version": BUNDLE_VERSIONS[args.bundle], "observations": sorted(OBSERVATIONS), "max_tokens": MAX_TOKENS, "reps": args.reps, "cases": [c.id for c in cases]}
    (out_dir / "config.json").write_text(json.dumps(config, indent=2, ensure_ascii=False), encoding="utf-8")
    print(f"run {run_id}: {len(plan)} cases x {args.reps} rep(s) (phase '{args.phase}')")

    for c, text, ids, has in plan:
        for rep in range(1, args.reps + 1):
            messages: list = [{"role": "user", "content": text}]
            log: list = []
            asked: list = []
            usd_total, turns, nudged = 0.0, 0, False
            answer, status, stop_reason = None, "ok", None
            usage_sum: dict = {}
            t0 = time.time()
            while True:
                if ledger.near_limit(args.phase):
                    status = "budget_stop"
                    break
                ledger.check(args.phase, 0.3)
                try:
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
                ledger.record(args.phase, args.model, usd, usage, run_id, f"{c.id} r{rep} turn {turns}")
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
                said = " ".join(b.text for b in msg.content if b.type == "text").strip()
                if said:
                    log.append({"turn": turns, "text": said})
                uses = [b for b in msg.content if b.type == "tool_use"]
                if not uses:
                    if nudged:
                        status = "no_answer"
                        break
                    nudged = True
                    messages.append({"role": "user", "content": "submit_answer 도구로 최종 답을 제출해 주세요."})
                    continue
                results, done = [], False
                for u in uses:
                    if u.name == "submit_answer":
                        answer = u.input
                        results.append({"type": "tool_result", "tool_use_id": u.id, "content": "제출되었습니다."})
                        done = True
                        continue
                    kind = str((u.input or {}).get("kind", ""))
                    if len(asked) >= 1:
                        out = "한도: 추가 관찰은 한 번입니다. 지금까지 확인한 것으로 submit_answer 를 호출하세요."
                    else:
                        out, _ = recorded_observation(c, kind)
                    asked.append({"kind": kind, "why": str((u.input or {}).get("why", ""))[:300]})
                    log.append({"turn": turns, "observation": kind, "why": asked[-1]["why"], "output": out})
                    results.append({"type": "tool_result", "tool_use_id": u.id, "content": out})
                if done:
                    break
                messages.append({"role": "user", "content": results})
                if turns >= MAX_TURNS:
                    status = "no_answer"
                    break

            seconds = round(time.time() - t0, 1)
            if answer is None and status == "ok":
                status = "no_answer"
            g = grade(answer, c.truth, ids, status)
            first = (answer or {}).get("candidates", [{}])[0].get("name") if (answer or {}).get("candidates") else None
            row = {"case": c.id, "rep": rep, "truth": c.truth.get("culprit"), "condition": "P2", "model": args.model, "status": status, "stop_reason": stop_reason, "grade": g,
                   "first": first, "asked": asked, "recorded_observation": has, "usage": usage_sum, "usd": round(usd_total, 6), "seconds": seconds, "turns": turns}
            with (out_dir / "results.jsonl").open("a", encoding="utf-8") as f:
                f.write(json.dumps(row, ensure_ascii=False) + "\n")
            (out_dir / "transcripts" / f"{c.id.replace('/', '__')}__r{rep}.json").write_text(
                json.dumps({"system": system, "user": text, "steps": log, "answer": answer, "grade": g, "truth": c.truth, "row": row}, indent=2, ensure_ascii=False), encoding="utf-8")
            mark = "top1" if g["top1"] else "none-ok" if g["none_correct"] else "abstain" if g["abstained"] else status if status != "ok" else "miss"
            print(f"  {c.id:52} r{rep} {mark:8} first={first!s:26} asked={[a['kind'] for a in asked]} turns {turns}  {usd_total:.4f} USD  {seconds}s")
    print(f"-> {out_dir}")
    return 0


if __name__ == "__main__":
    try:
        sys.exit(main())
    except ledger.BudgetExceeded as e:
        print(f"BUDGET: {e}")
        sys.exit(4)
