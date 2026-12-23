"""AI-free baseline: name the program that used the most CPU in the minutes before the mark. No model, nothing paid.

    eval\\.venv\\Scripts\\python.exe eval\\baseline_cpu.py F:\\pca-vm\\cases --set eval\\sets\\dev-1.txt     development (11/14: 7 of 23)
    eval\\.venv\\Scripts\\python.exe eval\\baseline_cpu.py F:\\pca-vm\\cases-test --test [--json out.json]  the test set, post hoc

The rule is the first entry of the collector's resource_recent.top_cpu (the order the collector writes), the same rule the
11/14 note in docs/evaluation-design-v3.md counted by hand on dev-1 (culprit first 7/23, someone named on all 13 healthy
runs). Written down on 2026-12-09 after the review (docs/review-2026-12-09.md 3.1) asked whether the engine is better than
a simple rule ON THE TEST SET. --test reads the frozen test set: post hoc, nothing may be tuned on what it prints.
The "15-line rule" of the same note was never written as code and its limits were set after seeing dev-1 - not rebuilt here.
"""
from __future__ import annotations

import json
import sys
from pathlib import Path

sys.path.insert(0, str(Path(__file__).parent))
import cases as cases_mod  # noqa: E402
from grade import same  # noqa: E402


def first_cpu(case) -> str | None:
    p = case.replay_snapshot or (case.dump_dir / "engine-snapshot.json")
    try:
        snap = json.loads(Path(p).read_text(encoding="utf-8"))
    except (OSError, ValueError):
        return None
    top = (snap.get("resource_recent") or {}).get("top_cpu") or []
    return top[0].get("name") if top else None


def main() -> int:
    argv = sys.argv[1:]
    args = [a for a in argv if not a.startswith("-") and not (argv.index(a) > 0 and argv[argv.index(a) - 1] in ("--set", "--json"))]
    if not args:
        print(__doc__)
        return 2
    root = Path(args[0])
    if root.name.lower() == "cases-test" and "--test" not in argv:
        print("cases-test is the test set: give --test for the single post-hoc count")
        return 2
    cases = cases_mod.load_cases(root)
    if "--set" in argv:
        keep = {l.split()[0] for l in Path(argv[argv.index("--set") + 1]).read_text(encoding="utf-8").splitlines() if l.strip() and not l.startswith("#")}
        cases = [c for c in cases if c.id in keep]
    rows = []
    for c in cases:
        culprit = c.truth.get("culprit")
        names = [culprit] + list(c.truth.get("also") or []) if culprit else []
        top = first_cpu(c)
        rows.append({"id": c.id, "culprit": culprit, "first_cpu": top, "top1": bool(culprit and top and any(same(top, n) for n in names))})
    cul = [r for r in rows if r["culprit"]]
    healthy = [r for r in rows if not r["culprit"]]
    print(f"{len(rows)} cases: culprit first {sum(r['top1'] for r in cul)}/{len(cul)}, healthy runs where a program is named {sum(1 for r in healthy if r['first_cpu'])}/{len(healthy)}")
    if "--json" in argv:
        Path(argv[argv.index("--json") + 1]).write_text(json.dumps(rows, indent=2, ensure_ascii=False), encoding="utf-8")
    return 0


if __name__ == "__main__":
    sys.exit(main())
