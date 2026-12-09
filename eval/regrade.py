"""Grade stored answers again with the CURRENT eval/grade.py and keep the result next to the original. No model is involved.

    eval\\.venv\\Scripts\\python.exe eval\\regrade.py eval\\runs\\<run> [eval\\runs\\<run> ...]
    eval\\.venv\\Scripts\\python.exe eval\\regrade.py --phase exp_a        every run whose config says phase exp_a (the test set)

Why (2026-12-09 review, docs/review-2026-12-09.md 3.4): the grader was fixed on 12/5 02:39 (commit 2222339, the note in
norm()) between the two P3 test runs, and the documents report the re-graded P3 number (158/165) - but the re-grading was
never written down, so only the stored 156 could be checked. This script writes it down:
  results.jsonl            untouched (the grade made when the run was made)
  results.regraded.jsonl   the same rows, grade fields from the current grader, plus "regraded": {grader_sha256, changed}
The answer and the answer key are read from the run's own transcripts (eval/runs/<run>/transcripts) - the case folders,
and so the frozen test folder, are not opened. `grounded` is kept from the stored grade (it needs the ids the model was
shown, which the transcript of a single-call run does not keep).
"""
from __future__ import annotations

import hashlib
import json
import sys
from pathlib import Path

sys.path.insert(0, str(Path(__file__).parent))
from grade import grade  # noqa: E402

RUNS = Path(__file__).parent / "runs"
FIELDS = ("top1", "top3", "none_correct", "abstained", "false_accusation", "verdict", "first_kind")


def grader_sha() -> str:
    return hashlib.sha256((Path(__file__).parent / "grade.py").read_bytes()).hexdigest()


def transcript_path(run: Path, row: dict) -> Path:
    return run / "transcripts" / (row["case"].replace("/", "__") + f"__r{row.get('rep', 1)}.json")


def regrade_run(run: Path, sha: str) -> tuple[int, list[dict]]:
    rows = [json.loads(l) for l in (run / "results.jsonl").read_text(encoding="utf-8").splitlines() if l.strip()]
    out, changed = [], []
    for row in rows:
        new = dict(row)
        g0 = row.get("grade") or {}
        tp = transcript_path(run, row)
        if g0.get("status") == "ok" and tp.exists():
            t = json.loads(tp.read_text(encoding="utf-8"))
            g1 = grade(t.get("answer"), t.get("truth") or {}, None, "ok")
            g1["grounded"] = g0.get("grounded")
            g1["cited"] = g0.get("cited", g1["cited"])
            diff = {k: [g0.get(k), g1.get(k)] for k in FIELDS if g0.get(k) != g1.get(k)}
            if diff:
                changed.append({"case": row["case"], "rep": row.get("rep"), "diff": diff})
            new["grade"] = g1
            new["regraded"] = {"grader_sha256": sha, "changed": bool(diff)}
        else:
            new["regraded"] = {"grader_sha256": sha, "changed": False, "note": "not graded again (status not ok or no transcript)"}
        out.append(new)
    (run / "results.regraded.jsonl").write_text("".join(json.dumps(r, ensure_ascii=False) + "\n" for r in out), encoding="utf-8")
    return len(rows), changed


def main() -> int:
    argv = sys.argv[1:]
    if not argv:
        print(__doc__)
        return 2
    if argv[0] == "--phase":
        runs = sorted(p for p in RUNS.iterdir() if (p / "config.json").exists() and (p / "results.jsonl").exists()
                      and json.loads((p / "config.json").read_text(encoding="utf-8")).get("phase") == argv[1])
    else:
        runs = [Path(a) for a in argv]
    sha = grader_sha()
    print(f"grader sha256 {sha[:16]}…  runs {len(runs)}")
    total = 0
    for run in runs:
        n, changed = regrade_run(run, sha)
        total += len(changed)
        print(f"{run.name:45s} rows {n:4d}  changed {len(changed)}")
        for c in changed:
            print(f"    {c['case']} r{c['rep']}: " + ", ".join(f"{k} {a}->{b}" for k, (a, b) in c["diff"].items()))
    print(f"changed answers in all: {total}")
    return 0


if __name__ == "__main__":
    sys.exit(main())
