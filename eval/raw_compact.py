"""Lossless compaction of a raw dump (events.json + snapshot.json) - the input of method A2 - so that it fits a model's
input window. Explored 2026-12-04 after the test run: 65 of the 66 test-set raw dumps are over 100K tokens and 6 are over the
1M-token window of the models we use (the owner: "입력 토큰 초과는 프로그램 내에서 압축이 필요해보임. 방안모색").

Nothing is summarised, dropped or judged - that is what the collector's summary (A3) and the engine do. Only the way the same
data is written changes, and decode() rebuilds it (check() runs on every dump this tool touches):
  1. tables   a list of objects is written as its keys once + one array per row ("~-" = the row has no such key)
  2. times    ISO times become seconds from the mark ("@-35.2018" = 35.2 s before the mark), exact to 100 ns
  3. folders  a folder that starts 3 or more paths is written once in a dictionary ("$3\\libpango-1.0-0.dll")
  4. samples  a process sample keeps only what changed since the previous sample: rows that did not change are not
              repeated, a changed row keeps its pid and the changed fields ("~x" = the field went away)
  5. groups   events are grouped by source and event name; every row keeps its time, so decode() restores the order by
              time (rows with the same time keep their order inside a group). check() compares the events sorted by time.
  6. flat     an event's payload fields become the table's columns, and the rows of one process (pid + its name) are
              written under that process once - the DLL loads of the kernel trace are most of a large dump

Measured 2026-12-04: all 278 development dumps decode back to the original (check OK), 3.5-5.4x fewer characters
(median 4.0); tokens (count_tokens, Haiku 5.5) 3.6-4.0x fewer on three of them. On the 66 test dumps (sizes only):
over 1M tokens 6 -> 0, over 100K 66 -> 29, largest 2.44M -> about 0.67M.

    eval\\.venv\\Scripts\\python.exe eval\\raw_compact.py <dump dir> [...]          size and the round-trip check per dump
    eval\\.venv\\Scripts\\python.exe eval\\raw_compact.py --text <dump dir>         print the compacted text

Designed on development dumps (F:\\pca-vm\\cases). On the test set it only measures sizes.
"""
from __future__ import annotations

import json
import re
import sys
from collections import Counter, defaultdict
from datetime import datetime, timedelta
from decimal import Decimal
from pathlib import Path

MISSING = "~-"      # tables: the row has no such key
GONE = "~x"         # samples: the field was there in the previous sample and is not now
ISO = re.compile(r"^(\d{4}-\d\d-\d\dT\d\d:\d\d:\d\d)(\.\d{1,7})?([+-]\d\d:\d\d)$")
SAMPLED = ("processes",)   # sources whose payload is a full sample each time


# ---------------------------------------------------------------- 2. times
def _ticks(s: str):
    m = ISO.match(s) if isinstance(s, str) else None
    if not m:
        return None
    try:
        base = datetime.strptime(m.group(1), "%Y-%m-%dT%H:%M:%S")
    except ValueError:                               # looks like a time but is not one (month 13): leave it as written
        return None
    frac = (m.group(2) or ".")[1:].ljust(7, "0")
    return int((base - datetime(1, 1, 1)).total_seconds()) * 10_000_000 + int(frac), m.group(3)


def _iso(ticks: int, tz: str) -> str:
    sec, rest = divmod(ticks, 10_000_000)
    frac = f"{rest:07d}".rstrip("0")
    return (datetime(1, 1, 1) + timedelta(seconds=sec)).strftime("%Y-%m-%dT%H:%M:%S") + ("." + frac if frac else "") + tz


