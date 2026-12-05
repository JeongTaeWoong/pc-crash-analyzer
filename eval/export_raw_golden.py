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
# 2026-12-05: a second development dump for the raw-reading tools - a browser tab that hung (hung windows, browser processes,
# the lab's driver script in a command line: the product reads dumps as written; masking it is the harness's job, eval/lab_mask.py)
DEV_DUMPS = [DEV_DUMP, Path(r"F:\pca-vm\cases\dev1-web-edge-tab-hang\20261203-234308\dumps\20261203-234714-manual")]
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

    # 2026-12-05, for the raw-reading tools (eval/agent_raw.py -> RawTools.cs): times on a rounding edge (@-1.25 -> "-1.2", @0.75 ->
    # "0.8" in Python's half-even), a pid written as a float, names with and without .exe, a hung window, CPU lists, a character
    # outside the BMP (lengths are counted in code points), nested lists in the snapshot, an event without a pid
    ag = {"markTime": MARK, "from": t(-300), "to": t(30), "count": 0, "events": [
        {"t": t(-120), "source": "etw-kernel", "payload": {"ev": "processStart", "pid": 300, "ppid": 4, "name": "Worker.EXE", "cmd": "\"C:\\Tools\\Worker.EXE\" --job 7 🚀"}},
        {"t": t(-119.95), "source": "etw-kernel", "payload": {"ev": "imageLoad", "pid": 300, "proc": "Worker", "path": "C:\\Tools\\Worker.EXE"}},
        {"t": t(-60), "source": "processes", "payload": {"count": 2, "fgPid": 300, "processes": [proc(300, "Worker", 50.0), proc(4, "System", 0.1)], "modules": [{"pid": 300, "name": "Worker", "mods": ["C:\\Tools\\plug.dll"]}]}},
        {"t": t(-59), "source": "resources", "payload": {"cpuTotalPct": 97.5, "topCpu": [{"Pid": 300, "Name": "worker", "Cpu": 88.25, "PrivMB": 50.0}, {"Pid": 4, "Name": "system", "Cpu": 1.0}]}},
        {"t": t(-1.25), "source": "hung-windows", "payload": {"ev": "hung", "pid": 300.0, "name": "Worker", "title": "작업 — 응답 없음", "hung_sec": 5}},
        {"t": t(0.75), "source": "eventlog", "payload": {"log": "Application", "id": 1002, "provider": "Application Hang", "subject": "Worker.exe", "message": "멈춤 😴"}},
        {"t": t(0.05), "source": "eventlog", "payload": {"log": "System", "id": 7, "provider": None}},
        # r2 (2026-12-05): live-dump reports - an old dump file (stale), a fresh one, one the collector already marked, a date that
        # is not a date, lower case and no recordId (the fields go last; the time comes from "t"), exactly 24 h and 100 ns past it
        {"t": t(-200), "source": "eventlog", "payload": {"log": "Application", "id": 1001, "provider": "Windows Error Reporting", "subject": "LiveKernelEvent 0x193", "werEventType": "LiveKernelEvent", "recordId": 11, "eventTime": "2026-12-04T09:56:39.1234567+09:00", "message": "P1: 193 첨부 파일: \\\\?\\C:\\WINDOWS\\LiveKernelReports\\WATCHDOG\\WATCHDOG-20261112-0356.dmp \\\\?\\C:\\WINDOWS\\LiveKernelReports\\WATCHDOG-20261112-0356.dmp"}},
        {"t": t(-190), "source": "eventlog", "payload": {"log": "Application", "id": 1001, "provider": "Windows Error Reporting", "subject": "LiveKernelEvent 0x141", "werEventType": "LiveKernelEvent", "recordId": 12, "eventTime": "2026-12-04T09:56:49+09:00", "message": "C:\\WINDOWS\\LiveKernelReports\\WATCHDOG\\WATCHDOG-20261204-0901.dmp"}},
        {"t": t(-180), "source": "eventlog", "payload": {"log": "Application", "id": 1001, "subject": "LiveKernelEvent 0x193", "werEventType": "LiveKernelEvent", "waitingOnProcess": None, "reportFileAt": "2026-11-12T03:47:00", "staleReport": True, "recordId": 13, "eventTime": "2026-12-04T09:57:00+09:00", "message": "WATCHDOG-20261112-0347.dmp"}},
        {"t": t(-170), "source": "eventlog", "payload": {"log": "Application", "id": 1001, "subject": "LiveKernelEvent 0x144", "werEventType": "LiveKernelEventX", "recordId": 14, "eventTime": "2026-12-04T09:57:10+09:00", "message": "LiveKernelReports\\USB-20261131-0100.dmp"}},
        {"t": t(-160), "source": "eventlog", "payload": {"subject": "livekernelevent 0x193", "werEventType": "livekernelevent", "message": "c:\\windows\\livekernelreports\\watchdog\\watchdog-20261201-1000.dmp"}},
        {"t": t(-150), "source": "eventlog", "payload": {"werEventType": "LiveKernelEvent", "recordId": 16, "eventTime": "2026-12-04T10:00:00+09:00", "message": "LiveKernelReports\\WATCHDOG-20261203-1000.dmp"}},
        {"t": t(-149), "source": "eventlog", "payload": {"werEventType": "LiveKernelEvent", "recordId": 17, "eventTime": "2026-12-04T10:00:00.0000001+09:00", "message": "LiveKernelReports\\WATCHDOG-20261203-1000.dmp"}},
        {"t": t(-148), "source": "eventlog", "payload": {"werEventType": "AppHangB1", "subject": "Worker.exe", "recordId": 18, "message": "LiveKernelReports\\WATCHDOG-20261101-1000.dmp"}},
        {"t": t(1.5), "source": "etw-kernel", "payload": {"ev": "processStop", "pid": 300, "name": "Worker.EXE", "exit": -1}},
        {"t": t(2), "source": "sensors", "payload": {"sensors": []}},
    ]}
    ag["count"] = len(ag["events"])
    ag_sn = {"capturedAt": t(0.1), "fgPidAtMark": 300, "processes": {"total": 2, "withNonSystemModules": [{"pid": 300, "name": "Worker", "modules": ["C:\\Tools\\plug.dll"]},
                                                                                                         {"pid": 4, "name": "System", "modules": []}]},
             "nested": [[1, 2], {"a": [{"name": "worker", "v": 1}, {"name": "other", "v": 2}]}], "emoji": "🚀"}
    cases["synthetic-agent"] = (ag, ag_sn)
    return cases


