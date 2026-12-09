"""Three ways of finding the cause, on the same incidents (added 2026-12-06, development cases, post hoc).

For every incident of a lab plan run with agent-session.ps1 -Runner claude-code (lab/vm/plans/agent-3.json):
    1   an LLM that is told the symptom only              A0   (the fixed sentence, eval/cases.py)
    1t  ... and the program the person was using          A0t  (sentence + "그때 쓰고 있던 프로그램은 X 입니다.")
    2   the real Claude Code in the guest, after the fact CC   (eval/cc_posthoc.py - already run by the session)
    2t  ... and the program                               CCt
    3e  the product's engine alone                        A1   (crash_engine on the collector's record of that incident)
    3   the product: record + engine + model              A4   (bundle b4, the product's prompt)
All answers are graded by the same code (eval/grade.py). One answer per cell: this shows WHICH KIND of incident each way
can explain, it is not a score. The prompt is the current one (p7) for A0, A0t and A4.

    eval\\.venv\\Scripts\\python.exe eval\\three_way.py --plan lab\\vm\\plans\\agent-3.json --phase supp [--models claude-haiku-5-5,claude-sonnet-5-5] [--collect-only]

Since 2026-12-06 (second and third repetition, agent-4.json / agent-5.json, and the two extra conditions):
  --plan takes several plans, comma separated: every plan makes its own incidents, so three plans of the same twelve
         scenarios give three answers per kind of incident.
  2l  Claude Code asked WHILE the slow-down goes on      CCl  (plan jobs with "live": true - eval/cc_posthoc.py --live)
  Claude Code cells are kept per model (Sonnet and Haiku), as A0 / A4 always were.
  Every incident is put into one of two groups, read from the collector's own record of it and not from the answers:
         "recorded" = the record holds a Windows Application Error (1000) or Application Hang (1002) event, i.e. Windows
         itself wrote the incident down; "unrecorded" = it does not (slow-downs, a program that handled its own crash,
         a program that ended with an exit code only). On the first twelve incidents this is the same split that was
         first made by hand from Claude Code's transcripts.
  A summary is written next to the table (threeway-summary.json): per way and model the number of first-rank hits, wrong
         accusations, the cost and time of one answer, what was sent to the model, and for Claude Code the commands it ran
         and the size of what it read on the PC.
"""
from __future__ import annotations

import argparse
import json
import subprocess
import sys
import tempfile
import time
from pathlib import Path

sys.path.insert(0, str(Path(__file__).parent))

import ledger  # noqa: E402
from agent_posthoc import incident  # noqa: E402
from cases import ENGINE, load_cases  # noqa: E402
from grade import grade, same  # noqa: E402
from pricing import PRICES, usage_cost  # noqa: E402
from prompts import ANSWER_SCHEMA, PROMPT_VERSION, SYSTEM, user_message  # noqa: E402
from provenance import provenance  # noqa: E402

REPO = Path(__file__).resolve().parent.parent
RUNS = Path(__file__).parent / "runs"
MAX_TOKENS = 4000


def lab_root() -> Path:
    return Path(json.loads((REPO / "lab" / "vm" / "vm.json").read_text(encoding="utf-8"))["root"])


def plan_cases(plan: Path) -> list[dict]:
    """The incidents of the plan that were made: job id, clone, case folder."""
    done = lab_root() / "cases" / "_done"
    out = []
    for j in json.loads(plan.read_text(encoding="utf-8"))["jobs"]:
        base = {"plan": plan.stem, "job": j["id"], "clone": j["name"], "scenario": j["case"], "live": bool(j.get("live")), "idle_min": int(j.get("idle_min") or 0)}
        f = done / f"{j['id']}.txt"
        if not f.exists():
            out.append({**base, "made": False, "why": "not run yet"})
            continue
        text = f.read_text(encoding="utf-8-sig").strip()
        if "case " not in text or text.startswith("not a case"):
            out.append({**base, "made": False, "why": text[:120]})
            continue
        case_dir = Path(text.split("case ", 1)[1].strip())
        out.append({**base, "made": True, "case_dir": case_dir, "case_id": f"{case_dir.parent.name}/{case_dir.name}"})
    return out


def windows_recorded(snapshot: dict) -> bool:
    """Did Windows itself write the incident down? An Application Error (1000) or Application Hang (1002) event in the
    collector's record. Read from the record, not from any answer."""
    return any(e.get("id") in (1000, 1002) for e in (snapshot.get("events") or []) if isinstance(e, dict))


