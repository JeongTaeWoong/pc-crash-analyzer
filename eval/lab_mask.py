"""Remove the lab's stand-in for a person from a raw dump, before a method that reads the raw record (2026-12-05, rule m1).

Why: some lab scenarios are driven by a script that does what a person would do - open browser tabs, unpack many files,
type into an editor (lab/vm/guest-case.ps1: spec.driver = a script under C:\\lab\\case\\drivers). The kernel trace records
that script's PowerShell process with its command line, which names the scenario ("web-browser.ps1 -Mode tab-cpu",
"docs-unpack.ps1 -Count 30000"). The guest's user is called lab, so the collector's privacy rule writes the folder as
C:\\%USERNAME%\\case\\drivers. Found 2026-12-04 night: in 83 of 274 development dumps and 6 of 105 test dumps; a model that
reads the raw record named that script as the culprit (development P3r twice; test A2 and A2c once each). The collector
summary (A3 / A4) has no command lines and is not touched by this.

Rule m1 (fixed on development dumps before any re-run):
  - a lab process = a process whose start command line runs a file from <user>\\case\\drivers\\ (the start event is in the
    dump). Identified by pid + process name, so a later process that reuses the pid is not touched.
  - removed: the lab process's own events (start, stop, DLL loads, anything else carrying its pid and name), its rows in the
    process samples (processes, modules) and in the CPU lists (resources.topCpu), and its rows in the snapshot's lists.
  - kept: everything the script caused - the browser it opened, the files it made, the load it put on the disk. A person
    doing the same by hand leaves the same marks. A child's ppid still names the removed pid, as recorded.
  - the number of removed rows is returned, so a run can say what was hidden.
Development and test dumps are treated alike; the test-set numbers already reported (A2, A2c on 2026-12-04) stay as they were.
"""
from __future__ import annotations

import copy

MASK_VERSION = "m1-2026-12-05"
DRIVERS = "\\case\\drivers\\"


def _norm(s) -> str:
    s = str(s or "").strip().lower()
    return s[:-4] if s.endswith(".exe") else s


def lab_processes(events: dict) -> set[tuple[int, str]]:
    """(pid, name) of the processes the lab started to act for a person."""
    out = set()
    for e in events.get("events") or []:
        p = e.get("payload")
        if isinstance(p, dict) and p.get("ev") == "processStart" and DRIVERS in str(p.get("cmd") or "").lower().replace("/", "\\"):
            out.add((p.get("pid"), _norm(p.get("name"))))
    return out


def _is_lab(row: dict, lab: set[tuple[int, str]]) -> bool:
    pid = row.get("pid", row.get("Pid"))
    if pid is None:
        return False
    for k in ("name", "proc", "Name"):
        if isinstance(row.get(k), str) and (pid, _norm(row[k])) in lab:
            return True
    return False


def _strip_lists(x, lab, counter):
    if isinstance(x, list):
        kept = []
        for i in x:
            if isinstance(i, dict) and _is_lab(i, lab):
                counter[0] += 1
                continue
            kept.append(_strip_lists(i, lab, counter))
        return kept
    if isinstance(x, dict):
        return {k: _strip_lists(v, lab, counter) for k, v in x.items()}
    return x


def mask(events: dict, snapshot: dict) -> tuple[dict, dict, dict]:
    """(events, snapshot, report) with the lab's stand-in processes removed. The inputs are not changed."""
    lab = lab_processes(events)
    if not lab:
        return events, snapshot, {"version": MASK_VERSION, "processes": [], "events_removed": 0, "rows_removed": 0}
    ev_out = {k: v for k, v in events.items() if k != "events"}
    kept, gone_events, rows = [], 0, [0]
    for e in events.get("events") or []:
        p = e.get("payload")
        if isinstance(p, dict) and _is_lab(p, lab):
            gone_events += 1
            continue
        if isinstance(p, dict) and e.get("source") in ("processes", "resources"):
            e = copy.copy(e)
            e["payload"] = _strip_lists(p, lab, rows)
        kept.append(e)
    ev_out["events"] = kept
    if isinstance(ev_out.get("count"), int):
        ev_out["count"] = len(kept)
    sn_out = _strip_lists(snapshot, lab, rows)
    return ev_out, sn_out, {"version": MASK_VERSION, "processes": sorted(f"{n} (pid {p})" for p, n in lab), "events_removed": gone_events, "rows_removed": rows[0]}