class Times:
    def __init__(self, mark: str):
        t = _ticks(mark) if isinstance(mark, str) else None
        self.mark, self.tz = t if t else (0, "")

    def enc(self, s: str) -> str:
        t = _ticks(s)
        if t is None or not self.mark or t[1] != self.tz:
            return s
        num = format(Decimal(t[0] - self.mark) / Decimal(10_000_000), "f")
        if "." in num:   # 2026-12-04 evening: before, "-300" lost its zeros too ("-3"), failed the check and stayed an ISO time
            num = num.rstrip("0").rstrip(".")
        out = "@" + num
        return out if self.dec(out) == s else s

    def dec(self, s):
        # no mark = times were left as written (the data had strings like "@12.5" of its own): decode nothing (2026-12-04 evening)
        if self.mark and isinstance(s, str) and len(s) > 1 and s[0] == "@" and re.match(r"^@-?\d+(\.\d+)?$", s):
            return _iso(self.mark + int(Decimal(s[1:]) * 10_000_000), self.tz)
        return s


# ---------------------------------------------------------------- helpers
def _walk_str(x, f):
    if isinstance(x, str):
        return f(x)
    if isinstance(x, dict):
        return {k: _walk_str(v, f) for k, v in x.items()}
    if isinstance(x, list):
        return [_walk_str(v, f) for v in x]
    return x


def _all_str(x, out: list):
    if isinstance(x, str):
        out.append(x)
    elif isinstance(x, dict):
        for v in x.values():
            _all_str(v, out)
    elif isinstance(x, list):
        for v in x:
            _all_str(v, out)


# ---------------------------------------------------------------- 3. folders
def folder_dict(strs: list[str], min_uses: int = 3, min_len: int = 12) -> dict[str, str]:
    c = Counter(s.rsplit("\\", 1)[0] for s in strs if "\\" in s and len(s.rsplit("\\", 1)[0]) >= min_len)
    return {f"${i + 1}": d for i, (d, n) in enumerate(x for x in c.most_common() if x[1] >= min_uses)}


# ---------------------------------------------------------------- 1. tables
def to_tables(x):
    if isinstance(x, dict):
        return {k: to_tables(v) for k, v in x.items()}
    if isinstance(x, list):
        if len(x) >= 3 and all(isinstance(r, dict) for r in x):
            cols: list[str] = []
            for r in x:
                cols += [k for k in r if k not in cols]
            return {"~cols": cols, "~rows": [[to_tables(r.get(k, MISSING)) for k in cols] for r in x]}
        return [to_tables(v) for v in x]
    return x


def from_tables(x):
    if isinstance(x, dict):
        if set(x) == {"~cols", "~rows"}:
            return [{k: from_tables(v) for k, v in zip(x["~cols"], row) if v != MISSING} for row in x["~rows"]]
        return {k: from_tables(v) for k, v in x.items()}
    if isinstance(x, list):
        return [from_tables(v) for v in x]
    return x


# ---------------------------------------------------------------- 4. samples
def _by_pid(rows):
    if isinstance(rows, list) and rows and all(isinstance(r, dict) and "pid" in r for r in rows):
        pids = [r["pid"] for r in rows]
        if len(set(pids)) == len(pids):
            return {r["pid"]: r for r in rows}
    return None


def _expected_order(prev_pids: list, cur: dict) -> list:
    return [p for p in prev_pids if p in cur] + [p for p in cur if p not in prev_pids]


def delta(prev: dict, cur: dict) -> dict:
    out: dict = {"~same": [k for k in cur if k in prev and prev[k] == cur[k]]}
    for k, v in cur.items():
        if k in out["~same"]:
            continue
        a, b = _by_pid(prev.get(k)), _by_pid(v)
        if a is None or b is None:
            out[k] = v
            continue
        changed = []
        for pid, r in b.items():
            if pid in a and r != a[pid]:
                d = {"pid": pid, **{f: val for f, val in r.items() if f not in a[pid] or a[pid][f] != val}}
                d.update({f: GONE for f in a[pid] if f not in r})
                changed.append(d)
        order = [r["pid"] for r in v]
        out[k] = {"~rows": "delta", "~gone": [p for p in a if p not in b], "~changed": changed, "~new": [r for p, r in b.items() if p not in a],
                  "~order": "kept" if order == _expected_order(list(a), b) else order}
    out["~keys"] = list(cur)
    return out


