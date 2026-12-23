"""One round of the rule-update cycle (11/2 plan, goal 8): outcomes the product recorded -> case DB in the rules ->
regression on the answer-keyed cases -> accept or reject the update. No model is involved; nothing is paid for.

    eval\\.venv\\Scripts\\python.exe eval\\feedback_cycle.py --out eval\\runs\\20261210-feedback-cycle
                                    [--sessions <folder of session_*.json>] [--engine path\\crash_engine.exe] [--no-test]

What goes in (step 1)
  The app keeps one engine session file per incident it handled (%TEMP%\\pc_crash_analyzer\\session_*.json): the snapshot,
  the checks it ran and what it reported back to the engine - `solved` when the symptom went away after the check's action
  (re-run did not crash, the hung window answered again, the load came down), `not_solved` when it did not. Those reports
  are the feedback. They are what the engine's own session would hand to the case DB once a session reaches `resolved`
  (engine/src/session.cpp finishVerification -> applyFeedback); the app never passed a rules file, so until now nothing
  was ever saved. Here the same update is applied with the engine's `feedback` command, one report at a time, oldest first.
  Skipped checks carry no information and are left out (engine/docs/engine_design.md [6]).

What comes out
  rules-before.json   the built-in rules of the engine binary (export-rules)
  rules-after.json    the same rules with the case DB updated
  feedback-log.jsonl  one line per report: when, which snapshot, symptom, candidate, result, weight before -> after
  regression-*.json   rank of the true culprit on every answer-keyed case, before and after (eval/engine_rank.py)
  report.json         the numbers printed at the end, and the verdict: accepted only if no case got worse

The gate (step 3) is the part that matters: the update is accepted only when the culprit's rank got worse in 0 cases and
the first candidate changed on 0 cases without a culprit. Otherwise rules-after.json is kept for reading and marked rejected.

The test set is read here a second time by the engine alone (as on 12/6 and 12/9). It is a regression check of an update
made from records that have nothing to do with the test set; nothing is tuned on what it shows. --no-test leaves it out.
"""
from __future__ import annotations

import glob
import json
import os
import shutil
import subprocess
import sys
from collections import Counter
from pathlib import Path

sys.path.insert(0, str(Path(__file__).parent))
import cases as cases_mod  # noqa: E402
import engine_rank  # noqa: E402

DEV = Path(r"F:\pca-vm\cases")
TEST = Path(r"F:\pca-vm\cases-test")


def scrub(text: str) -> str:
    """Paths in what is written out: the user profile becomes %USERPROFILE% (CLAUDE.md principle 6)."""
    home = os.environ.get("USERPROFILE", "")
    return text.replace(home, "%USERPROFILE%").replace(home.replace("\\", "\\\\"), "%USERPROFILE%") if home else text


def collect(sessions: Path, out: Path) -> list[dict]:
    """Every solved / not_solved report in the session files, oldest first, with its snapshot written next to the log."""
    snaps = out / "snapshots"
    snaps.mkdir(parents=True, exist_ok=True)
    items = []
    for f in sorted(glob.glob(str(sessions / "session_*.json"))):
        try:
            s = json.loads(Path(f).read_text(encoding="utf-8-sig"))
        except (OSError, ValueError):
            continue
        snap = s.get("snapshot")
        if not isinstance(snap, dict):
            continue
        for h in s.get("history") or []:
            if h.get("type") != "check" or h.get("result") not in ("solved", "not_solved"):
                continue
            ref = h.get("ref") or h.get("reference") or ""
            if "@" not in ref:
                continue
            name = Path(f).stem
            sp = snaps / f"{name}.json"
            sp.write_text(json.dumps(snap, ensure_ascii=False), encoding="utf-8")
            items.append({"session": name, "created_at": s.get("created_at"), "time": h.get("time"), "snapshot_id": snap.get("snapshot_id"),
                          "check": ref, "candidate": ref.split("@", 1)[1], "result": h["result"], "session_status": s.get("status"),
                          "snapshot_file": str(sp)})
    return items


