"""Reference files for the product's port of eval/raw_compact.py (ui/wpf/CrashAnalyzer.Ai/RawCompact.cs): for each case the input
(events.json, snapshot.json) and the compact text this tool writes. The C# tests require the same text, byte for byte.

    eval\\.venv\\Scripts\\python.exe eval\\export_raw_golden.py

Cases: one development dump (lab VM - no participant data) and hand-made ones for what that dump does not exercise: processes
that go away or change order, a field that disappears, strings that look like our markers, escapes, numbers of every kind, and
Python's equality (1 == 1.0, True == 1) inside a sample delta. Also the reading guide of method A2c (eval/cases.py A2C_GUIDE).
"""
from __future__ import annotations

import json
import shutil
import sys
from pathlib import Path

HERE = Path(__file__).parent
sys.path.insert(0, str(HERE))
import raw_compact as rc  # noqa: E402
from cases import A2C_GUIDE  # noqa: E402

OUT = HERE.parent / "ui" / "wpf" / "CrashAnalyzer.Ai.Tests" / "golden-raw"
DEV_DUMP = Path(r"F:\pca-vm\cases\design1-real-blender-bgscene\20261115-185051\dumps\20261115-185403-kernel-live")
MARK = "2026-12-04T10:00:00.1234567+09:00"


def t(sec: float) -> str:
    """an ISO time 'sec' seconds from MARK, written the way the collector writes it (trailing zeros of the fraction dropped)"""
    base = rc._ticks(MARK)[0] + round(sec * 10_000_000)
    return rc._iso(base, "+09:00")


def proc(pid, name, ws, **extra):
    return {"pid": pid, "name": name, "wsMB": ws, "privMB": 1.5, "handles": 10, "win": False, **extra}


def synthetic() -> dict[str, tuple[dict, dict]]:
    loads = [{"t": t(-200 + i * 0.37), "source": "etw-kernel", "payload": {"ev": "imageLoad", "pid": 100 + i % 2, "proc": "app" if i % 2 else "svc",
              "path": f"C:\\Program Files\\Some App\\bin\\lib{i}.dll"}} for i in range(24)]
    samples = [
        {"t": t(-30), "source": "processes", "payload": {"count": 3, "strategy": "full", "processes": [proc(4, "System", 0.1), proc(100, "svc", 20), proc(101, "app", 30, title="a \"quoted\" title")],
                                                        "modules": [{"pid": 101, "name": "app", "mods": ["C:\\Program Files\\Some App\\bin\\lib1.dll", "C:\\Windows\\System32\\ntdll.dll"]}]}},
        {"t": t(-20), "source": "processes", "payload": {"count": 3, "strategy": "full", "processes": [proc(4, "System", 0.1), proc(101, "app", 31), proc(102, "new.exe", 5)],
                                                        "modules": [{"pid": 101, "name": "app", "mods": ["C:\\Program Files\\Some App\\bin\\lib1.dll", "C:\\Windows\\System32\\ntdll.dll"]}]}},
        {"t": t(-10), "source": "processes", "payload": {"count": 3, "strategy": "full", "processes": [proc(102, "new.exe", 5), proc(4, "System", 0.1), proc(101, "app", 31)],
                                                        "modules": []}},
        {"t": t(0), "source": "processes", "payload": {"count": 4, "strategy": "full", "processes": [proc(102, "new.exe", 6), proc(4, "System", 0.1), proc(101, "app", 32, win=True)]}},
    ]
    other = [
        {"t": t(-250), "source": "eventlog", "payload": {"id": 1000, "provider": "Application Error", "msg": "줄 바꿈\n탭\t제어\u0001 역슬래시 \\ 끝", "big": 123456789012345678901234567890}},
        {"t": t(-249.5), "source": "resources", "payload": {"cpu": 12.5, "tiny": 1e-05, "whole": 100.0, "neg": -0.5, "exp": 1.5e300, "flag": True, "none": None, "list": [1, 2.0, "x"]}},
        {"t": t(-249), "source": "etw-kernel", "payload": {"ev": "processStart", "pid": 102, "ppid": 4, "name": "new.exe", "cmd": "\"C:\\Program Files\\Some App\\bin\\new.exe\" --flag"}},
        {"t": "not a time", "source": "sensors", "payload": [1, 2, 3]},
        {"t": t(-248), "source": "sensors", "payload": {"temps": []}, "extra": "a field next to the payload"},
    ]
    events = {"markTime": MARK, "from": t(-300), "to": t(30), "count": 0, "events": sorted(other + loads + samples, key=lambda e: e["t"])}
    events["count"] = len(events["events"])
    snapshot = {"processes": [proc(4, "System", 0.1), proc(101, "app", 32)], "rollup24h": {"crashes": 0}, "note": "C:\\Users\\%USERPROFILE%\\x.txt"}
    cases = {"synthetic-all-steps": (events, snapshot)}

    # Python's equality inside a sample delta: 5 == 5.0 and True == 1 count as unchanged (the decode then gives the earlier value -
    # the compact TEXT must still match; the round trip of this case is not exact and the C# test does not ask for it)
    eq = {"markTime": MARK, "from": t(-300), "to": t(30), "count": 2, "events": [
        {"t": t(-20), "source": "processes", "payload": {"processes": [proc(1, "a", 5, win=1)]}},
        {"t": t(-10), "source": "processes", "payload": {"processes": [proc(1, "a", 5.0, win=True)]}}]}
    cases["synthetic-python-equality"] = (eq, {"processes": []})

    # strings that look like our markers: times and folders must then stay as written
    mk = {"markTime": MARK, "from": t(-300), "to": t(30), "count": 3, "events": [
        {"t": t(-5), "source": "eventlog", "payload": {"msg": "@12.5"}},
        {"t": t(-4), "source": "eventlog", "payload": {"msg": "$1\\looks like a folder key", "path": "C:\\Windows\\System32\\drivers\\a.sys"}},
        {"t": t(-3), "source": "eventlog", "payload": {"path": "C:\\Windows\\System32\\drivers\\b.sys", "path2": "C:\\Windows\\System32\\drivers\\c.sys"}}]}
    cases["synthetic-markers"] = (mk, {"processes": []})
    return cases


