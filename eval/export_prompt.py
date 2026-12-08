"""Write the prompt, the answer format and reference bundles the PRODUCT uses (ui/wpf/CrashAnalyzer.Ai) from this harness.

The product must send what the experiment measured: the same instruction (eval/prompts.py), the same answer schema and the
same evidence bundle (eval/cases.py build_bundle). The C# side embeds the three files written here and its tests compare
its own bundle text with the reference bundles, character for character.

    eval\\.venv\\Scripts\\python.exe eval\\export_prompt.py            write the files
    eval\\.venv\\Scripts\\python.exe eval\\export_prompt.py --check    exit 1 when the product's files differ from the harness
    eval\\.venv\\Scripts\\python.exe eval\\export_prompt.py --golden   write the reference bundles only
    eval\\.venv\\Scripts\\python.exe eval\\export_prompt.py --golden-b4   write only the reference bundles of the experimental
                                                                      bundle b4 (golden-b4/): the product does not send b4; the
                                                                      C# port (EvidenceBundle.VersionB4) is compared with them

Without --golden this also writes the PROMPT the product sends (Resources/system-prompt.txt, versions.json). Moving the
product to a new prompt version is the owner's decision (eval/prompts.py says which version the product carries). When
only the snapshots under the reference bundles changed (a new collector field after eval/replay.py), use --golden.
(2026-12-03: a plain run made to refresh the reference bundles also wrote p6 over the product's p5; the two files were
put back from git the same minute.)

Reference bundles are made from lab (virtual machine) development cases only - never from the test set, never from
participants' records.
"""
from __future__ import annotations

import json
import sys
from pathlib import Path

sys.path.insert(0, str(Path(__file__).parent))
from cases import BUNDLE_VERSIONS, build_bundle, engine_output, load_cases  # noqa: E402
from prompts import ANSWER_SCHEMA, PROMPT_VERSION, SYSTEM  # noqa: E402

REPO = Path(__file__).resolve().parent.parent
# what the product sends (2026-12-04 08h, owner's decision - docs/handoff.md section 7 item 17): bundle b4, prompt p6
# (eval/prompts.py PROMPT_VERSION) and the engine's diagnosis after the bundle (method A4). Before: b3, p5, A3.
PRODUCT_BUNDLE = "b4"
PRODUCT_INPUT = "A4"
RES = REPO / "ui" / "wpf" / "CrashAnalyzer.Ai" / "Resources"
GOLD = REPO / "ui" / "wpf" / "CrashAnalyzer.Ai.Tests" / "golden"
GOLD_B4 = REPO / "ui" / "wpf" / "CrashAnalyzer.Ai.Tests" / "golden-b4"
# one case of each shape the bundle has: a crash with modules, a program that closed without a crash record (process
# exits), a slow PC (resource lists), a crash merged into another event's dump (merged triggers), a PC with nothing wrong
GOLDEN_CASES = ["design1-real-git-maintenance/20261115-065854", "office1-real-blender-bgscene/20261115-064319", "office1-work-7zip/20261114-163151",
                "office2-sys-defender-scan/20261115-070333", "dev1-cpu-hog+alias/20261114-033045", "office1-idle+alias/20261114-023032"]
# bundle b4 (2026-12-04): one case of each new shape - a wait chain (hang_waits), a hang report that names the waited-for
# program plus the program in front (events[].waiting_on, foreground), process roles and the core count (role, parent,
# cpu_prev, logical_cpus), a GPU guest that reports an old dump file again (stale_report), and a record made before any of
# these fields existed
GOLDEN_B4_CASES = ["office1-hang-wait-message+alias/20261204-025647", "office1-hang-wait-message-report-only+alias/20261204-061106",
                   "video1-web-edge-ext-cpu/20261204-064059", "video1-hang-wait-process+alias/20261204-063546", "dev1-cpu-hog+alias/20261114-033045",
                   "office1-hang-wait-message-report-only+alias/20261204-072825"]   # the only one whose event rows carry wer_event_type


def agent_tools() -> list[dict]:
    """The tools the product gives the model when it may read the raw record (method P3, eval/agent_raw.py) - the same list
    and the same answer tool the harness sends. Owner's decision 2026-12-05: in the product and on by default."""
    import agent_raw
    return agent_raw.READ_TOOLS + [{"name": "submit_answer", "description": "최종 답을 제출합니다. 한 번만 호출합니다.", "input_schema": ANSWER_SCHEMA, "strict": True}]


