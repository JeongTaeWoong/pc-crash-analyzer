"""Tools that read the raw record (methods P3 and P3r, added 2026-12-04 evening) - the fourth way of
docs/input-compaction.md section 3: instead of sending the whole raw dump (A2 / A2c), the model asks for the pieces it needs.

  P3   the product's input (A4: collector summary b4 + the engine's diagnosis) + tools that read the raw dump.
       Does the model read only when the summary does not settle the case, and does reading help or hurt?
  P3r  the user's symptom sentence + the raw dump's table of contents + the same tools - no summary, no engine.
       Can a model find the cause in a raw record by reading pieces of it? (Compare with A2 / A2c, the whole dump.)

The tools read the dump only (events.json + snapshot.json, what the collector wrote at the mark); nothing on any PC is
touched, the same rule as the executor's observations (Lv0). A piece is written in the lossless short form of
eval/raw_compact.py (the product's RawCompact.cs writes the same text) and checked to decode back; when more rows match
than fit in one result, the rows nearest the mark are kept and the result says how many were left out.
The table of contents (raw_index) counts what is there and when - how many rows of which kind, of which process - and
carries no measured value (no memory, CPU or exit code: those are read with the tools).

    eval\\.venv\\Scripts\\python.exe eval\\agent_raw.py --cases F:\\pca-vm\\cases --set eval\\sets\\dev-agent-1204.txt --condition P3 --model claude-haiku-5-5 --phase supp --dry-run
    eval\\.venv\\Scripts\\python.exe eval\\agent_raw.py --show <dump dir>          the table of contents of one dump, no call

Rules kept from run_single.py / agent_observe.py: every paid call is checked against the phase limit before and written to
the ledger after; the answer key is read by the grader only; no fallback model; the whole conversation is kept under
eval/runs/. Development cases only: the folder cases-test is refused.
"""
from __future__ import annotations

import argparse
import difflib
import json
import re
import sys
import time
from collections import Counter, defaultdict
from pathlib import Path

sys.path.insert(0, str(Path(__file__).parent))
import raw_compact  # noqa: E402
from cases import A2C_GUIDE  # noqa: E402
from provenance import provenance  # noqa: E402

# r1  first version (2026-12-04 evening; runs 20261204-230130-P3 and -230132-P3r). After those runs one cosmetic change:
#     a time span open at one end was written "@-60.0~@None초" in a result's head line; now "@-60~초". Nothing else.
#     Measured (development, Haiku, eval/sets/dev-agent-1204.txt): docs/input-compaction.md section 5.
# Known confound (found in these runs): the lab drives some scenarios with a script whose command line is in the raw
#     record (C:\%USERNAME%\case\drivers\*.ps1 - 83 of 274 development dumps, 6 of 105 test dumps). A model reading the
#     raw record can name that script; the collector summary (A3/A4) carries no command lines. Not masked in r1.
# r2  2026-12-05 (owner: "GPU 관련 성능 향상과 관련되어있으면 진행"): a live-dump report (WER 1001 LiveKernelEvent) of an OLD
#     dump file is marked the way the collector marks it since 2026-12-04 - reportFileAt (the date in the attached dump file's
#     name) and staleReport (true when that file is more than 24 hours older than the event; collector TriggerClassifier
#     .StaleReportHours). Records made before 12/4 lack the two fields; the tools add them with the collector's own rule
#     (mark_old_reports), records made since are served as written. The tool guide says what staleReport means - the same
#     sentence the summary (bundle b4) has had for stale_report. Why: in the P3 test run (r1, post-hoc) a model read the GPU
#     guest's re-reported 11/12 live dump (0x193) as a freeze that had just happened and held back twice in video1-hang-late.
#     This change was made AFTER that test result was seen: a test number of r2 is not a clean measurement (it is labelled).
#     --r1 runs the r1 tools (no mark, r1 guide) for comparisons.
AGENT_VERSION = "r2-2026-12-05"
AGENT_VERSION_R1 = "r1-2026-12-04"
STALE_REPORT_HOURS = 24  # collector TriggerClassifier.StaleReportHours
_LIVE_REPORT_FILE = re.compile(r"LiveKernelReports[^\s]*?-([0-9]{8})-([0-9]{4})\.dmp", re.IGNORECASE)   # TriggerClassifier.LiveReportFile (\d -> [0-9]: the same in Python and .NET)
_WALL_CLOCK = re.compile(r"([0-9]{4})-([0-9]{2})-([0-9]{2})T([0-9]{2}):([0-9]{2}):([0-9]{2})(?:\.([0-9]+))?")
MAX_TOKENS = 6000
MAX_CALLS = 8            # tool calls that read the raw record, per answer
MAX_TURNS = 12
PIECE_CHARS = 14_000     # one tool result
TOTAL_CHARS = 90_000     # all tool results of one answer: keeps every request under 100K tokens (Haiku's 5x price line)
NAME_KEYS = ("proc", "name", "Name", "subject", "process", "app", "exe", "image")


def norm(s) -> str:
    s = str(s or "").strip().lower()
    return s[:-4] if s.endswith(".exe") else s