def apply(engine: Path, items: list[dict], rules: Path) -> None:
    for it in items:
        r = subprocess.run([str(engine), "feedback", it["snapshot_file"], "--candidate", it["candidate"], "--result", it["result"],
                            "--rules", str(rules), "--save", str(rules)], capture_output=True)
        text = (r.stdout or b"").decode("utf-8", "replace").strip().splitlines()
        it["applied"] = r.returncode == 0
        it["message"] = text[0] if text else (r.stderr or b"").decode("utf-8", "replace").strip()[:200]


def case_db(rules: Path) -> dict:
    cs = json.loads(rules.read_text(encoding="utf-8-sig")).get("cases") or []
    return {(c["symptom"], c["category"], c.get("subject", "")): c for c in cs}


def regress(root: Path, engine: Path, before: Path, after: Path, out: Path, tag: str) -> dict:
    rows = {}
    for name, rules in (("before", before), ("after", after)):
        engine_rank.RULES = rules
        rows[name] = engine_rank.measure(root, engine, False)
        (out / f"regression-{tag}-{name}.json").write_text(json.dumps(rows[name], ensure_ascii=False, indent=1), encoding="utf-8")
    engine_rank.RULES = None
    a = {r["id"]: r for r in rows["before"]}
    b = {r["id"]: r for r in rows["after"]}
    better, worse, share_moved, healthy_changed = [], [], [], []
    for i in sorted(a):
        ra, rb = a[i], b[i]
        if not ra["culprit"]:
            if ra["top"] != rb["top"]:
                healthy_changed.append({"id": i, "before": ra["top"], "after": rb["top"]})
            continue
        if ra["rank"] != rb["rank"]:
            (better if (rb["rank"] or 999) < (ra["rank"] or 999) else worse).append({"id": i, "before": ra["rank"], "after": rb["rank"], "first_after": rb["top3"]})
        elif ra["culprit_share"] is not None and abs(ra["culprit_share"] - rb["culprit_share"]) >= 0.005:
            share_moved.append({"id": i, "before": ra["culprit_share"], "after": rb["culprit_share"]})
    cul_a = [r for r in rows["before"] if r["culprit"]]
    cul_b = [r for r in rows["after"] if r["culprit"]]
    return {"set": tag, "cases": len(a), "with_culprit": len(cul_a),
            "first_before": sum(1 for r in cul_a if r["rank"] == 1), "first_after": sum(1 for r in cul_b if r["rank"] == 1),
            "rank_better": better, "rank_worse": worse, "share_moved_same_rank": share_moved, "no_culprit_first_changed": healthy_changed}


def effect(engine: Path, item: dict, before: Path, after: Path, out: Path) -> dict:
    """The same recorded incident diagnosed with the old and the new rules: what the next user with it would see."""
    res = {"session": item["session"], "candidate": item["candidate"]}
    for name, rules in (("before", before), ("after", after)):
        o = out / f"effect-{item['session']}-{name}.json"
        subprocess.run([str(engine), "diagnose", item["snapshot_file"], "--json", str(o), "--rules", str(rules)], capture_output=True)
        d = json.loads(o.read_text(encoding="utf-8-sig"))
        c = next((x for x in d.get("candidates") or [] if x.get("id") == item["candidate"]), None)
        rank = next((i for i, x in enumerate(d.get("candidates") or [], 1) if x.get("id") == item["candidate"]), None)
        res[name] = {"rank": rank, "share": round(c.get("probability", 0), 4) if c else None,
                     "case_db_part": (c.get("score_parts") or {}).get("case_db") if c else None,
                     "case_db_evidence": next((e.get("detail") for e in (c.get("evidence") or []) if e.get("kind") == "case_db"), None) if c else None}
    return res