def undelta(prev: dict, d: dict) -> dict:
    out = {}
    for k in d["~keys"]:
        if k in d["~same"]:
            out[k] = prev[k]
            continue
        v = d[k]
        if not (isinstance(v, dict) and v.get("~rows") == "delta"):
            out[k] = v
            continue
        prev_rows = prev[k]
        a = {r["pid"]: dict(r) for r in prev_rows}
        for p in v["~gone"]:
            a.pop(p)
        for c in v["~changed"]:
            r = a[c["pid"]]
            for f, val in c.items():
                if val == GONE:
                    r.pop(f, None)
                else:
                    r[f] = val
        new = {r["pid"]: r for r in v["~new"]}
        cur_pids_set = set(a) | set(new)
        order = v["~order"] if v["~order"] != "kept" else [p for p in [r["pid"] for r in prev_rows] if p in cur_pids_set] + [r["pid"] for r in v["~new"]]
        a.update(new)
        out[k] = [a[p] for p in order]
    return out


# ---------------------------------------------------------------- 6. flat rows, nested under the process (events only)
def _flatten(group: str, rows: list):
    """{"t", "payload": {...}} rows -> one flat row per event; rows of one process under that process when it pays."""
    if group.split(":")[0] in SAMPLED or not all(set(r) == {"t", "payload"} and isinstance(r["payload"], dict) and "t" not in r["payload"] for r in rows):
        return rows
    flat = [{"t": r["t"], **r["payload"]} for r in rows]
    by: list[str] = []
    if len(flat) >= 20 and all("pid" in r for r in flat):
        by = ["pid"]
        for k in ("proc", "name"):
            seen: dict = {}
            if all(k in r for r in flat) and all(seen.setdefault(r["pid"], r[k]) == r[k] for r in flat):
                by.append(k)
        if len({tuple(r[k] for k in by) for r in flat}) * 4 > len(flat):
            by = []                                 # too few rows per process for nesting to pay
    if not by:
        return {"~flat": flat}
    sets: dict[tuple, list] = {}
    for r in flat:
        sets.setdefault(tuple(r[k] for k in by), []).append({k: v for k, v in r.items() if k not in by})
    return {"~flat_by": by, "~sets": [[*key, rs] for key, rs in sets.items()]}


def _unflatten(v) -> list:
    if isinstance(v, dict) and "~flat" in v:
        flat = v["~flat"]
    elif isinstance(v, dict) and "~flat_by" in v:
        by = v["~flat_by"]
        flat = [{**dict(zip(by, s[:len(by)])), **r} for s in v["~sets"] for r in s[len(by)]]
    else:
        return v
    return [{"t": r["t"], "payload": {k: x for k, x in r.items() if k != "t"}} for r in flat]