def _num(x):
    try:
        return None if x is None or x == "" else float(x)
    except (TypeError, ValueError):
        return None


def _int(x):
    try:
        return None if x is None or x == "" else int(x)
    except (TypeError, ValueError):
        return None


def _names(row: dict) -> list[str]:
    return [norm(row[k]) for k in NAME_KEYS if isinstance(row.get(k), str) and row.get(k)]


def _match(row: dict, q: str | None, pid: int | None) -> bool:
    if pid is not None and row.get("pid", row.get("Pid")) != pid:
        return False
    if q:
        names = _names(row)
        if not any(n == q or (len(q) >= 4 and q in n) for n in names):
            return False
    return True


def _ascii_digits(s) -> bool:
    return isinstance(s, str) and s != "" and all("0" <= ch <= "9" for ch in s)


def _ticks_of(y: str, mo: str, d: str, h: str, mi: str, s: str = "0", frac: str | None = None) -> int | None:
    """Wall-clock time -> 100 ns ticks (no time zone: the collector subtracts two local times). None when not a date."""
    from datetime import date
    if not all(_ascii_digits(x) for x in (y, mo, d, h, mi, s)) or (frac is not None and not _ascii_digits(frac)):
        return None
    try:
        days = date(int(y), int(mo), int(d)).toordinal()
    except ValueError:
        return None
    hh, mm, ss = int(h), int(mi), int(s)
    if hh > 23 or mm > 59 or ss > 59:
        return None
    f7 = int((frac or "")[:7].ljust(7, "0"))
    return ((days * 86400 + hh * 3600 + mm * 60 + ss) * 10_000_000) + f7


def mark_old_reports(ev: dict) -> int:
    """r2: give each live-dump report row that lacks them the two fields the collector writes since 2026-12-04
    (EventLogSource: reportFileAt, staleReport - placed before recordId, as the collector writes them). Returns the rows marked."""
    n = 0
    for e in ev.get("events") or []:
        if not isinstance(e, dict) or e.get("source") != "eventlog":
            continue
        p = e.get("payload")
        if not isinstance(p, dict) or "staleReport" in p or "reportFileAt" in p:
            continue
        wt = p.get("werEventType")
        head = wt[:15] if isinstance(wt, str) else ""
        if len(head) < 15 or not head.isascii() or head.lower() != "livekernelevent":
            continue
        file_at = age_h = None
        msg = p.get("message")
        m = _LIVE_REPORT_FILE.search(msg) if isinstance(msg, str) else None
        if m:
            g1, g2 = m.group(1), m.group(2)
            ft = _ticks_of(g1[0:4], g1[4:6], g1[6:8], g2[0:2], g2[2:4])
            if ft is not None:
                file_at = f"{g1[0:4]}-{g1[4:6]}-{g1[6:8]}T{g2[0:2]}:{g2[2:4]}:00"
                when = p.get("eventTime") if isinstance(p.get("eventTime"), str) else e.get("t")
                w = _WALL_CLOCK.match(when) if isinstance(when, str) else None
                et = _ticks_of(*w.groups()[:6], w.group(7)) if w else None
                if et is not None:
                    age_h = (et - ft) / 36_000_000_000
        q = {}
        for k, v in p.items():
            if k == "recordId":
                q["reportFileAt"] = file_at
                q["staleReport"] = True if age_h is not None and age_h > STALE_REPORT_HOURS else None
            q[k] = v
        if "staleReport" not in q:
            q["reportFileAt"] = file_at
            q["staleReport"] = True if age_h is not None and age_h > STALE_REPORT_HOURS else None
        e["payload"] = q
        n += 1
    return n


