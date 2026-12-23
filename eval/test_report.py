"""The test-set table (docs/evaluation-design-v3.md, "시험용 결과"), made again from the stored runs. No model is involved.

    eval\\.venv\\Scripts\\python.exe eval\\test_report.py [--json eval\\runs\\test-1-summary.json]

Why (2026-12-09 review, docs/review-2026-12-09.md 4.2): the test numbers in the presentation came from the documents, not
from a script - eval/summarize.py mixes test and development runs of the same method, and there was no code for the exact
McNemar test or the Wilson interval. This script pins the test runs by name (the 18 runs of phase exp_a and the engine
files) and prints every number the presentation uses, with the caveats next to them:
  per method and model, per repeat: culprit first / culprit cases, "no problem" on healthy cases, false accusations
  whether the repeats gave the same answer on every case (then the sample is the 55 cases, not 165 answers)
  Wilson 95% interval on one repeat; exact McNemar on the pre-registered pairs (C2: A2 vs A4, and A3 vs A4, A2c)
  the same numbers without the 7 runs the engine touched in the 11/15 procedure slip (evaluation-design-v3.md, 11/15)
  results by the plan that made the case (test-1 injected faults / test-2·3 real bugs and Windows work - a split written before the runs)
Grades come from results.regraded.jsonl when eval/regrade.py has written one (the current grader), else results.jsonl.
Reads only eval/runs and the NAMES of the development case folders - the frozen test folder is not opened.
"""
from __future__ import annotations

import json
import math
import sys
from collections import defaultdict
from pathlib import Path

RUNS = Path(__file__).parent / "runs"
DEV_ROOT = Path(r"F:\pca-vm\cases")

# the test runs (phase exp_a). P3 was asked once per run, three runs in a row = three repeats.
METHODS = {
    ("A0", "haiku"): ["20261204-151147-A0-haiku-5-5-b4"],
    ("A0", "sonnet"): ["20261204-151301-A0-sonnet-5-5-b4"],
    ("A0", "opus"): ["20261204-151301-A0-opus-5-5-b4"],
    ("A3", "haiku"): ["20261204-151444-A3-haiku-5-5-b4"],
    ("A3", "sonnet"): ["20261204-151444-A3-sonnet-5-5-b4"],
    ("A3", "opus"): ["20261204-151444-A3-opus-5-5-b4"],
    ("A4", "haiku"): ["20261204-151444-A4-haiku-5-5-b4"],
    ("A4", "sonnet"): ["20261204-151444-A4-sonnet-5-5-b4"],
    ("A4", "opus"): ["20261204-151444-A4-opus-5-5-b4"],
    ("A2", "haiku"): ["20261204-160158-A2-haiku-5-5"],
    ("A2c", "haiku"): ["20261204-161446-A2c-haiku-5-5"],
    ("P3r1", "haiku"): ["20261205-022213-P3-haiku-5-5-b4", "20261205-022215-P3-haiku-5-5-b4", "20261205-022217-P3-haiku-5-5-b4"],
    ("P3r2", "haiku"): ["20261205-132506-P3-haiku-5-5-b4", "20261205-132509-P3-haiku-5-5-b4", "20261205-132511-P3-haiku-5-5-b4"],
    ("P3r2", "sonnet"): ["20261205-132503-P3-sonnet-5-5-b4"],
}
POSTHOC = {"A2c", "P3r1", "P3r2"}          # made after the freeze - not pre-registered
ENGINES = {"engine d69cf63 (frozen, 12/4)": "20261206-engine-versions/test_d69cf63.json",
           "engine 27737e3 (12/9, 2026.12.09.x)": "20261206-engine-versions/test_27737e3-1209.json"}
# 11/15: review_cases.py ran the engine on these 7 test runs while the test session was running (evaluation-design-v3.md)
SLIP = {"20261114-233947", "20261114-234600", "20261114-235637", "20261115-000327", "20261115-000959", "20261115-001944", "20261115-002449"}


def wilson(k: int, n: int, z: float = 1.959964) -> tuple[float, float]:
    if n == 0:
        return (0.0, 0.0)
    p = k / n
    d = 1 + z * z / n
    c = (p + z * z / (2 * n)) / d
    h = z * math.sqrt(p * (1 - p) / n + z * z / (4 * n * n)) / d
    return (max(0.0, c - h), min(1.0, c + h))


def mcnemar_exact(b: int, c: int) -> float:
    n = b + c
    if n == 0:
        return 1.0
    return min(1.0, 2 * sum(math.comb(n, i) for i in range(min(b, c) + 1)) / 2 ** n)


