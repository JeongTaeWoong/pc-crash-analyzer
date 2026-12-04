"""F:\\pca-build\\patches\\ui-20261204.patch: what Claude changed on 12/4 in the build worktree's UI and packaging files - the
teammate's branch (origin/feat/ui-executor-apikey @ 92e5c89) is the base. For review by the teammate; apply with git apply
(line endings are normalized to LF in the patch: use `git apply --ignore-whitespace` if the target has CRLF).
Before-state: the commit 92e5c89, plus for tools/package-demo.ps1 the local change that was already there (build-tree-before-20261204.diff).
Reads only; writes the patch. Temporary copies live under F:\\pca-build\\patches\\_ui_tmp and are removed."""
import os, shutil, subprocess

BT = r"F:\pca-build\product"
OUT = r"F:\pca-build\patches"
TMP = os.path.join(OUT, "_ui_tmp")
FILES = ["ui/wpf/CrashAnalyzer.UI/AiWindow.xaml.cs", "ui/wpf/CrashAnalyzer.UI/MainWindow.xaml", "ui/wpf/CrashAnalyzer.UI/MainWindow.xaml.cs",
         "ui/wpf/CrashAnalyzer.UI/Services/RepoPaths.cs", "ui/wpf/CrashAnalyzer.UI/Services/DemoFaults.cs",
         "ui/wpf/CrashAnalyzer.UI/TraceFixWindow.xaml", "ui/wpf/CrashAnalyzer.UI/TraceFixWindow.xaml.cs",
         "ui/wpf/CrashAnalyzer.Ai.Cli/Program.cs", "tools/package-demo.ps1"]
git = ["git", "-c", "safe.directory=*", "-c", "core.autocrlf=false"]


def lf(b: bytes) -> bytes:
    if b.startswith(b"\xef\xbb\xbf"):
        b = b[3:]
    return b.replace(b"\r\n", b"\n")


if os.path.exists(TMP):
    shutil.rmtree(TMP)
a_root, b_root = os.path.join(TMP, "a"), os.path.join(TMP, "b")
for rel in FILES:
    p = subprocess.run(git + ["-C", BT, "show", "HEAD:" + rel], capture_output=True)
    if p.returncode == 0:
        f = os.path.join(a_root, rel.replace("/", os.sep))
        os.makedirs(os.path.dirname(f), exist_ok=True)
        open(f, "wb").write(lf(p.stdout))
    cur = os.path.join(BT, rel.replace("/", os.sep))
    f = os.path.join(b_root, rel.replace("/", os.sep))
    os.makedirs(os.path.dirname(f), exist_ok=True)
    open(f, "wb").write(lf(open(cur, "rb").read()))
# the local change to package-demo.ps1 that predates 12/4
subprocess.run(git + ["init", "-q", a_root], check=True)
r = subprocess.run(git + ["-C", a_root, "apply", "--ignore-whitespace", "--include=tools/package-demo.ps1", os.path.join(OUT, "build-tree-before-20261204.diff")], capture_output=True)
assert r.returncode == 0, r.stderr.decode("utf-8", "replace")
shutil.rmtree(os.path.join(a_root, ".git"), ignore_errors=True)
f = os.path.join(a_root, "tools", "package-demo.ps1")
data = lf(open(f, "rb").read())          # read first: open(f, "wb") would empty the file before the read
open(f, "wb").write(data)

chunks = []
for rel in FILES:
    a = "_ui_tmp/a/" + rel
    b = "_ui_tmp/b/" + rel
    p = subprocess.run(git + ["diff", "--no-index", "--no-color", "--", a if os.path.exists(os.path.join(OUT, a)) else "/dev/null", b], cwd=OUT, capture_output=True)
    assert p.returncode in (0, 1), p.stderr.decode("utf-8", "replace")
    chunks.append(p.stdout.replace(b"a/_ui_tmp/a/", b"a/").replace(b"b/_ui_tmp/b/", b"b/").replace(b"a/_ui_tmp/b/", b"a/"))
patch = b"".join(chunks)
open(os.path.join(OUT, "ui-20261204.patch"), "wb").write(patch)
shutil.rmtree(TMP)
print("wrote ui-20261204.patch", len(patch), "bytes,", sum(1 for c in chunks if c), "files")
