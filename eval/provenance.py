"""What code made a run: written into every run's config.json next to the prompt and bundle versions.

Why (2026-12-09 review, docs/review-2026-12-09.md 4.2): run configs named the prompt and the bundle but not the commit, whether
the working tree had changes, or which engine binary A4 called - so "the code that ran = the committed code" could not be
shown (P3 r2 started 14 seconds before its commit). Nothing here is sent anywhere; a value that cannot be read is written
as {"status": "unavailable", "reason": ...}.
"""
from __future__ import annotations

import hashlib
import subprocess
from pathlib import Path

REPO = Path(__file__).resolve().parent.parent
ENGINE = REPO / "engine" / "build" / "Release" / "crash_engine.exe"
MEASURED = ["eval", "engine/src", "engine/data", "collector", "ui/wpf/CrashAnalyzer.Ai"]


def _git(*args: str) -> str:
    # rstrip only: a porcelain line starts with a space (" M path") and strip() would cut the first one
    return subprocess.run(["git", "-c", "safe.directory=*", *args], cwd=REPO, capture_output=True, text=True, timeout=20, check=True).stdout.rstrip()


def sha256(path: Path) -> str | dict:
    try:
        return hashlib.sha256(path.read_bytes()).hexdigest()
    except OSError as e:
        return {"status": "unavailable", "reason": str(e)}


def provenance() -> dict:
    out: dict = {}
    try:
        out["git_commit"] = _git("rev-parse", "HEAD").strip()
        changed = [l[3:] for l in _git("status", "--porcelain", "--", *MEASURED).splitlines()]
        out["git_dirty"] = changed[:50]
    except (OSError, subprocess.SubprocessError) as e:
        out["git_commit"] = {"status": "unavailable", "reason": str(e)}
    out["engine_sha256"] = sha256(ENGINE)
    out["grade_sha256"] = sha256(REPO / "eval" / "grade.py")
    return out


if __name__ == "__main__":
    import json
    print(json.dumps(provenance(), indent=2))