def main() -> int:
    argv = sys.argv[1:]
    opt = {k: argv[argv.index(k) + 1] for k in ("--out", "--sessions", "--engine") if k in argv}
    if "--out" not in opt:
        print(__doc__)
        return 1
    out = Path(opt["--out"])
    out.mkdir(parents=True, exist_ok=True)
    engine = Path(opt.get("--engine") or cases_mod.ENGINE)
    sessions = Path(opt.get("--sessions") or Path(os.environ["TEMP"]) / "pc_crash_analyzer")

    # 1. what the product recorded
    items = collect(sessions, out)
    print(f"1. reports found: {len(items)}  {dict(Counter(i['result'] for i in items))}")

    # 2. apply to the case DB, oldest first
    before, after = out / "rules-before.json", out / "rules-after.json"
    subprocess.run([str(engine), "export-rules", str(before)], check=True, capture_output=True)
    shutil.copyfile(before, after)
    apply(engine, items, after)
    db0, db1 = case_db(before), case_db(after)
    changed = [{"symptom": k[0], "category": k[1], "subject": k[2], "new_entry": k not in db0,
                "weight_before": db0[k]["weight"] if k in db0 else None, "weight_after": round(v["weight"], 4),
                "solved": v.get("solved", 0), "rejected": v.get("rejected", 0)}
               for k, v in sorted(db1.items()) if k not in db0 or db0[k] != v]
    print(f"2. applied: {sum(1 for i in items if i.get('applied'))}/{len(items)}   case DB entries changed or added: {len(changed)}")
    for c in changed:
        print(f"     {c['symptom']:10} {c['category']:11} {c['subject']:34} solved {c['solved']:2} / not {c['rejected']}  "
              f"weight {c['weight_before'] if c['weight_before'] is not None else '(new)'} -> {c['weight_after']}")
    with (out / "feedback-log.jsonl").open("w", encoding="utf-8") as fh:
        for i in items:
            fh.write(scrub(json.dumps({k: v for k, v in i.items() if k != "snapshot_file"}, ensure_ascii=False)) + "\n")

    # 3. the gate: nothing may get worse on the answer-keyed cases
    regs = [regress(DEV, engine, before, after, out, "dev")]
    if "--no-test" not in argv:
        regs.append(regress(TEST, engine, before, after, out, "test"))
    for r in regs:
        print(f"3. {r['set']:4} {r['cases']} cases: culprit first {r['first_before']}/{r['with_culprit']} -> {r['first_after']}/{r['with_culprit']}   "
              f"rank better {len(r['rank_better'])} worse {len(r['rank_worse'])}   share moved (same rank) {len(r['share_moved_same_rank'])}   "
              f"no-culprit first changed {len(r['no_culprit_first_changed'])}")
        for w in r["rank_worse"]:
            print(f"       WORSE  {w['id']}  {w['before']} -> {w['after']}  {w['first_after']}")
        for w in r["rank_better"]:
            print(f"       BETTER {w['id']}  {w['before']} -> {w['after']}")
    accepted = all(not r["rank_worse"] and not r["no_culprit_first_changed"] for r in regs)

    # 4. what the next diagnosis of a recorded incident looks like with the updated rules (one per candidate)
    seen, effects = set(), []
    for it in items:
        if it.get("applied") and it["candidate"] not in seen:
            seen.add(it["candidate"])
            effects.append(effect(engine, it, before, after, out))
    for e in effects:
        b, a = e["before"], e["after"]
        print(f"4. {e['candidate']:44} rank {b['rank']} -> {a['rank']}   share {b['share']} -> {a['share']}   {a['case_db_evidence'] or ''}")

    print(f"\nverdict: {'ACCEPTED - nothing got worse' if accepted else 'REJECTED - see the WORSE lines'}")
    report = {"engine": str(engine.name), "reports": len(items), "by_result": dict(Counter(i["result"] for i in items)),
              "applied": sum(1 for i in items if i.get("applied")), "case_db_changed": changed, "regression": regs, "effects": effects,
              "accepted": accepted}
    (out / "report.json").write_text(scrub(json.dumps(report, ensure_ascii=False, indent=1)), encoding="utf-8")
    return 0


if __name__ == "__main__":
    sys.exit(main())
