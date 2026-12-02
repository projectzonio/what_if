"""Post-approve / end-of-batch knowledge gate wrapper.

Runs lint-wiki.js, build-rag-index.js, evaluate_rag.py, and with --end also
audit-memory-layer.py and trim-handover.py --check.

Usage:
  python -X utf8 -I tools/knowledge/wiki-rag-gate.py [--end] [--root <path>]
"""
import argparse
import io
import json
import os
import re
import subprocess
import sys
from pathlib import Path

HERE = Path(__file__).resolve().parent
DEFAULT_ROOT = HERE.parents[1]


def default_runner(cmd: list[str], cwd: Path, env: dict[str, str] | None = None) -> tuple[int, str, str]:
    res = subprocess.run(
        cmd, cwd=str(cwd), env=env,
        capture_output=True, text=True, encoding="utf-8", errors="replace",
    )
    return res.returncode, res.stdout or "", res.stderr or ""


def _detail_lint(out: str) -> str:
    m_fatal = re.search(r"fatal findings:\s*(\d+)", out)
    m_pages = re.search(r"(\d+)\s+pages checked", out)
    fatal = m_fatal.group(1) if m_fatal else "?"
    pages = m_pages.group(1) if m_pages else "?"
    return f"fatal={fatal}, pages={pages}"


def _detail_build(out: str) -> str:
    try:
        data = json.loads(out)
        s = data.get("summary", {})
        return f"chunks={s.get('chunks', '?')}, sources={s.get('sources', '?')}"
    except json.JSONDecodeError:
        m = re.search(r'"chunks":\s*(\d+)', out)
        return f"chunks={m.group(1)}" if m else "see log"


def _detail_eval(out: str) -> str:
    m = re.search(r"(\d+/\d+\s+pass,\s*\d+\s+fail[^\r\n]*)", out)
    if m:
        return m.group(1).strip()[:52]
    lines = [l.strip() for l in out.splitlines() if l.strip()]
    return lines[-1][:52] if lines else "see log"


def _detail_audit(out: str) -> str:
    m_verdict = re.search(r"memory-layer audit:\s*(\S+)", out)
    m_orch = re.search(r"orchestrator:\s*(\d+)\s*B", out)
    verdict = m_verdict.group(1) if m_verdict else "?"
    orch = f", orch={m_orch.group(1)}B" if m_orch else ""
    return f"{verdict}{orch}"


def _detail_trim(out: str) -> str:
    m_bytes = re.search(r"handover:\s*\d+\s*->\s*(\d+)\s+bytes\s+\(budget\s+(\d+)\)", out)
    m_pool = re.search(r"pool state:\s*(\S+)", out)
    if m_bytes:
        pool = m_pool.group(1) if m_pool else "?"
        return f"{m_bytes.group(1)}/{m_bytes.group(2)} B, pool={pool}"
    lines = [l.strip() for l in out.splitlines() if l.strip()]
    return lines[-1][:52] if lines else "see log"


def run_wiki_rag_gate(root: Path, end: bool = False, runner=None) -> tuple[int, str]:
    run_fn = runner or default_runner
    tmp_dir = root / "artifacts" / "tmp"
    temp_sub = tmp_dir / "temp"
    temp_sub.mkdir(parents=True, exist_ok=True)
    log_path = tmp_dir / "wiki-rag-gate.log"

    env = os.environ.copy()
    env["TEMP"] = str(temp_sub)
    env["TMP"] = str(temp_sub)
    env["TMPDIR"] = str(temp_sub)

    gates = [
        ("lint-wiki", ["node", str(root / "tools" / "knowledge" / "lint-wiki.js")]),
        ("build-rag-index", ["node", str(root / "tools" / "knowledge" / "build-rag-index.js")]),
        ("evaluate-rag", [sys.executable, "-X", "utf8", "-I", str(root / "tools" / "knowledge" / "evaluate_rag.py")]),
    ]
    if end:
        gates.extend([
            ("audit-memory", [sys.executable, "-X", "utf8", "-I", str(root / "tools" / "knowledge" / "audit-memory-layer.py")]),
            ("trim-handover", [sys.executable, "-X", "utf8", "-I", str(root / "tools" / "review" / "trim-handover.py"), "--check"]),
        ])

    parsers = {
        "lint-wiki": _detail_lint,
        "build-rag-index": _detail_build,
        "evaluate-rag": _detail_eval,
        "audit-memory": _detail_audit,
        "trim-handover": _detail_trim,
    }

    results = []
    log_sections = []
    for name, cmd in gates:
        rc, out, err = run_fn(cmd, root, env)
        status = "PASS" if rc == 0 else "FAIL"
        detail = parsers[name](out)
        results.append((name, status, rc, detail))
        log_sections.append(
            f"=== {name} (exit {rc}) ===\nCMD: {' '.join(cmd)}\nCWD: {root}\n"
            f"--- stdout ---\n{out}\n--- stderr ---\n{err}\n"
        )

    with io.open(log_path, "w", encoding="utf-8", newline="\n") as f:
        f.write("\n".join(log_sections))

    failed = [r for r in results if r[1] == "FAIL"]
    passed_count = sum(1 for r in results if r[1] == "PASS")
    overall = "FAIL" if failed else "PASS"

    lines = [
        f"wiki-rag-gate | mode: {'end' if end else 'batch'} | root: {root}",
        f"{'Gate':<16} {'Status':<6} {'Exit':>4}  Detail",
        f"{'-'*16} {'-'*6} {'-'*4}  {'-'*40}",
    ]
    for name, status, rc, detail in results:
        lines.append(f"{name:<16} {status:<6} {rc:>4}  {detail}")
    lines.append(f"RESULT: {overall} ({passed_count}/{len(results)} gates)")
    lines.append(f"Log: {log_path}")

    return (1 if failed else 0), "\n".join(lines)


def main(argv: list[str] | None = None, runner=None) -> int:
    ap = argparse.ArgumentParser(description=__doc__.splitlines()[0])
    ap.add_argument("--end", action="store_true", help="Also run audit-memory-layer.py and trim-handover.py --check")
    ap.add_argument("--root", help="Repository root (default: script repo root)")
    args = ap.parse_args(argv)

    root = Path(args.root).resolve() if args.root else DEFAULT_ROOT
    if not root.is_dir():
        print(f"ERROR: root not found: {root}", file=sys.stderr)
        return 2

    code, output = run_wiki_rag_gate(root, end=args.end, runner=runner)
    print(output)
    return code


if __name__ == "__main__":
    sys.exit(main())