def fisher_two_sided(a: int, b: int, c: int, d: int) -> float:
    """2x2 table [[a, b], [c, d]]"""
    r1, r2, c1, n = a + b, c + d, a + c, a + b + c + d

    def pr(x: int) -> float:
        return math.comb(r1, x) * math.comb(r2, c1 - x) / math.comb(n, c1)
    p0 = pr(a)
    return min(1.0, sum(pr(x) for x in range(max(0, c1 - r2), min(r1, c1) + 1) if pr(x) <= p0 * (1 + 1e-9)))


def load_rows(run: str) -> list[dict]:
    d = RUNS / run
    f = d / "results.regraded.jsonl"
    if not f.exists():
        f = d / "results.jsonl"
    return [json.loads(l) for l in f.read_text(encoding="utf-8").splitlines() if l.strip()]


def scenario(case: str) -> str:
    return case.split("/")[0].replace("+alias", "").split("-", 1)[1]


def test_part(case: str) -> str:
    """Which plan made the case - a split written down BEFORE the test runs, not after:
    test-1 (lab/vm/plans/test-1.json) = faults injected by the same generator the development cases used;
    test-2 · test-3 = "the HARD cases ... every scenario is a bug, a program or a kind of work that no development run has shown"
    (the note at the top of lab/vm/plans/test-2.json, 11/15). Their scenario names start with real- · sys- · work-."""
    s = scenario(case)
    if s.startswith("real-"):
        return "real program bug (test-2/3)"
    if s.startswith(("sys-", "work-")):
        return "Windows' own work (test-2/3)"
    return "injected fault (test-1)"


def right(g: dict) -> bool:
    """Culprit first. An answer that could not be graded (cut off at the token limit) counts as not right - the user got no answer."""
    return g.get("status") == "ok" and bool(g.get("top1"))


def answers(key: tuple[str, str]) -> dict[int, dict[str, dict]]:
    """repeat -> case -> grade"""
    out: dict[int, dict[str, dict]] = defaultdict(dict)
    for i, run in enumerate(METHODS[key]):
        for r in load_rows(run):
            rep = r.get("rep", 1) if len(METHODS[key]) == 1 else i + 1
            out[rep][r["case"]] = dict(r["grade"], culprit=r.get("truth"))
    return out


def count(rep: dict[str, dict], keep=lambda c: True) -> dict:
    kept = [g for c, g in rep.items() if keep(c)]
    cul = [g for g in kept if g["culprit"]]
    healthy = [g for g in kept if not g["culprit"]]
    ok = [g for g in cul if g["status"] == "ok"]
    return {"culprit_cases": len(cul), "graded": len(ok), "top1": sum(1 for g in ok if g["top1"]),
            "not_graded": len(cul) - len(ok), "healthy": len(healthy),
            "none_correct": sum(1 for g in healthy if g.get("none_correct")),
            "false_accusation": sum(1 for g in kept if g.get("false_accusation"))}