def ask(client, model: str, system: str, text: str) -> tuple[dict | None, str, float, dict]:
    msg = client.messages.create(model=model, max_tokens=MAX_TOKENS, system=system, messages=[{"role": "user", "content": text}],
                                 output_config={"format": {"type": "json_schema", "schema": ANSWER_SCHEMA}})
    usage = {k: v for k, v in msg.usage.to_dict().items() if isinstance(v, (int, float))}
    usd = usage_cost(model, usage)
    if msg.stop_reason == "refusal":
        return None, "refusal", usd, usage
    if msg.stop_reason == "max_tokens":
        return None, "truncated", usd, usage
    try:
        return json.loads("".join(b.text for b in msg.content if b.type == "text")), "ok", usd, usage
    except ValueError:
        return None, "unparseable", usd, usage


def engine_first(case) -> dict:
    snap = case.dump_dir / "engine-snapshot.json"
    with tempfile.TemporaryDirectory() as td:
        out = Path(td) / "e.json"
        t0 = time.perf_counter()
        r = subprocess.run([str(ENGINE), "diagnose", str(snap), "--json", str(out)], capture_output=True)
        ms = round((time.perf_counter() - t0) * 1000)
        if r.returncode != 0 or not out.exists():
            return {"status": "engine_failed"}
        d = json.loads(out.read_text(encoding="utf-8-sig"))
    cands = d.get("candidates") or []
    names = [case.truth.get("culprit")] + list(case.truth.get("also") or [])
    def hit(c):
        return any(same(c.get("subject"), n) or same(c.get("label"), n) or same(c.get("product"), n) for n in names if n)
    rank = next((i + 1 for i, c in enumerate(cands) if hit(c)), None)
    first = cands[0] if cands else {}
    return {"status": "ok", "ms": ms, "rank": rank, "first": first.get("subject") or first.get("label"), "first_share": round(float(first.get("probability") or 0) * 100),
            "culprit_share": round(float(cands[rank - 1].get("probability") or 0) * 100) if rank else None, "weak_evidence": bool(d.get("weak_evidence"))}


def collect_cc(case_ids: set[str]) -> dict:
    """Claude Code's stored runs, by (case, condition, model). What it read on the PC and what it sent is taken from the
    saved stream of the run (runs made before 2026-12-06 noon did not put it into their result row)."""
    from cc_posthoc import read_stream
    got: dict = {}
    for d in sorted(RUNS.glob("*-CC*-*")):
        f = d / "results.jsonl"
        if not f.exists():
            continue
        for line in f.read_text(encoding="utf-8").splitlines():
            r = json.loads(line)
            if r["case"] not in case_ids:
                continue
            st = read_stream(d / "stream.jsonl")
            usage = (st.get("result") or {}).get("usage") or {}
            r["result_chars"] = st.get("result_chars")
            r["in_tokens"] = sum(int(usage.get(k) or 0) for k in ("input_tokens", "cache_read_input_tokens", "cache_creation_input_tokens"))
            r["out_tokens"] = int(usage.get("output_tokens") or 0)
            r["commands"] = [t.get("input") for t in st.get("tools") or []]
            got[(r["case"], r["condition"], r["model"])] = {**r, "run": d.name}
    return got


def mark(g: dict | None, status: str = "ok") -> str:
    if g is None or status != "ok":
        return status
    if g.get("top1"):
        return "top1"
    if g.get("top1") is None:
        return "none-ok" if g.get("none_correct") else ("abstain" if g.get("abstained") else "accuses")
    return "wrong" if g.get("false_accusation") else ("top3" if g.get("top3") else "not found")


