"""Writes F:\\pca-build\\patches\\work-20261204.patch : the product folders (collector, engine, AI library) as they
were before 02:00 on 12/4 (= the build worktree F:\\pca-build\\product, never touched that night) -> the repository now.
One patch for both directions:
    repository  : git apply -R <patch>     back to the state before 02:00
    build tree  : git apply <patch>        take the night's work into the next bundle
Also writes work-20261204.files.txt (what is in the patch + the folders that are not part of the product bundle).
Reads both trees, writes only the two files under F:\\pca-build\\patches. Run from anywhere."""
import os, subprocess, sys

REPO = r"F:\2026CAU\Capstone2\pc-crash-analyzer"
BUILD = r"F:\pca-build\product"
OUT = r"F:\pca-build\patches"
DIRS = ["collector/BlackBox", "collector/BlackBox.Tests", "engine/src", "engine/include", "engine/data", "engine/tests",
        "ui/wpf/CrashAnalyzer.Ai", "ui/wpf/CrashAnalyzer.Ai.Tests", "ui/wpf/CrashAnalyzer.Ai.Cli",
        # 2026-12-04 08h decisions: the executor and the test program are now parts of the product package
        "executor/CeExec", "executor/CeExec.Tests", "collector/experiments/FaultLab"]
SKIP = {"bin", "obj", "dumps", "dumps_archive", "__pycache__", ".vs", "logs", "build"}


def files(root, d):
    out = {}
    base = os.path.join(root, d.replace("/", os.sep))
    for dp, dn, fn in os.walk(base):
        dn[:] = [x for x in dn if x not in SKIP]
        for f in fn:
            full = os.path.join(dp, f)
            out[os.path.relpath(full, root).replace(os.sep, "/")] = full
    return out


def same(a, b):
    x, y = open(a, "rb").read(), open(b, "rb").read()
    return x == y or x.replace(b"\r\n", b"\n") == y.replace(b"\r\n", b"\n")


changed, new, gone = [], [], []
for d in DIRS:
    r, b = files(REPO, d), files(BUILD, d)
    for rel in sorted(set(r) | set(b)):
        if rel in r and rel in b:
            if not same(r[rel], b[rel]):
                changed.append(rel)
        elif rel in r:
            new.append(rel)
        else:
            gone.append(rel)

# git diff --no-index from F:\ so both sides are relative paths, then both prefixes are cut to make one repo-relative patch
cwd = "F:\\"
rp = os.path.relpath(REPO, cwd).replace(os.sep, "/") + "/"
bp = os.path.relpath(BUILD, cwd).replace(os.sep, "/") + "/"
chunks = []
for rel in changed:
    p = subprocess.run(["git", "-c", "core.autocrlf=false", "-c", "core.safecrlf=false", "diff", "--no-index", "--no-color", "--binary", "--", bp + rel, rp + rel],
                       cwd=cwd, capture_output=True)
    assert p.returncode in (0, 1), p.stderr.decode("utf-8", "replace")
    chunks.append(p.stdout)
for rel in new:
    p = subprocess.run(["git", "-c", "core.autocrlf=false", "-c", "core.safecrlf=false", "diff", "--no-index", "--no-color", "--binary", "--", "/dev/null", rp + rel],
                       cwd=cwd, capture_output=True)
    assert p.returncode in (0, 1), p.stderr.decode("utf-8", "replace")
    chunks.append(p.stdout)
patch = b"".join(chunks).replace(("a/" + bp).encode(), b"a/").replace(("b/" + rp).encode(), b"b/").replace(("a/" + rp).encode(), b"a/")
os.makedirs(OUT, exist_ok=True)
open(os.path.join(OUT, "work-20261204.patch"), "wb").write(patch)

lines = ["# 12/4 02시~낮의 변경 - 제품 묶음에 들어가는 폴더(수집기, 엔진, AI 라이브러리, 실행기, 시험 프로그램)",
         "# 기준: 빌드용 작업 트리 F:\\pca-build\\product (12/4 02시 전까지 저장소의 이 폴더들과 글자까지 같았고 그날 밤 건드리지 않았다)",
         "# 패치: F:\\pca-build\\patches\\work-20261204.patch",
         "#   저장소에서 되돌리기: git apply -R <패치>      빌드용 작업 트리에 넣기: git apply <패치>",
         "", f"## 고친 파일 ({len(changed)})"] + changed + ["", f"## 새 파일 ({len(new)}) - 패치에 들어 있다(되돌리면 지워진다)"] + new
if gone:
    lines += ["", f"## 빌드용 작업 트리에만 있는 파일 ({len(gone)}) - 패치에 없다"] + gone
lines += ["", "## 제품 묶음에 들어가지 않는 것 - 패치에 없다(되돌리려면 git 으로 파일마다)",
          "collector/experiments/WaitChainSpike/   스파이크(새 폴더)",
          "eval/cases.py  eval/engine_rank.py  eval/review_cases.py  eval/export_prompt.py  eval/agent_observe.py(새 파일)",
          "lab/vm/guest-case.ps1  lab/vm/case.ps1  lab/vm/payload.ps1  lab/vm/scenarios.json  lab/vm/plans/wait-1~5.json(새 파일)",
          "engine/docs/*.md  engine/.gitignore  collector/NOTES.md  lab/README.md  executor/README.md  docs/*.md"]
open(os.path.join(OUT, "work-20261204.files.txt"), "w", encoding="utf-8", newline="\r\n").write("\n".join(lines) + "\n")
print("changed", len(changed), "new", len(new), "only in build", len(gone), "| patch bytes", len(patch))
for rel in gone:
    print("  only in build:", rel)