# ---------------------------------------------------------------- the whole dump
def compact(events: dict, snapshot: dict) -> dict:
    groups: dict[str, list] = defaultdict(list)
    prev: dict[str, dict] = {}
    for e in events["events"]:
        src, p = e.get("source"), e.get("payload")
        name = p["ev"] if isinstance(p, dict) and isinstance(p.get("ev"), str) else ""
        row = {k: v for k, v in e.items() if k != "source"}
        if name:
            row["payload"] = {k: v for k, v in p.items() if k != "ev"}
        if src in SAMPLED and isinstance(p, dict):
            if src in prev:
                row["payload"] = {"~delta": delta(prev[src], p)}
            prev[src] = p
        groups[f"{src}:{name}" if name else str(src)].append(row)
    body = {"events_head": {k: v for k, v in events.items() if k != "events"}, "events": {g: _flatten(g, rows) for g, rows in groups.items()}, "snapshot": snapshot}
    # markers must not already occur in the data, or decode() could not tell them apart. MISSING / GONE are looked for in the
    # dump as written (2026-12-04 evening: the check ran on the transformed body, where a sample delta puts GONE itself)
    original: list[str] = []
    _all_str(events, original)
    _all_str(snapshot, original)
    if any(s in (MISSING, GONE) for s in original):
        raise ValueError(f"the dump contains the string {MISSING!r} or {GONE!r}: not compacted")
    strs: list[str] = []
    _all_str(body, strs)
    mark = events.get("markTime", "")
    if any(re.match(r"^@-?\d+(\.\d+)?$", s) for s in strs):
        mark = ""                                   # times stay as written
    fd = {} if any(re.match(r"^\$\d+\\", s) for s in strs) else folder_dict(strs)
    body = _walk_str(body, Times(mark).enc)
    if fd:
        longest_first = sorted(fd.items(), key=lambda kv: -len(kv[1]))

        def sub(s: str) -> str:
            for key, d in longest_first:
                if s.startswith(d + "\\"):
                    return key + s[len(d):]
            return s
        body = _walk_str(body, sub)
    return {"~mark": mark, "~folders": fd, **to_tables(body)}


def decode(c: dict) -> tuple[dict, dict]:
    body = from_tables({k: v for k, v in c.items() if not k.startswith("~")})
    fd = c["~folders"]
    if fd:
        def unsub(s: str) -> str:
            m = re.match(r"^(\$\d+)\\", s)
            return fd[m.group(1)] + s[len(m.group(1)):] if m and m.group(1) in fd else s
        body = _walk_str(body, unsub)
    body = _walk_str(body, Times(c["~mark"]).dec)
    evs = []
    for g, rows in body["events"].items():
        src, _, name = g.partition(":")
        for row in _unflatten(rows):
            e = {"t": row["t"], "source": src, **{k: v for k, v in row.items() if k != "t"}}
            if name and isinstance(e.get("payload"), dict):
                e["payload"] = {"ev": name, **e["payload"]}
            evs.append(e)
    evs.sort(key=lambda e: _ticks(e["t"])[0] if _ticks(e["t"]) else 0)
    prev: dict[str, dict] = {}
    for e in evs:
        p = e.get("payload")
        if e["source"] in SAMPLED and isinstance(p, dict):
            if "~delta" in p:
                e["payload"] = undelta(prev[e["source"]], p["~delta"])
            prev[e["source"]] = e["payload"]
    return {**body["events_head"], "events": evs}, body["snapshot"]


def text(c: dict) -> str:
    return json.dumps(c, ensure_ascii=False, separators=(",", ":"))


def check(events: dict, snapshot: dict, c: dict) -> bool:
    try:
        ev2, sn2 = decode(json.loads(text(c)))
    except (KeyError, TypeError, ValueError, IndexError):   # a shape decode() does not know (an event without a time): not lossless
        return False
    canon = lambda evs: sorted(json.dumps(e, ensure_ascii=False, sort_keys=True) for e in evs)
    head = lambda ev: {k: v for k, v in ev.items() if k != "events"}
    return sn2 == snapshot and head(ev2) == head(events) and canon(ev2["events"]) == canon(events["events"])


def main() -> int:
    args = sys.argv[1:]
    show = "--text" in args
    for d in map(Path, (a for a in args if a != "--text")):
        ev_t = (d / "events.json").read_text(encoding="utf-8-sig")
        sn_t = (d / "snapshot.json").read_text(encoding="utf-8-sig")
        ev, sn = json.loads(ev_t), json.loads(sn_t)
        c = compact(ev, sn)
        t = text(c)
        if show:
            print(t)
            continue
        raw = len(ev_t) + len(sn_t)
        print(f"{d.parent.parent.name}/{d.parent.name}/{d.name}\t{raw}\t{len(t)}\t{raw / max(1, len(t)):.1f}x\t{'OK' if check(ev, sn, c) else 'FAILED'}")
    return 0


if __name__ == "__main__":
    sys.exit(main())