class Raw:
    """One dump: the raw events and the snapshot as the collector wrote them."""

    def __init__(self, dump_dir: Path, lab_mask: bool = False, mark_reports: bool = True):
        self.ev = json.loads((dump_dir / "events.json").read_text(encoding="utf-8-sig"))
        self.sn = json.loads((dump_dir / "snapshot.json").read_text(encoding="utf-8-sig"))
        self.reports_marked = mark_old_reports(self.ev) if mark_reports else None
        self.mask_report = None
        if lab_mask:                              # eval only: the lab's stand-in for a person (eval/lab_mask.py)
            import lab_mask as lm
            self.ev, self.sn, self.mask_report = lm.mask(self.ev, self.sn)
        self.mark = self.ev.get("markTime") or ""
        m = raw_compact._ticks(self.mark)
        self.mark_ticks = m[0] if m else None
        self.events = self.ev.get("events") or []
        self.secs = [self.sec(e.get("t")) for e in self.events]
        self.served = 0          # tool results handed out, for [raw1], [raw2] ...

    def sec(self, t):
        x = raw_compact._ticks(t)
        if x is None or self.mark_ticks is None:
            return None
        return (x[0] - self.mark_ticks) / 1e7

    @staticmethod
    def group(e: dict) -> str:
        p = e.get("payload")
        name = p.get("ev") if isinstance(p, dict) and isinstance(p.get("ev"), str) else ""
        return f"{e.get('source')}:{name}" if name else str(e.get("source"))

    def _in_window(self, s, lo, hi) -> bool:
        if lo is not None and (s is None or s < lo):
            return False
        if hi is not None and (s is None or s > hi):
            return False
        return True

    # ------------------------------------------------------------------ table of contents
    def index(self) -> str:
        groups, first, last = Counter(), {}, {}
        procs: dict[str, dict] = defaultdict(lambda: {"pids": set(), "start": [], "stop": [], "loads": 0, "samples": 0, "topcpu": 0, "other": Counter()})
        n_samples = n_res = 0
        for e, s in zip(self.events, self.secs):
            g = self.group(e)
            groups[g] += 1
            if s is not None:
                first.setdefault(g, s)
                last[g] = s
            p, src = e.get("payload"), e.get("source")
            if not isinstance(p, dict):
                continue
            if src == "processes":
                n_samples += 1
                for r in p.get("processes") or []:
                    if isinstance(r, dict) and r.get("name"):
                        d = procs[norm(r["name"])]
                        d["pids"].add(r.get("pid"))
                        d["samples"] += 1
                continue
            if src == "resources":
                n_res += 1
                for r in p.get("topCpu") or []:
                    if isinstance(r, dict) and r.get("Name"):
                        d = procs[norm(r["Name"])]
                        d["pids"].add(r.get("Pid"))
                        d["topcpu"] += 1
                continue
            names = _names(p)
            if not names:
                continue
            d = procs[names[0]]
            if p.get("pid") is not None:
                d["pids"].add(p.get("pid"))
            ev = p.get("ev")
            if ev == "processStart":
                d["start"].append(s)
            elif ev == "processStop":
                d["stop"].append(s)
            elif ev == "imageLoad":
                d["loads"] += 1
            else:
                d["other"][g] += 1

        f = lambda x: "-" if x is None else f"@{x:.1f}"  # noqa: E731
        lo = min((v for v in first.values()), default=None)
        hi = max((v for v in last.values()), default=None)
        out = [f"[idx] 원본 기록의 목차 — 마킹 {self.mark}. 기록된 이벤트 {len(self.events)}개({f(lo)} ~ {f(hi)}초, 마킹 기준). 값은 도구로 읽습니다.",
               "출처:이벤트 — 개수 (처음 ~ 마지막, 마킹으로부터의 초)"]
        out += [f"  {g} — {n} ({f(first.get(g))} ~ {f(last.get(g))})" for g, n in groups.most_common()]

        def weight(item):
            d = item[1]
            return (sum(d["other"].values()) * 100 + bool(d["start"]) * 30 + bool(d["stop"]) * 30 + d["loads"] + d["topcpu"] * 3)

        def when(xs: list) -> str:
            xs = [x for x in xs if x is not None]
            if not xs:
                return "0"
            return f"{len(xs)}(@{xs[0]:.1f})" if len(xs) == 1 else f"{len(xs)}(@{min(xs):.1f}~@{max(xs):.1f})"
        rows = sorted(procs.items(), key=weight, reverse=True)
        busy = [(k, d) for k, d in rows if weight((k, d)) > 0]
        rest = [k for k, d in rows if weight((k, d)) == 0]
        out.append(f"프로세스(이름별) — pid · 시작 횟수(때) · 끝 횟수(때) · DLL 로드 수 · 프로세스 표본에 든 횟수(표본 {n_samples}개) · 자원 표본의 CPU 상위 목록에 든 횟수(표본 {n_res}개) · 그 밖의 이벤트 수")
        for k, d in busy[:50]:
            pids = sorted(x for x in d["pids"] if x is not None)
            pid_s = ",".join(map(str, pids[:6])) + (f" 외 {len(pids) - 6}" if len(pids) > 6 else "")
            other = " ".join(f"{g}×{n}" for g, n in d["other"].most_common())
            out.append(f"  {k} | pid {pid_s or '-'} | 시작 {when(d['start'])} | 끝 {when(d['stop'])} | DLL {d['loads']} | 표본 {d['samples']} | CPU 상위 {d['topcpu']}" + (f" | {other}" if other else ""))
        more = [k for k, _ in busy[50:]] + rest
        if more:
            names = ", ".join(more)
            out.append(f"  그 밖에 표본에만 있는 프로세스 {len(more)}개: " + (names[:1500] + " …" if len(names) > 1500 else names))
        el = Counter()
        for e in self.events:
            p = e.get("payload")
            if e.get("source") == "eventlog" and isinstance(p, dict):
                el[(p.get("log"), p.get("id"), p.get("provider"))] += 1
        if el:
            out.append("이벤트 로그 — 로그 · ID · 제공자 · 개수")
            out += [f"  {a} · {b} · {c} · {n}" for (a, b, c), n in el.most_common()]
        out.append("마킹 시점의 상태 조회(raw_snapshot 의 section) — " + ", ".join(f"{k}({len(json.dumps(v, ensure_ascii=False)):,}자)" for k, v in self.sn.items()))
        return "\n".join(out)

    # ------------------------------------------------------------------ pieces
    def _text(self, events: list, snapshot: dict) -> str:
        sub = {"markTime": self.mark, "events": events}
        try:
            c = raw_compact.compact(sub, snapshot)
            if raw_compact.check(sub, snapshot, c):
                return raw_compact.text(c)
        except ValueError:
            pass
        return json.dumps({"markTime": self.mark, "events": events, "snapshot": snapshot}, ensure_ascii=False, separators=(",", ":"))

    def _serve(self, head: str, events: list, snapshot: dict | None = None) -> str:
        self.served += 1
        tag = f"[raw{self.served}]"
        snapshot = snapshot or {}
        if not events and not snapshot:
            return f"{tag} {head}\n일치하는 기록이 없습니다."
        body = self._text(events, snapshot)
        if len(body) <= PIECE_CHARS:
            return f"{tag} {head} — {len(events)}행\n{body}" if events else f"{tag} {head}\n{body}"
        if not events:                           # a snapshot section too large for one result
            sec = next(iter(snapshot.values()))
            keys = ", ".join(f"{k}({len(json.dumps(v, ensure_ascii=False)):,}자)" for k, v in sec.items()) if isinstance(sec, dict) else ""
            return f"{tag} {head}\n이 부분은 {len(body):,}자라 한 번에 줄 수 없습니다. process 로 좁혀 다시 읽으세요." + (f" 들어 있는 칸: {keys}" if keys else "")
        order = sorted(range(len(events)), key=lambda i: abs(self.sec(events[i].get("t")) if self.sec(events[i].get("t")) is not None else 1e9))
        lo_k, hi_k = 1, len(events)
        while lo_k < hi_k:                       # the most rows nearest the mark that fit
            mid = (lo_k + hi_k + 1) // 2
            if len(self._text([events[i] for i in sorted(order[:mid])], snapshot)) <= PIECE_CHARS:
                lo_k = mid
            else:
                hi_k = mid - 1
        keep = [events[i] for i in sorted(order[:lo_k])]
        return (f"{tag} {head} — 일치 {len(events)}행 가운데 마킹에 가까운 {lo_k}행만 적었습니다(나머지 {len(events) - lo_k}행은 시간 구간 · 프로세스 · 낱말로 좁혀 다시 읽을 수 있습니다)\n"
                + self._text(keep, snapshot))

    def _no_match_hint(self, q: str) -> str:
        names = set()
        for e in self.events:
            p = e.get("payload")
            if isinstance(p, dict):
                names.update(_names(p))
                for r in (p.get("processes") or []) + (p.get("topCpu") or []):
                    if isinstance(r, dict):
                        names.update(_names(r))
        close = difflib.get_close_matches(q, sorted(names), n=5, cutoff=0.5)
        return f" 비슷한 이름: {', '.join(close)}" if close else ""

    def read_events(self, a: dict) -> str:
        src, ev = a.get("source") or None, a.get("ev") or None
        q = norm(a.get("process")) or None
        pid = _int(a.get("pid"))
        lo, hi = _num(a.get("from_sec")), _num(a.get("to_sec"))
        needle = str(a.get("contains") or "").lower() or None
        if src in ("processes", "resources") and (q or pid is not None):
            return self.read_process(a)
        if src == "processes" and not needle:
            self.served += 1
            return f"[raw{self.served}] processes 표본은 한 번에 수만 자입니다. raw_process 로 프로세스를 정해 읽거나 contains 로 좁히세요."
        rows = []
        for e, s in zip(self.events, self.secs):
            if src and e.get("source") != src:
                continue
            p = e.get("payload")
            if ev and not (isinstance(p, dict) and p.get("ev") == ev):
                continue
            if not self._in_window(s, lo, hi):
                continue
            if (q or pid is not None) and not (isinstance(p, dict) and _match(p, q, pid)):
                continue
            if needle and needle not in json.dumps(e, ensure_ascii=False).lower():
                continue
            rows.append(e)
        span = (lo is not None or hi is not None) and ("@" + ("" if lo is None else f"{lo:g}") + "~" + ("" if hi is None else f"@{hi:g}") + "초")
        what = " · ".join(x for x in [src or "모든 출처", ev, q and f"프로세스 {q}", pid is not None and f"pid {pid}", span, needle and f"'{needle}' 포함"] if x)
        head = f"원본 이벤트({what})"
        if not rows and q:
            head += "." + self._no_match_hint(q)
        return self._serve(head, rows)

    def read_process(self, a: dict) -> str:
        q = norm(a.get("process")) or None
        pid = _int(a.get("pid"))
        lo, hi = _num(a.get("from_sec")), _num(a.get("to_sec"))
        if not q and pid is None:
            self.served += 1
            return f"[raw{self.served}] process(이름) 나 pid 를 주세요."
        rows, loads, n_s, n_c, n_o = [], 0, 0, 0, 0
        for e, s in zip(self.events, self.secs):
            if not self._in_window(s, lo, hi):
                continue
            p, src = e.get("payload"), e.get("source")
            if not isinstance(p, dict):
                continue
            if src == "processes":
                pr = [r for r in p.get("processes") or [] if isinstance(r, dict) and _match(r, q, pid)]
                md = [r for r in p.get("modules") or [] if isinstance(r, dict) and _match(r, q, pid)]
                if pr or md:
                    n_s += 1
                    rows.append({"t": e.get("t"), "source": "processes", "payload": {"processes": pr, "modules": md, "fgPid": p.get("fgPid")}})
            elif src == "resources":
                tc = [r for r in p.get("topCpu") or [] if isinstance(r, dict) and _match(r, q, pid)]
                if tc:
                    n_c += 1
                    rows.append({"t": e.get("t"), "source": "resources", "payload": {"topCpu": tc, "cpuTotalPct": p.get("cpuTotalPct")}})
            elif _match(p, q, pid) and (_names(p) or pid is not None):
                if p.get("ev") == "imageLoad":
                    loads += 1
                else:
                    n_o += 1
                    rows.append(e)
        who = " · ".join(x for x in [q, pid is not None and f"pid {pid}"] if x)
        head = (f"{who} 의 기록 — 프로세스 표본 {n_s}개 · CPU 상위 표본 {n_c}개 · 그 밖의 이벤트 {n_o}개"
                f"(표본에서는 이 프로세스의 행만 남기고 다른 프로세스의 행은 뺐습니다. 값은 기록 그대로). DLL 로드 {loads}개는 raw_events(ev=imageLoad, process=…) 로 읽습니다")
        if not rows and not loads and q:
            head += "." + self._no_match_hint(q)
        return self._serve(head, rows)

    def read_snapshot(self, a: dict) -> str:
        section = str(a.get("section") or "")
        q = norm(a.get("process")) or None
        if section not in self.sn:
            self.served += 1
            return f"[raw{self.served}] 상태 조회에 '{section}' 칸이 없습니다. 있는 칸: " + ", ".join(self.sn)
        piece = self.sn[section]
        if q:
            def filt(x):
                if isinstance(x, list):
                    if x and all(isinstance(i, dict) for i in x):
                        return [i for i in x if _match(i, q, None)]
                    return x
                if isinstance(x, dict):
                    return {k: filt(v) for k, v in x.items()}
                return x
            piece = filt(piece)
        head = f"마킹 시점의 상태 조회 '{section}'" + (f"(프로세스 {q} 의 행만)" if q else "")
        return self._serve(head, [], {section: piece})