def main() -> int:
    ap = argparse.ArgumentParser()
    ap.add_argument("--plan", required=True, help="one plan or several, comma separated")
    ap.add_argument("--phase", required=True)
    ap.add_argument("--models", default="claude-haiku-5-5,claude-sonnet-5-5")
    ap.add_argument("--collect-only", action="store_true", help="no paid call: the engine, Claude Code's stored runs and stored answers of an earlier run of this tool")
    ap.add_argument("--max-usd", type=float, default=3.0)
    # 2026-12-09 (owner: "4가지 모두 진행"): only the ways named here are ASKED; stored answers of every way are still read
    # and printed. Used to finish A0t for Opus · Fable (review 7절 15번, about 0.6 USD) without also paying to fill A0 · A4.
    ap.add_argument("--ways", default="A0,A0t,A4", help="ways to ask, comma separated (A0, A0t, A4)")
    args = ap.parse_args()
    ask_ways = {w.strip() for w in args.ways.split(",") if w.strip()}
    models = [m.strip() for m in args.models.split(",") if m.strip()]
    for m in models:
        if m not in PRICES:
            ap.error(f"unknown model {m}")
    jobs = [j for p in args.plan.split(",") if p.strip() for j in plan_cases(Path(p.strip()))]
    made = [j for j in jobs if j["made"]]
    by_id = {c.id: c for c in load_cases(str(lab_root() / "cases"))}
    out_dir = RUNS / (time.strftime("%Y%m%d-%H%M%S") + "-threeway")
    prev = sorted(RUNS.glob("*-threeway"))
    stored: dict = {}
    for d in prev:
        f = d / "results.jsonl"
        if f.exists():
            for line in f.read_text(encoding="utf-8").splitlines():
                r = json.loads(line)
                stored[(r["case"], r["way"], r["model"])] = r
    client = None
    if not args.collect_only:
        import anthropic
        from count_tokens import api_key
        ledger.check(args.phase, 0.5)
        client = anthropic.Anthropic(api_key=api_key(), max_retries=3)
        out_dir.mkdir(parents=True)
        (out_dir / "config.json").write_text(json.dumps({"plan": args.plan, "models": models, "prompt_version": PROMPT_VERSION, "bundle": "b4", "phase": args.phase,
                                                          "cases": [j["case_id"] for j in made], "ways_asked": sorted(ask_ways), "post_hoc": True, "test_set": False, **provenance()},
                                                         indent=2, ensure_ascii=False), encoding="utf-8")
    cc = collect_cc({j["case_id"] for j in made})
    spent = 0.0
    table = []
    for j in jobs:
        if not j["made"]:
            table.append({**j, "cells": {}})
            continue
        cid = j["case_id"]
        c = by_id.get(cid)
        truth, sentence, when, target = incident(j["case_dir"])
        told = (target[:-4] if target.lower().endswith(".exe") else target) if target else ""
        cells: dict = {}
        recorded = windows_recorded(c.snapshot()) if c is not None else None
        if c is not None:
            e = engine_first(c)
            cells["engine"] = {"mark": ("top1" if e.get("rank") == 1 else (f"rank {e.get('rank')}" if e.get("rank") else "not listed")) if e["status"] == "ok" else e["status"], **e}
        for way in ("A0", "A0t", "A4"):
            for m in models:
                key = (cid, way, m)
                if way == "A0t" and not told:
                    continue
                if key in stored:
                    cells[f"{way}:{m}"] = stored[key]
                    continue
                if args.collect_only or client is None or c is None and way == "A4" or way not in ask_ways:
                    continue
                if spent >= args.max_usd or ledger.near_limit(args.phase):
                    print("cap reached - stop asking")
                    client = None
                    break
                text = sentence if way == "A0" else (sentence + f" 그때 쓰고 있던 프로그램은 {told} 입니다." if way == "A0t" else user_message("A4", c, "b4")[0])
                t0 = time.perf_counter()
                try:
                    ans, status, usd, usage = ask(client, m, SYSTEM, text)
                except Exception as ex:  # noqa: BLE001
                    ans, status, usd, usage = None, f"error {type(ex).__name__}", 0.0, {}
                secs = round(time.perf_counter() - t0, 1)
                spent += usd
                ledger.record(args.phase, m, usd, usage, out_dir.name, f"{cid} {way}")
                g = grade(ans, truth, None, status)
                row = {"case": cid, "way": way, "model": m, "status": status, "grade": g, "mark": mark(g, status), "first": ((ans or {}).get("candidates") or [{}])[0].get("name") if (ans or {}).get("candidates") else None,
                       "verdict": (ans or {}).get("verdict"), "usd": round(usd, 5), "seconds": secs, "sent_chars": len(text),
                       "in_tokens": sum(int(usage.get(k) or 0) for k in ("input_tokens", "cache_read_input_tokens", "cache_creation_input_tokens")), "out_tokens": int(usage.get("output_tokens") or 0),
                       "answer": ans}
                with (out_dir / "results.jsonl").open("a", encoding="utf-8") as f:
                    f.write(json.dumps(row, ensure_ascii=False) + "\n")
                cells[f"{way}:{m}"] = row
        for (kc, cond, m), r in cc.items():
            if kc != cid:
                continue
            cells[f"{cond}:{m}"] = {"mark": mark(r.get("grade"), r.get("status", "ok")), "first": r.get("first"), "verdict": (r.get("grade") or {}).get("verdict"), "tools": r.get("tools"),
                                    "usd": r.get("usd"), "seconds": r.get("cc_seconds"), "wall_seconds": r.get("seconds"), "minutes_after": r.get("minutes_after_incident"), "run": r.get("run"),
                                    "result_chars": r.get("result_chars"), "in_tokens": r.get("in_tokens"), "out_tokens": r.get("out_tokens"), "commands": r.get("commands"),
                                    "live_alive_after": r.get("live_alive_after")}
        table.append({**{k: (str(v) if isinstance(v, Path) else v) for k, v in j.items()}, "truth": truth.get("culprit"), "victim": truth.get("victim"), "symptom": truth.get("symptom"), "told": told,
                      "windows_recorded": recorded, "cells": cells})

    cc_models = sorted({k.split(":", 1)[1] for t in table for k in t.get("cells", {}) if k.startswith("CC")}, key=lambda m: ("sonnet" not in m, m))
    heads = [f"A0 {'/'.join(short(m) for m in models)}", "A0t", "CC " + "/".join(short(m) for m in cc_models), "CCt", "CCl", "engine", "A4"]
    print(f"\n{'plan':8} {'incident':40} {'truth':20} {'rec':>3} " + "".join(f"{h:>17}" for h in heads))
    for t in table:
        if not t.get("made"):
            print(f"{t['plan']:8} {t['clone'] + '-' + t['scenario']:40} (not made: {t.get('why')})")
            continue
        cs = t["cells"]
        def two(way, ms=models):
            return "/".join((cs.get(f"{way}:{m}") or {}).get("mark", "-") for m in ms)
        print(f"{t['plan']:8} {t['clone'] + '-' + t['scenario']:40} {str(t['truth'])[:20]:20} {('yes' if t['windows_recorded'] else 'no'):>3} {two('A0'):>17} {two('A0t'):>17} {two('CC', cc_models):>17} {two('CCt', cc_models):>17} "
              f"{two('CCl', cc_models):>17} {(cs.get('engine') or {}).get('mark', '-'):>17} {two('A4'):>17}")
    summary = summarize(table)
    print("\nway:model                     group        n  top1 wrong  usd/answer   seconds  in-tokens  commands  read-chars")
    for key in sorted(summary):
        for grp in ("recorded", "unrecorded", "all"):
            r = summary[key].get(grp)
            if not r or not r["n"]:
                continue
            print(f"{key:29} {grp:10} {r['n']:3} {r['top1']:5} {r['wrong']:5}  {fmt(r.get('usd_avg'), 4):>10} {fmt(r.get('seconds_avg'), 1):>9} {fmt(r.get('in_tokens_avg'), 0):>10} {fmt(r.get('tools_avg'), 1):>9} {fmt(r.get('result_chars_avg'), 0):>11}")
    dest_dir = out_dir if out_dir.exists() else RUNS
    dest = dest_dir / "threeway-table.json"
    dest.write_text(json.dumps(table, indent=1, ensure_ascii=False, default=str), encoding="utf-8")
    (dest_dir / "threeway-summary.json").write_text(json.dumps({"plans": args.plan, "summary": summary}, indent=1, ensure_ascii=False), encoding="utf-8")
    print(f"\nspent {spent:.3f} USD -> {dest}")
    return 0


