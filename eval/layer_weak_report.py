"""Layer verdict and the engine's own "weak evidence" flag, per case. No model is involved; nothing is paid for.

    eval\\.venv\\Scripts\\python.exe eval\\layer_weak_report.py F:\\pca-vm\\cases-test --test [--engine path\\crash_engine.exe] [--json out.json]

Written 2026-12-10 for two lines of the 11/2 plan that had no number:
  goal 1  "layer accuracy"            - the engine prints a layer (SW / DRIVER / HW); it was never counted against the answer key
  goal 2  "asserting without evidence" - the engine always lists candidates, also on a healthy PC. It also sets `weak_evidence`
                                         when the first candidate has no observed evidence. Counted here: on cases without a
                                         culprit, how often the engine names somebody WITHOUT that flag.

The layer of the answer is fixed here from the answer key's cause category, before any engine output is read. Every category in
the development and test sets is a software cause, so the answer layer is SW for every culprit case: this measures whether the
engine keeps a software incident in the software layer. It says nothing about driver or hardware incidents (none in either set).

Reading the test set again is recorded in docs/evaluation-design-v3.md ("12/10"). Nothing may be tuned on what this prints.
"""
from __future__ import annotations

import json
import sys
from collections import Counter
from pathlib import Path

sys.path.insert(0, str(Path(__file__).parent))
import cases as cases_mod  # noqa: E402
from engine_rank import culprit_names, is_named, run_engine  # noqa: E402

# answer-key cause category -> layer. Fixed before measuring (2026-12-10); all are software causes.
LAYER_OF = {
    "app_bug": "SW", "third_party_module": "SW", "cpu_contention": "SW", "disk_contention": "SW", "memory_leak": "SW",
    "memory_pressure": "SW", "system_work": "SW", "blocked_by_other": "SW", "user_workload": "SW",
}


def measure(root: Path, engine: Path) -> list[dict]:
    rows = []
    for c in cases_mod.load_cases(root):
        eo = run_engine(engine, c)
        cands = eo.get("candidates") or []
        cat = c.truth.get("cause_category") or "none"
        names = culprit_names(c) if c.truth.get("culprit") else []
        rank = next((i for i, x in enumerate(cands, 1) if is_named(x, names)), None) if names else None
        layer = eo.get("layer") or {}
        rows.append({
            "id": c.id, "symptom": c.truth.get("symptom") or "none", "category": cat, "culprit": c.truth.get("culprit"),
            "answer_layer": LAYER_OF.get(cat) if c.truth.get("culprit") else None,
            "engine_layer": layer.get("top"), "layer_share": round((layer.get("probability") or {}).get(layer.get("top"), 0), 3),
            "weak_evidence": bool(eo.get("weak_evidence")), "rank": rank,
            "top": cands[0].get("label") if cands else None, "top_share": round(cands[0].get("probability", 0), 3) if cands else None,
            "top_observed": bool(cands[0].get("observed")) if cands else None,
            "warnings": len(eo.get("warnings") or []),
        })
    return rows


def summary(rows: list[dict]) -> None:
    cul = [r for r in rows if r["culprit"]]
    non = [r for r in rows if not r["culprit"]]
    ok = [r for r in cul if r["engine_layer"] == r["answer_layer"]]
    print(f"{len(rows)} cases: {len(cul)} with a culprit, {len(non)} without")
    print(f"\nlayer: engine layer = answer layer in {len(ok)}/{len(cul)}   answer layers: {dict(Counter(r['answer_layer'] for r in cul))}")
    for r in cul:
        if r["engine_layer"] != r["answer_layer"]:
            print(f"   MISS {r['id']:52} answer {r['answer_layer']} engine {r['engine_layer']} {r['layer_share']:.0%}  rank {r['rank']}  first: {r['top']}")
    first = [r for r in cul if r["rank"] == 1]
    print(f"\nculprit first: {len(first)}/{len(cul)}   of these flagged weak: {sum(r['weak_evidence'] for r in first)}")
    print(f"culprit cases flagged weak: {sum(r['weak_evidence'] for r in cul)}/{len(cul)}")
    print(f"\nno culprit ({len(non)}): engine names a first candidate in {sum(1 for r in non if r['top'])}, "
          f"flags weak evidence in {sum(r['weak_evidence'] for r in non)}, names one WITHOUT the flag in "
          f"{sum(1 for r in non if r['top'] and not r['weak_evidence'])}")
    for r in non:
        print(f"   {r['id']:52} {r['category']:14} weak={r['weak_evidence']!s:5} first: {r['top']} {(r['top_share'] or 0):.0%} observed={r['top_observed']}")


def main() -> int:
    argv = sys.argv[1:]
    opt = {k: argv[argv.index(k) + 1] for k in ("--engine", "--json") if k in argv}
    args = [a for a in argv if not a.startswith("-") and a not in opt.values()]
    if not args:
        print(__doc__)
        return 1
    root = Path(args[0])
    if root.name.lower() == "cases-test" and "--test" not in argv:
        print("cases-test is the test set: pass --test (a recorded re-reading; nothing may be tuned on it)")
        return 2
    rows = measure(root, Path(opt.get("--engine") or cases_mod.ENGINE))
    summary(rows)
    if "--json" in opt:
        Path(opt["--json"]).write_text(json.dumps(rows, ensure_ascii=False, indent=1), encoding="utf-8")
    return 0


if __name__ == "__main__":
    sys.exit(main())