# ---------------------------------------------------------------------- the model's side
RAW_GUIDE = """도구 결과를 읽는 법(원본의 값을 하나도 빼지 않고 짧게 적은 표기입니다):
""" + "\n".join(A2C_GUIDE.splitlines()[1:]) + """
- 한 번에 맞는 행이 너무 많으면 마킹에 가까운 행만 주고 몇 행을 뺐는지 적습니다. 그때는 시간 구간(from_sec · to_sec, 마킹 기준 초) · 프로세스 · 낱말(contains)로 좁혀 다시 읽으세요."""
RAW_GUIDE_R1 = RAW_GUIDE
# r2: what the collector's mark on a live-dump report means - the sentence the summary (bundle b4) has for stale_report
RAW_GUIDE += """
- 이벤트 로그의 staleReport = true 는 예전 덤프 파일을 Windows 가 다시 보고한 기록입니다(reportFileAt = 그 보고에 붙은 덤프 파일의 날짜로, 이벤트보다 하루 넘게 앞섭니다) — 지금 일어난 일이 아닙니다."""

NOTE_P3 = """

이번에는 자료에 더해, 수집기가 표시 시점에 남긴 원본 기록을 도구로 골라 읽을 수 있습니다. 원본에는 마킹 전 5분~후 30초의 커널 추적(프로세스 시작 · 끝, DLL 로드), 10초마다의 프로세스 표본(메모리 · 핸들 · 모듈)과 자원 표본(CPU 상위 · 메모리 · 디스크), 이벤트 로그, 응답 없는 창, 브라우저 크래시 보고서, 그리고 마킹 시점의 상태 조회가 있습니다. 도구는 이미 남은 기록을 읽기만 합니다 — PC 에는 아무것도 하지 않습니다.
- raw_index 는 목차(무엇이 몇 개, 어느 프로세스의 기록이 있는지)이고, raw_events · raw_process · raw_snapshot 은 고른 부분의 값을 그대로 줍니다.
- 정리한 자료로 원인이 가려지면 읽지 마세요. 자료에 원인을 가르는 사실이 없거나, 자료끼리 또는 엔진의 판단과 어긋나 확인이 필요할 때만 그 사실이 있을 만한 부분을 좁혀 읽으세요.
- 도구 결과에는 [raw1], [raw2] … 번호가 붙습니다. 근거로 쓴 결과의 번호를 evidence_ids 에 적을 수 있습니다.
- 원본을 읽는 도구는 모두 8번까지 부를 수 있습니다. 마지막에 submit_answer 로 답을 한 번 제출하세요.
""" + RAW_GUIDE