def main() -> int:
    if OUT.exists():
        shutil.rmtree(OUT)
    OUT.mkdir(parents=True)
    cases = synthetic()
    cases["dev-" + DEV_DUMP.parent.parent.parent.name + "__" + DEV_DUMP.name] = (
        json.loads((DEV_DUMP / "events.json").read_text(encoding="utf-8-sig")), json.loads((DEV_DUMP / "snapshot.json").read_text(encoding="utf-8-sig")))
    for name, (ev, sn) in cases.items():
        d = OUT / name
        d.mkdir()
        if name.startswith("dev-"):                    # the dump's own files, as written by the collector
            shutil.copyfile(DEV_DUMP / "events.json", d / "events.json")
            shutil.copyfile(DEV_DUMP / "snapshot.json", d / "snapshot.json")
        else:
            (d / "events.json").write_text(json.dumps(ev, ensure_ascii=False, indent=1), encoding="utf-8")
            (d / "snapshot.json").write_text(json.dumps(sn, ensure_ascii=False, indent=1), encoding="utf-8")
        # compact what a reader of the files gets (the C# test reads these files)
        ev, sn = (json.loads((d / f).read_text(encoding="utf-8-sig")) for f in ("events.json", "snapshot.json"))
        c = rc.compact(ev, sn)
        (d / "compact.txt").write_text(rc.text(c), encoding="utf-8", newline="")
        print(f"{name}: compact {len(rc.text(c)):,} chars, round trip {'OK' if rc.check(ev, sn, c) else 'not exact (expected only for the python-equality case)'}")
    (OUT / "a2c-guide.txt").write_text(A2C_GUIDE, encoding="utf-8", newline="")
    return 0


if __name__ == "__main__":
    sys.exit(main())