def outputs() -> dict[Path, str]:
    import agent_raw
    import web_fix
    out = {
        # the known-fix lookup (2026-12-06, owner: "바. 넣기" - eval/web_fix.py condition W2): the instruction with the web
        # search note, and the settings and words the product shares with the harness
        # 2026-12-09 (owner: "A 발표전 마무리"): condition W3 - the same plus the web fetch tool and the note to read the page it found
        RES / "known-fix-prompt.txt": web_fix.SYSTEM + web_fix.NOTE_W3B,
        RES / "known-fix.json": json.dumps({"version": web_fix.WEB_FIX_VERSION_W3, "max_uses": web_fix.MAX_USES, "fetch_max_uses": web_fix.FETCH_MAX_USES,
                                            "max_tokens": web_fix.MAX_TOKENS,
                                            "search_usd": web_fix.SEARCH_USD, "file_info_head": web_fix.FILE_INFO_HEAD, "note_head": web_fix.NOTE_HEAD,
                                            "ask": web_fix.ASK, "submit_tool": web_fix.SUBMIT}, ensure_ascii=False, indent=1),
        RES / "system-prompt.txt": SYSTEM,
        RES / "answer-schema.json": json.dumps(ANSWER_SCHEMA, ensure_ascii=False, indent=1),
        RES / "versions.json": json.dumps({"prompt": PROMPT_VERSION, "bundle": BUNDLE_VERSIONS[PRODUCT_BUNDLE], "input": PRODUCT_INPUT,
                                           "agent": agent_raw.AGENT_VERSION,
                                           "agent_limits": {"max_calls": agent_raw.MAX_CALLS, "max_turns": agent_raw.MAX_TURNS, "piece_chars": agent_raw.PIECE_CHARS,
                                                            "total_chars": agent_raw.TOTAL_CHARS, "max_tokens": agent_raw.MAX_TOKENS}}, indent=1),
        # method P3 (2026-12-05): the note added to the instruction and the tools (eval/agent_raw.py NOTE_P3, READ_TOOLS + submit_answer)
        RES / "agent-note.txt": agent_raw.NOTE_P3,
        RES / "agent-tools.json": json.dumps(agent_tools(), ensure_ascii=False, indent=1),
    }
    cases = {c.id: c for c in load_cases(r"F:\pca-vm\cases")}
    for cid in GOLDEN_CASES:
        c = cases.get(cid)
        if c is None:
            continue
        c.event = 0                                                     # the product has no per-event view yet: the dump as it is
        snap = c.snapshot()
        name = cid.replace("/", "__").replace("+", "_")
        out[GOLD / f"{name}.snapshot.json"] = json.dumps(snap, ensure_ascii=False, indent=1)
        out[GOLD / f"{name}.bundle.txt"] = build_bundle(snap, None)[0]
    for cid in GOLDEN_B4_CASES:
        c = cases.get(cid)
        if c is None:
            continue
        c.event = 0
        snap = c.snapshot()
        name = cid.replace("/", "__").replace("+", "_")
        out[GOLD_B4 / f"{name}.snapshot.json"] = json.dumps(snap, ensure_ascii=False, indent=1)
        out[GOLD_B4 / f"{name}.bundle.txt"] = build_bundle(snap, None, "b4")[0]
        # method A4: the engine's diagnosis of the same snapshot (the engine the harness calls, engine/build/Release) and the
        # bundle with it - the C# side is given the stored diagnosis, so the test does not depend on the engine build
        eng = engine_output(c)
        out[GOLD_B4 / f"{name}.engine.json"] = json.dumps(eng, ensure_ascii=False, indent=1)
        out[GOLD_B4 / f"{name}.bundle-a4.txt"] = build_bundle(snap, eng, "b4")[0]
    return out


def main() -> int:
    check = "--check" in sys.argv
    golden_only = "--golden" in sys.argv
    b4_only = "--golden-b4" in sys.argv
    bad = 0
    for path, text in outputs().items():
        if golden_only and GOLD not in path.parents:
            continue
        if b4_only and GOLD_B4 not in path.parents:
            continue
        if not b4_only and not check and GOLD_B4 in path.parents:
            continue                                                    # a plain run or --golden never writes the b4 references
        if check:
            have = path.read_text(encoding="utf-8") if path.exists() else None
            if have != text:
                bad += 1
                print(f"DIFFERENT: {path.relative_to(REPO)}")
        else:
            path.parent.mkdir(parents=True, exist_ok=True)
            path.write_text(text, encoding="utf-8", newline="\n")
            print(f"wrote {path.relative_to(REPO)} ({len(text):,} chars)")
    if check:
        print("product files match the harness" if not bad else f"{bad} file(s) differ - run eval\\export_prompt.py and rebuild")
    return 1 if bad else 0


if __name__ == "__main__":
    sys.exit(main())