NOTE_P3R = """

이번에는 정리한 자료가 없습니다. 사용자의 증상과, 수집기가 표시 시점에 남긴 원본 기록의 목차([idx])만 받습니다. 원본에는 마킹 전 5분~후 30초의 커널 추적(프로세스 시작 · 끝, DLL 로드), 10초마다의 프로세스 표본(메모리 · 핸들 · 모듈)과 자원 표본(CPU 상위 · 메모리 · 디스크), 이벤트 로그, 응답 없는 창, 브라우저 크래시 보고서, 그리고 마킹 시점의 상태 조회가 있습니다. 도구는 이미 남은 기록을 읽기만 합니다 — PC 에는 아무것도 하지 않습니다.
- 목차를 보고 원인을 가를 부분을 골라 읽으세요. raw_events · raw_process · raw_snapshot 은 고른 부분의 값을 그대로 줍니다.
- 도구 결과에는 [raw1], [raw2] … 번호가 붙습니다. 근거로 쓴 결과(와 목차 [idx])의 번호를 evidence_ids 에 적을 수 있습니다.
- 원본을 읽는 도구는 모두 8번까지 부를 수 있습니다. 마지막에 submit_answer 로 답을 한 번 제출하세요.
""" + RAW_GUIDE
NOTE_P3_R1 = NOTE_P3[: -len(RAW_GUIDE)] + RAW_GUIDE_R1
NOTE_P3R_R1 = NOTE_P3R[: -len(RAW_GUIDE)] + RAW_GUIDE_R1