def short(model: str) -> str:
    return "S" if "sonnet" in model else "H" if "haiku" in model else "O" if "opus" in model else model


def fmt(v, digits: int) -> str:
    return "-" if v is None else f"{v:.{digits}f}"


def summarize(table: list[dict]) -> dict:
    """Per way (and model): how many incidents, how many first-rank hits and wrong accusations, and the averages of what
    one answer cost. Three groups: incidents Windows recorded, incidents it did not, all."""
    out: dict = {}
    def add(key: str, grp: str, cell: dict, hit: bool, wrong: bool) -> None:
        r = out.setdefault(key, {}).setdefault(grp, {"n": 0, "top1": 0, "wrong": 0, "_sum": {}, "_cnt": {}})
        r["n"] += 1
        r["top1"] += int(hit)
        r["wrong"] += int(wrong)
        for f, src in (("usd", "usd"), ("seconds", "seconds"), ("in_tokens", "in_tokens"), ("out_tokens", "out_tokens"), ("tools", "tools"), ("result_chars", "result_chars"), ("sent_chars", "sent_chars"), ("ms", "ms")):
            v = cell.get(src)
            if isinstance(v, (int, float)):
                r["_sum"][f] = r["_sum"].get(f, 0.0) + v
                r["_cnt"][f] = r["_cnt"].get(f, 0) + 1
    for t in table:
        if not t.get("made"):
            continue
        grp = "recorded" if t.get("windows_recorded") else "unrecorded"
        for key, cell in (t.get("cells") or {}).items():
            m = cell.get("mark")
            for g in (grp, "all"):
                add(key, g, cell, m == "top1", m == "wrong")
    for key in out:
        for grp, r in out[key].items():
            for f, total in r.pop("_sum").items():
                r[f + "_avg"] = round(total / r["_cnt"][f], 5)
            r.pop("_cnt", None)
    return out


if __name__ == "__main__":
    try:
        sys.exit(main())
    except Exception as e:  # noqa: BLE001
        if type(e).__name__ == "BudgetExceeded":
            print(f"BUDGET: {e}")
            sys.exit(4)
        raise