def main() -> int:
    argv = sys.argv[1:]
    out_json = Path(argv[argv.index("--json") + 1]) if "--json" in argv else None
    report: dict = {"methods": {}, "pairs": {}, "engines": {}, "scenarios": {}, "slip_excluded": {}}
    dev = {scenario(p.name) for p in DEV_ROOT.iterdir()
           if p.is_dir() and "-" in p.name and not p.name.startswith("_")} if DEV_ROOT.exists() else set()
    data = {k: answers(k) for k in METHODS}

    print("== per method, per repeat: culprit first / culprit cases graded (not graded) · healthy 'no problem' · false accusations")
    for key, reps in data.items():
        per = {rep: count(g) for rep, g in sorted(reps.items())}
        first = per[min(per)]
        same = all({c: g["top1"] for c, g in reps[r].items()} == {c: g["top1"] for c, g in reps[min(reps)].items()} for r in reps)
        lo, hi = wilson(first["top1"], first["graded"])
        tot_k = sum(p["top1"] for p in per.values())
        tot_n = sum(p["graded"] for p in per.values())
        tag = " (post hoc)" if key[0] in POSTHOC else ""
        print(f"{key[0]:5s} {key[1]:6s}{tag:12s} " + " | ".join(f"r{r}: {p['top1']}/{p['graded']}" + (f" ({p['not_graded']})" if p['not_graded'] else "")
              + f" · none {p['none_correct']}/{p['healthy']} · fa {p['false_accusation']}" for r, p in per.items())
              + f"   total {tot_k}/{tot_n}" + ("   repeats identical" if len(reps) > 1 and same else "")
              + f"   r1 Wilson95 {lo:.1%}-{hi:.1%}")
        report["methods"][f"{key[0]}/{key[1]}"] = {"runs": METHODS[key], "per_repeat": per, "total_top1": tot_k, "total_graded": tot_n,
                                                   "repeats_identical": same, "wilson95_r1": [lo, hi], "post_hoc": key[0] in POSTHOC}

    # 2026-12-09 (second session): every culprit case that BOTH methods were asked about. An answer cut off at the token limit
    # counts as not right (A2c has 3 of them) - before, such cases were dropped, which gave A2 vs A2c p 0.02 instead of 0.21.
    # A2's 6 cases that were too large to send are not in its results at all (pre-registered: the comparison is on the 49 sent).
    print("\n== paired, same cases, exact McNemar (b = only the first right, c = only the second right; a cut-off answer is not right)")
    for a, b in [(("A2", "haiku"), ("A4", "haiku")), (("A2", "haiku"), ("A3", "haiku")), (("A2", "haiku"), ("A2c", "haiku")),
                 (("A2c", "haiku"), ("A4", "haiku")), (("A3", "haiku"), ("A4", "haiku")), (("A3", "sonnet"), ("A4", "sonnet"))]:
        x, y = data[a][1], data[b][1]
        both = [c for c in x if c in y and x[c]["culprit"]]
        kb = sum(1 for c in both if right(x[c]) and not right(y[c]))
        kc = sum(1 for c in both if right(y[c]) and not right(x[c]))
        p = mcnemar_exact(kb, kc)
        name = f"{a[0]}/{a[1]} vs {b[0]}/{b[1]}"
        k1, k2 = sum(1 for c in both if right(x[c])), sum(1 for c in both if right(y[c]))
        print(f"{name:28s} n {len(both)}: {k1} vs {k2}, b {kb} c {kc}, p {p:.5f}  (repeat 1)")
        report["pairs"][name] = {"n": len(both), "first": k1, "second": k2, "b": kb, "c": kc, "p": p}

    print("\n== the engine alone (method A1, no model)")
    for name, f in ENGINES.items():
        p = RUNS / f
        if not p.exists():
            print(f"{name}: file missing ({f})")
            continue
        rows = json.loads(p.read_text(encoding="utf-8"))
        cul = [r for r in rows if r.get("culprit")]
        k = sum(1 for r in cul if r.get("rank") == 1)
        shares = sorted(r.get("top_share") or 0 for r in rows if not r.get("culprit"))
        misses = [r["id"] for r in cul if r.get("rank") != 1]
        lo, hi = wilson(k, len(cul))
        k_slip = sum(1 for r in cul if r.get("rank") == 1 and r["id"].split("/")[-1] not in SLIP)
        n_slip = sum(1 for r in cul if r["id"].split("/")[-1] not in SLIP)
        print(f"{name}: {k}/{len(cul)} (Wilson95 {lo:.1%}-{hi:.1%}), missed {misses}; healthy {len(shares)}: the engine still names someone first in all, share {shares[0]:.0%}-{shares[-1]:.0%}; without the 11/15 runs {k_slip}/{n_slip}")
        report["engines"][name] = {"file": f, "top1": k, "culprit_cases": len(cul), "missed": misses, "healthy_first_share": [shares[0], shares[-1]],
                                   "without_slip": [k_slip, n_slip]}

    print("\n== without the 7 runs of the 11/15 slip (all repeats)")
    found = {c for c in data[("A4", "haiku")][1] if c.split("/")[-1] in SLIP}
    print(f"slip runs found among the test cases: {len(found)} of {len(SLIP)}")
    for key in [("A4", "haiku"), ("A4", "sonnet"), ("A4", "opus"), ("A3", "haiku"), ("A3", "sonnet"), ("A3", "opus"), ("A2", "haiku")]:
        per = {rep: count(g, keep=lambda c: c.split("/")[-1] not in SLIP) for rep, g in data[key].items()}
        k = sum(p["top1"] for p in per.values())
        n = sum(p["graded"] for p in per.values())
        print(f"{key[0]}/{key[1]}: {k}/{n}  (per repeat " + ", ".join(f"{p['top1']}/{p['graded']}" for p in per.values()) + ")")
        report["slip_excluded"][f"{key[0]}/{key[1]}"] = [k, n]

    print("\n== by scenario (product A4 Haiku, repeat 1; engine = frozen) - 'dev' = a development case folder has the same scenario name")
    eng = {r["id"]: r for r in json.loads((RUNS / ENGINES["engine d69cf63 (frozen, 12/4)"]).read_text(encoding="utf-8"))}
    by = defaultdict(lambda: {"cases": 0, "culprit": 0, "a4_top1": 0, "a4_fa": 0, "engine_top1": 0, "in_dev": False})
    for c, g in data[("A4", "haiku")][1].items():
        s = scenario(c)
        b = by[s]
        b["in_dev"] = s in dev
        b["cases"] += 1
        b["a4_fa"] += 1 if g.get("false_accusation") else 0
        if g["culprit"]:
            b["culprit"] += 1
            b["a4_top1"] += 1 if g["top1"] else 0
            b["engine_top1"] += 1 if (eng.get(c) or {}).get("rank") == 1 else 0
    for s, b in sorted(by.items(), key=lambda kv: (test_part("x-" + kv[0]), kv[0])):
        print(f"  {'dev ' if b['in_dev'] else 'new '} {s:28s} cases {b['cases']}  culprit {b['culprit']}  A4 {b['a4_top1']}  engine {b['engine_top1']}  A4 false accusations {b['a4_fa']}"
              f"   [{test_part('x-' + s)}]")

    # 2026-12-09 (second session): the split is the one the test plans wrote down before the runs (test_part), not a grouping
    # of names made afterwards. The first version of this script split by "a development folder has the exact same scenario
    # name" (37 / 29 cases) and the review (3.2) grouped by hand (60 / 6) - both are rules made after seeing the results.
    print("\n== by the plan that made the case (written before the test runs) - product A4, all three models, every repeat; engine = frozen")
    parts = sorted({test_part(c) for c in data[("A4", "haiku")][1]})
    split: dict = {}
    for part in parts:
        row = {"cases": 0, "culprit": 0, "engine_top1": 0, "engine_top1_1209": 0}
        eng1209 = {r["id"]: r for r in json.loads((RUNS / ENGINES["engine 27737e3 (12/9, 2026.12.09.x)"]).read_text(encoding="utf-8"))} \
            if (RUNS / ENGINES["engine 27737e3 (12/9, 2026.12.09.x)"]).exists() else {}
        for c, g in data[("A4", "haiku")][1].items():
            if test_part(c) != part:
                continue
            row["cases"] += 1
            if g["culprit"]:
                row["culprit"] += 1
                row["engine_top1"] += 1 if (eng.get(c) or {}).get("rank") == 1 else 0
                row["engine_top1_1209"] += 1 if (eng1209.get(c) or {}).get("rank") == 1 else 0
        for key in [("A4", "haiku"), ("A4", "sonnet"), ("A4", "opus"), ("A3", "haiku"), ("A3", "sonnet"), ("A3", "opus")]:
            per = []
            for rep, gs in sorted(data[key].items()):
                kept = {c: g for c, g in gs.items() if test_part(c) == part}
                per.append([sum(1 for g in kept.values() if g["culprit"] and right(g)), sum(1 for g in kept.values() if g.get("false_accusation"))])
            row[f"{key[0]}/{key[1]}"] = per
        split[part] = row
        a4 = row["A4/haiku"][0]
        print(f"  {part:30s} cases {row['cases']:2d} (culprit {row['culprit']:2d}): A4 Haiku r1 {a4[0]}/{row['culprit']} · false accusations {a4[1]}"
              f"  | Sonnet {row['A4/sonnet'][0][0]} · Opus {row['A4/opus'][0][0]} | engine {row['engine_top1']}/{row['culprit']} (12/9 engine {row['engine_top1_1209']})")
    # a case is wrong when its culprit is not first, or when it gets a false accusation (A4 Haiku, repeat 1)
    g1 = data[("A4", "haiku")][1]
    wrong = {c for c, g in g1.items() if (g["culprit"] and not right(g)) or g.get("false_accusation")}
    hard = {c for c in g1 if not test_part(c).startswith("injected")}
    a, b = len(wrong - hard), len(g1) - len(hard) - len(wrong - hard)
    c_, d = len(wrong & hard), len(hard) - len(wrong & hard)
    p = fisher_two_sided(a, b, c_, d)
    print(f"  cases with a wrong answer (A4 Haiku r1): injected {a}/{a + b}, test-2/3 {c_}/{c_ + d}, Fisher p {p:.4f} - wrong cases: {sorted(wrong)}")
    report["scenarios"] = {"by_scenario": by, "by_plan": split,
                           "wrong_cases": {"injected": [a, a + b], "test_2_3": [c_, c_ + d], "fisher_p": p, "cases": sorted(wrong)}}

    if out_json:
        out_json.write_text(json.dumps(report, indent=2, ensure_ascii=False, default=dict), encoding="utf-8")
        print(f"\nwritten: {out_json}")
    return 0


if __name__ == "__main__":
    sys.exit(main())