_RANGE = {"from_sec": {"type": "number", "description": "이 초부터(마킹 기준, 음수 = 마킹 전)."},
          "to_sec": {"type": "number", "description": "이 초까지(마킹 기준)."}}
READ_TOOLS = [
    {"name": "raw_index", "description": "원본 기록의 목차: 출처 · 이벤트별 개수와 시간 범위, 기록이 있는 프로세스, 이벤트 로그의 종류, 상태 조회의 칸. 값은 없습니다.",
     "input_schema": {"type": "object", "properties": {}, "additionalProperties": False}},
    {"name": "raw_events", "description": "원본 이벤트를 골라 읽습니다(출처 · 이벤트 이름 · 프로세스 · 시간 구간 · 낱말로 좁힘). 값은 기록 그대로입니다.",
     "input_schema": {"type": "object", "properties": {
         "source": {"type": "string", "enum": ["etw-kernel", "eventlog", "hung-windows", "browser-crash-reports", "resources", "sensors", "processes"], "description": "출처."},
         "ev": {"type": "string", "description": "이벤트 이름(etw-kernel 의 imageLoad · processStart · processStop 등)."},
         "process": {"type": "string", "description": "프로세스 이름(.exe 는 있어도 없어도 됨)."},
         "pid": {"type": "integer"},
         **_RANGE,
         "contains": {"type": "string", "description": "행 안에 이 글자가 든 것만(대소문자 무시) — DLL 이름, 오류 코드 등."}},
         "additionalProperties": False}},
    {"name": "raw_process", "description": "한 프로세스의 기록을 모아 읽습니다: 10초마다의 프로세스 표본에서 그 프로세스의 행(메모리 · 핸들 · 모듈), 자원 표본의 CPU 상위 목록에서 그 행, 그 프로세스의 시작 · 끝 · 이벤트 로그 등. DLL 로드는 개수만(raw_events 로 읽음).",
     "input_schema": {"type": "object", "properties": {"process": {"type": "string"}, "pid": {"type": "integer"}, **_RANGE}, "additionalProperties": False}},
    {"name": "raw_snapshot", "description": "마킹 시점의 상태 조회에서 한 칸(section)을 읽습니다. process 를 주면 그 프로세스의 행만 남깁니다.",
     "input_schema": {"type": "object", "properties": {"section": {"type": "string"}, "process": {"type": "string"}}, "required": ["section"], "additionalProperties": False}},
]


def run_tool(raw: Raw, name: str, a: dict) -> str:
    a = a if isinstance(a, dict) else {}
    if name == "raw_index":
        return raw.index()
    if name == "raw_events":
        return raw.read_events(a)
    if name == "raw_process":
        return raw.read_process(a)
    if name == "raw_snapshot":
        return raw.read_snapshot(a)
    return f"알 수 없는 도구: {name}"