# the raw-reading tools (eval/agent_raw.py): one fixed list of calls per case, run on ONE Raw object in order so that the result
# numbers [raw1], [raw2] ... are checked too. {top} = the busiest process name of the case, {pid} = one of its pids.
AGENT_CALLS = [
    ("raw_index", {}),
    ("raw_events", {"source": "eventlog"}),
    ("raw_events", {"ev": "imageLoad"}),
    ("raw_events", {"ev": "processStart", "from_sec": -60}),
    ("raw_events", {"source": "etw-kernel", "ev": "processStop", "from_sec": -120.5, "to_sec": 2.25}),
    ("raw_events", {"contains": "DLL", "to_sec": -100}),
    ("raw_events", {"source": "processes"}),
    ("raw_events", {"source": "resources", "process": "{top}"}),
    ("raw_events", {"process": "nosuchprocess"}),
    ("raw_events", {"source": "hung-windows"}),
    ("raw_events", {"pid": "{pid}"}),
    ("raw_events", {"from_sec": "-10", "to_sec": 0.25}),
    ("raw_process", {"process": "{top}"}),
    ("raw_process", {"pid": "{pid}", "from_sec": -30, "to_sec": 10}),
    ("raw_process", {}),
    ("raw_process", {"process": "{top}x"}),
    ("raw_snapshot", {"section": "processes"}),
    ("raw_snapshot", {"section": "processes", "process": "{top}"}),
    ("raw_snapshot", {"section": "nosuch"}),
    ("raw_snapshot", {"section": "{first_section}"}),
    ("raw_snapshot", {"section": "nested", "process": "worker"}),
    ("no_such_tool", {}),
]


def agent_calls(dump_dir: Path) -> list[dict]:
    import agent_raw
    raw = agent_raw.Raw(dump_dir)
    loads = {}
    for e in raw.events:
        p = e.get("payload")
        if isinstance(p, dict) and isinstance(p.get("pid"), int) and agent_raw._names(p):
            k = agent_raw._names(p)[0]
            loads.setdefault(k, [0, p["pid"]])[0] += 1
    top, (_, pid) = max(loads.items(), key=lambda kv: kv[1][0]) if loads else ("app", (0, 1))
    first_section = next(iter(raw.sn), "")
    out = []
    for name, args in AGENT_CALLS:
        a = {k: (v.replace("{top}", top).replace("{pid}", str(pid)).replace("{first_section}", first_section) if isinstance(v, str) else v) for k, v in args.items()}
        if a.get("pid") == str(pid) and name == "raw_process":
            a["pid"] = pid                                   # one call with an int pid, one (raw_events) with the pid as a string
        out.append({"tool": name, "input": a, "output": agent_raw.run_tool(raw, name, a)})
    return out


def main() -> int:
    if OUT.exists():
        shutil.rmtree(OUT)
    OUT.mkdir(parents=True)
    cases = synthetic()
    dev_dirs = {}
    for dump in DEV_DUMPS:
        key = "dev-" + dump.parent.parent.parent.name.replace("+", "_") + "__" + dump.name
        dev_dirs[key] = dump
        cases[key] = (json.loads((dump / "events.json").read_text(encoding="utf-8-sig")), json.loads((dump / "snapshot.json").read_text(encoding="utf-8-sig")))
    for name, (ev, sn) in cases.items():
        d = OUT / name
        d.mkdir()
        if name in dev_dirs:                           # the dump's own files, as written by the collector
            shutil.copyfile(dev_dirs[name] / "events.json", d / "events.json")
            shutil.copyfile(dev_dirs[name] / "snapshot.json", d / "snapshot.json")
        else:
            (d / "events.json").write_text(json.dumps(ev, ensure_ascii=False, indent=1), encoding="utf-8")
            (d / "snapshot.json").write_text(json.dumps(sn, ensure_ascii=False, indent=1), encoding="utf-8")
        # compact what a reader of the files gets (the C# test reads these files)
        ev, sn = (json.loads((d / f).read_text(encoding="utf-8-sig")) for f in ("events.json", "snapshot.json"))
        c = rc.compact(ev, sn)
        (d / "compact.txt").write_text(rc.text(c), encoding="utf-8", newline="")
        print(f"{name}: compact {len(rc.text(c)):,} chars, round trip {'OK' if rc.check(ev, sn, c) else 'not exact (expected only for the python-equality case)'}")
        if name != "synthetic-python-equality":       # its round trip is not exact by design; the tools are checked on the others
            calls = agent_calls(d)
            (d / "agent-calls.json").write_text(json.dumps(calls, ensure_ascii=False, indent=1), encoding="utf-8", newline="")
            print(f"   agent calls: {len(calls)}, output {sum(len(c['output']) for c in calls):,} chars")
    (OUT / "a2c-guide.txt").write_text(A2C_GUIDE, encoding="utf-8", newline="")
    return 0


if __name__ == "__main__":
    sys.exit(main())