def main() -> int:
    ap = argparse.ArgumentParser()
    ap.add_argument("--cases")
    ap.add_argument("--set", dest="case_set")
    ap.add_argument("--only", default=None)
    ap.add_argument("--condition", choices=["P3", "P3r"])
    ap.add_argument("--model")
    ap.add_argument("--phase")
    ap.add_argument("--reps", type=int, default=1)
    ap.add_argument("--bundle", default="b4")
    ap.add_argument("--dry-run", action="store_true")
    ap.add_argument("--no-lab-mask", action="store_true", help="read the dumps with the lab's stand-in processes left in (eval/lab_mask.py); runs before 2026-12-05 had no mask")
    ap.add_argument("--r1", action="store_true", help="the r1 tools (2026-12-04): live-dump reports of old dump files are not marked, the r1 guide - for comparisons with r2")
    ap.add_argument("--show", default=None, help="print the table of contents of one dump folder and exit")
    ap.add_argument("--test", action="store_true", help="post-hoc runs of P3 on the frozen test set - recorded in the run config. 2026-12-05 early morning: r1, Haiku x3 (owner: the product now uses P3 by default). 2026-12-05 later: r2 Haiku x3 and Sonnet x1 (owner: 'Sonnet만 진행'; r2 was made after the r1 test result was seen - labelled as such)")
    args = ap.parse_args()

    if args.show:
        print(Raw(Path(args.show), lab_mask=not args.no_lab_mask, mark_reports=not args.r1).index())
        return 0
    if not (args.cases and args.condition and args.model and args.phase):
        ap.error("--cases, --condition, --model and --phase are required")
    if "cases-test" in str(args.cases).replace("\\", "/") and not args.test:
        print("refused: development cases only (the test set is used once, after the freeze; --test is for the one post-hoc run)")
        return 2

    import anthropic

    import ledger
    from cases import BUNDLE_VERSIONS, load_cases
    from count_tokens import api_key
    from grade import grade
    from pricing import PRICES, usage_cost
    from prompts import ANSWER_SCHEMA, PROMPT_VERSION, SYSTEM, user_message
    if args.model not in PRICES:
        ap.error(f"unknown model {args.model}")

    cases = [c for c in load_cases(args.cases) if not c.leaky and (not args.only or args.only in c.id)]
    if args.case_set:
        wanted = [ln.split("#")[0].strip() for ln in Path(args.case_set).read_text(encoding="utf-8").splitlines()]
        wanted = [w for w in wanted if w]
        by_id = {c.id: c for c in cases}
        missing = [w for w in wanted if w not in by_id]
        if missing:
            print(f"case set {args.case_set}: not found or not usable: {missing}")
            return 1
        cases = [by_id[w] for w in wanted]
    if not cases:
        print("no cases selected")
        return 1

    submit = {"name": "submit_answer", "description": "최종 답을 제출합니다. 한 번만 호출합니다.", "input_schema": ANSWER_SCHEMA, "strict": True}
    tools = READ_TOOLS + [submit] if args.condition == "P3" else [t for t in READ_TOOLS if t["name"] != "raw_index"] + [submit]
    agent_version = AGENT_VERSION_R1 if args.r1 else AGENT_VERSION
    note = (NOTE_P3_R1 if args.r1 else NOTE_P3) if args.condition == "P3" else (NOTE_P3R_R1 if args.r1 else NOTE_P3R)
    system = SYSTEM + note
    plan = []
    for c in cases:
        if args.condition == "P3":
            text, ids = user_message("A4", c, args.bundle)
            ids = set(ids or ())
        else:
            text = c.input_a0() + "\n\n이 PC 의 수집기가 남긴 원본 기록의 목차입니다. 값은 도구로 읽으세요.\n\n" + Raw(c.dump_dir, lab_mask=not args.no_lab_mask, mark_reports=not args.r1).index()
            ids = {"idx"}
        ids |= {f"raw{i}" for i in range(1, MAX_CALLS + 2)}
        plan.append((c, text, ids))
    if args.dry_run:
        for c, text, ids in plan:
            print(f"  {c.id:62} first message {len(text):>7,} chars")
        print(f"--- {len(plan)} cases, condition {args.condition}, agent {agent_version}; system note ---" + note)
        return 0

    ledger.check(args.phase, 0.3)
    client = anthropic.Anthropic(api_key=api_key(), max_retries=3)
    run_id = time.strftime("%Y%m%d-%H%M%S") + f"-{args.condition}-{args.model.replace('claude-', '')}-{args.bundle}"
    out_dir = Path(__file__).parent / "runs" / run_id
    (out_dir / "transcripts").mkdir(parents=True)
    config = {"run_id": run_id, "condition": args.condition, "agent_version": agent_version, "model": args.model, "effort": None, "phase": args.phase,
              "prompt_version": PROMPT_VERSION, "bundle_version": BUNDLE_VERSIONS.get(args.bundle), "case_set": args.case_set, "max_tokens": MAX_TOKENS,
              "max_calls": MAX_CALLS, "piece_chars": PIECE_CHARS, "total_chars": TOTAL_CHARS, "lab_mask": None if args.no_lab_mask else __import__("lab_mask").MASK_VERSION, "test_set": bool(args.test), "reps": args.reps, "cases": [c.id for c, _, _ in plan],
              **provenance()}
    (out_dir / "config.json").write_text(json.dumps(config, indent=2, ensure_ascii=False), encoding="utf-8")
    print(f"run {run_id}: {len(plan)} cases x {args.reps} rep(s) (phase '{args.phase}')")

    for c, text, ids in plan:
        for rep in range(1, args.reps + 1):
            raw = Raw(c.dump_dir, lab_mask=not args.no_lab_mask, mark_reports=not args.r1)
            messages: list = [{"role": "user", "content": text}]
            log: list = []
            reads: list = []
            usd_total, turns, nudged, served_chars = 0.0, 0, False, 0
            answer, status, stop_reason = None, "ok", None
            usage_sum: dict = {}
            t0 = time.time()
            while True:
                if ledger.near_limit(args.phase):
                    status = "budget_stop"
                    break
                ledger.check(args.phase, 0.1)
                try:
                    msg = client.messages.create(model=args.model, max_tokens=MAX_TOKENS, system=system, tools=tools, messages=messages, cache_control={"type": "ephemeral"})
                except anthropic.APIStatusError as e:
                    status = f"api_error_{e.status_code}"
                    log.append({"error": str(e)[:800]})
                    print(f"  API error {e.status_code}: {str(e)[:300]}")
                    break
                except anthropic.APIConnectionError as e:
                    status = "connection_error"
                    log.append({"error": str(e)[:800]})
                    break
                turns += 1
                usage = msg.usage.to_dict()
                usd = usage_cost(args.model, usage)
                usd_total += usd
                for k, v in usage.items():
                    if isinstance(v, int):
                        usage_sum[k] = usage_sum.get(k, 0) + v
                ledger.record(args.phase, args.model, usd, usage, run_id, f"{c.id} r{rep} turn {turns}")
                stop_reason = msg.stop_reason
                if not msg.model.startswith(args.model):
                    status = "served_model_mismatch"
                    break
                if stop_reason == "refusal":
                    status = "refusal"
                    break
                if stop_reason == "max_tokens":
                    status = "truncated"
                    break
                messages.append({"role": "assistant", "content": msg.content})
                said = " ".join(b.text for b in msg.content if b.type == "text").strip()
                if said:
                    log.append({"turn": turns, "text": said})
                uses = [b for b in msg.content if b.type == "tool_use"]
                if not uses:
                    if nudged:
                        status = "no_answer"
                        break
                    nudged = True
                    messages.append({"role": "user", "content": "submit_answer 도구로 최종 답을 제출해 주세요."})
                    continue
                results, done = [], False
                for u in uses:
                    if u.name == "submit_answer":
                        answer = u.input
                        results.append({"type": "tool_result", "tool_use_id": u.id, "content": "제출되었습니다."})
                        done = True
                        continue
                    if len(reads) >= MAX_CALLS:
                        out = "한도: 원본을 읽는 도구는 8번까지입니다. 지금까지 읽은 것으로 submit_answer 를 호출하세요."
                    elif served_chars >= TOTAL_CHARS:
                        out = "한도: 이번 답에서 읽을 수 있는 원본의 양을 다 썼습니다. 지금까지 읽은 것으로 submit_answer 를 호출하세요."
                    else:
                        out = run_tool(raw, u.name, u.input)
                        served_chars += len(out)
                    reads.append({"tool": u.name, "input": u.input, "chars": len(out)})
                    log.append({"turn": turns, "tool": u.name, "input": u.input, "output": out})
                    results.append({"type": "tool_result", "tool_use_id": u.id, "content": out})
                if done:
                    break
                messages.append({"role": "user", "content": results})
                if turns >= MAX_TURNS:
                    status = "no_answer"
                    break

            seconds = round(time.time() - t0, 1)
            if answer is None and status == "ok":
                status = "no_answer"
            g = grade(answer, c.truth, ids, status)
            first = (answer or {}).get("candidates", [{}])[0].get("name") if (answer or {}).get("candidates") else None
            row = {"case": c.id, "family": c.family, "clone": c.clone, "rep": rep, "leaky": c.leaky, "truth": c.truth.get("culprit"), "condition": args.condition,
                   "model": args.model, "effort": None, "status": status, "stop_reason": stop_reason, "grade": g, "first": first,
                   "reads": [{"tool": r["tool"], "input": r["input"], "chars": r["chars"]} for r in reads], "read_chars": served_chars, "lab_mask": raw.mask_report, "reports_marked": raw.reports_marked,
                   "usage": usage_sum, "usd": round(usd_total, 6), "seconds": seconds, "turns": turns}
            with (out_dir / "results.jsonl").open("a", encoding="utf-8") as f:
                f.write(json.dumps(row, ensure_ascii=False) + "\n")
            (out_dir / "transcripts" / f"{c.id.replace('/', '__')}__r{rep}.json").write_text(
                json.dumps({"system": system, "user": text, "steps": log, "answer": answer, "grade": g, "truth": c.truth, "row": row}, indent=2, ensure_ascii=False), encoding="utf-8")
            mark = "top1" if g["top1"] else "none-ok" if g["none_correct"] else "abstain" if g["abstained"] else status if status != "ok" else "miss"
            print(f"  {c.id:56} r{rep} {mark:8} first={first!s:24} reads={len(reads)} ({served_chars:,} chars) turns {turns}  {usd_total:.4f} USD  {seconds}s", flush=True)
    print(f"-> {out_dir}")
    return 0


if __name__ == "__main__":
    try:
        sys.exit(main())
    except Exception as e:  # noqa: BLE001
        if type(e).__name__ == "BudgetExceeded":
            print(f"BUDGET: {e}")
            sys.exit(4)
        raise
