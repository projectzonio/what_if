"""Pre-review gate wrapper for orchestrators: runs pool status, branch-scope, merge-tree,
verify-hygiene, check.ps1 (with TEMP/TMP/TMPDIR on D:) and prints the outbox tail.

Usage:
  python -X utf8 -I tools/review/orch-check.py <WI-0xx> [--worktree <path>] [--skip-check]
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
SCRIPT_ROOT = HERE.parents[1]


def find_main_checkout(repo_path: Path, runner=None) -> Path:
    """Return the main checkout root using git --git-common-dir."""
    if runner is None:
        res = subprocess.run(
            ["git", "-C", str(repo_path), "rev-parse", "--git-common-dir"],
            capture_output=True, text=True, encoding="utf-8", errors="replace",
        )
        if res.returncode == 0 and res.stdout.strip():
            common = Path(res.stdout.strip())
            if not common.is_absolute():
                common = (repo_path / common).resolve()
            else:
                common = common.resolve()
            return common.parent
    return repo_path


def resolve_worktree(ticket: str, worktree_arg: str | None, main_root: Path) -> Path:
    """Resolve the ticket worktree path without touching C:."""
    if worktree_arg:
        return Path(worktree_arg).resolve()
    if SCRIPT_ROOT.name == f"claude-{ticket}":
        return SCRIPT_ROOT
    candidate = main_root.parent / "what_if-worktrees" / f"claude-{ticket}"
    if candidate.exists():
        return candidate
    return SCRIPT_ROOT


def default_runner(cmd: list[str], cwd: Path, env: dict[str, str] | None = None) -> tuple[int, str, str]:
    res = subprocess.run(
        cmd, cwd=str(cwd), env=env,
        capture_output=True, text=True, encoding="utf-8", errors="replace",
    )
    return res.returncode, res.stdout or "", res.stderr or ""


def find_outbox(ticket: str, wt: Path, main_root: Path) -> Path | None:
    """Locate the ticket outbox from main task_pool.json or fallback glob."""
    pool_file = main_root / ".planning" / "what-if" / "task_pool.json"
    candidates: list[str] = []
    if pool_file.is_file():
        try:
            data = json.loads(pool_file.read_text(encoding="utf-8"))
            for task in data.get("tasks", []):
                if task.get("id") == ticket:
                    for ev in task.get("evidence") or []:
                        if "/outbox/" in ev.replace("\\", "/"):
                            candidates.append(ev)
                    disp = task.get("dispatch") or {}
                    job_id = disp.get("job_id")
                    agent = disp.get("agent") or task.get("preferred_agent") or "claude"
                    if job_id:
                        candidates.append(f"agent_pool/agents/{agent}/outbox/{job_id}.md")
                    break
        except (OSError, json.JSONDecodeError):
            pass

    for rel in candidates:
        for base in (wt, main_root):
            p = base / rel
            if p.is_file():
                return p

    for base in (wt, main_root):
        outboxes = sorted((base / "agent_pool" / "agents").glob(f"*/outbox/*_{ticket}.md"))
        if outboxes:
            return outboxes[-1]
    return None


def _detail_pool_status(ticket: str, out: str) -> str:
    for line in out.splitlines():
        if re.search(rf"\b{re.escape(ticket)}\b", line):
            return line.strip()[:48]
    return "ticket not in status"


def _detail_branch_scope(out: str) -> str:
    m = re.search(r"RESULT\s+\w+\s+(.*)", out)
    return m.group(1).strip()[:48] if m else "see log"


def _detail_hygiene(out: str) -> str:
    lines = [l.strip() for l in out.splitlines() if l.strip()]
    return lines[-1][:48] if lines else "ok"


def _detail_check(out: str) -> str:
    m = re.search(r"tests:\s*(\d+/\d+\s+runners\s+passed)", out)
    if m:
        return m.group(1)
    lines = [l.strip() for l in out.splitlines() if l.strip()]
    return lines[-1][:48] if lines else "ok"


def run_orch_check(
    ticket: str,
    wt: Path,
    main_root: Path,
    skip_check: bool = False,
    outbox_lines: int = 30,
    runner=None,
) -> tuple[int, str]:
    run_fn = runner or default_runner
    tmp_dir = wt / "artifacts" / "tmp"
    temp_sub = tmp_dir / "temp"
    temp_sub.mkdir(parents=True, exist_ok=True)
    log_path = tmp_dir / f"orch-check-{ticket}.log"

    brief_wt = wt / "agent_pool" / "shared" / "briefs" / f"{ticket}.md"
    brief_path = brief_wt if brief_wt.is_file() else (main_root / "agent_pool" / "shared" / "briefs" / f"{ticket}.md")

    branch = f"agent/claude/{ticket}"
    rc_b, out_b, _ = run_fn(["git", "-C", str(wt), "branch", "--show-current"], wt, None)
    if rc_b == 0 and out_b.strip():
        branch = out_b.strip()

    check_env = os.environ.copy()
    check_env["TEMP"] = str(temp_sub)
    check_env["TMP"] = str(temp_sub)
    check_env["TMPDIR"] = str(temp_sub)

    gates = [
        ("pool-status", [sys.executable, "-X", "utf8", str(main_root / "agent_pool" / "scripts" / "pool.py"), "status"], main_root, None),
        ("branch-scope", [sys.executable, "-X", "utf8", "-I", str(wt / "tools" / "review" / "branch-scope.py"), "--worktree", str(wt), "--brief", str(brief_path)], wt, None),
        ("merge-tree", ["git", "-C", str(main_root), "merge-tree", "--write-tree", "main", branch], main_root, None),
        ("verify-hygiene", ["powershell", "-NoProfile", "-ExecutionPolicy", "Bypass", "-File", str(wt / "scripts" / "verify-hygiene.ps1")], wt, None),
    ]
    if not skip_check:
        gates.append(
            ("check", ["powershell", "-NoProfile", "-ExecutionPolicy", "Bypass", "-File", str(wt / "scripts" / "check.ps1")], wt, check_env)
        )

    results = []
    log_sections = []
    for name, cmd, cwd, env in gates:
        rc, out, err = run_fn(cmd, cwd, env)
        status = "PASS" if rc == 0 else "FAIL"
        if name == "pool-status":
            detail = _detail_pool_status(ticket, out)
        elif name == "branch-scope":
            detail = _detail_branch_scope(out)
        elif name == "merge-tree":
            detail = f"clean ({out.strip()[:8]})" if rc == 0 else "conflict/error"
        elif name == "verify-hygiene":
            detail = _detail_hygiene(out)
        else:
            detail = _detail_check(out)
        results.append((name, status, rc, detail))
        log_sections.append(
            f"=== {name} (exit {rc}) ===\nCMD: {' '.join(cmd)}\nCWD: {cwd}\n"
            f"--- stdout ---\n{out}\n--- stderr ---\n{err}\n"
        )

    if skip_check:
        results.append(("check", "SKIP", 0, "--skip-check"))

    with io.open(log_path, "w", encoding="utf-8", newline="\n") as f:
        f.write("\n".join(log_sections))

    failed = [r for r in results if r[1] == "FAIL"]
    passed_count = sum(1 for r in results if r[1] == "PASS")
    active_count = sum(1 for r in results if r[1] != "SKIP")
    overall = "FAIL" if failed else "PASS"

    lines = [
        f"orch-check {ticket} | branch: {branch} | worktree: {wt}",
        f"{'Gate':<16} {'Status':<6} {'Exit':>4}  Detail",
        f"{'-'*16} {'-'*6} {'-'*4}  {'-'*32}",
    ]
    for name, status, rc, detail in results:
        lines.append(f"{name:<16} {status:<6} {rc:>4}  {detail}")
    lines.append(f"RESULT: {overall} ({passed_count}/{active_count} gates)")
    lines.append(f"Log: {log_path}")

    outbox = find_outbox(ticket, wt, main_root)
    if outbox and outbox_lines > 0:
        ob_lines = outbox.read_text(encoding="utf-8", errors="replace").splitlines()
        tail = ob_lines[-outbox_lines:]
        lines.append(f"--- Outbox tail ({outbox}, last {len(tail)}/{len(ob_lines)} lines) ---")
        lines.extend(tail)
    else:
        lines.append("--- Outbox: not found ---")

    return (1 if failed else 0), "\n".join(lines)


def main(argv: list[str] | None = None, runner=None) -> int:
    ap = argparse.ArgumentParser(description=__doc__.splitlines()[0])
    ap.add_argument("ticket", help="Ticket ID, e.g. WI-075")
    ap.add_argument("--worktree", help="Path to ticket worktree")
    ap.add_argument("--skip-check", action="store_true", help="Skip scripts/check.ps1")
    ap.add_argument("--outbox-lines", type=int, default=30, help="Lines of outbox tail to print")
    args = ap.parse_args(argv)

    main_root = find_main_checkout(SCRIPT_ROOT)
    wt = resolve_worktree(args.ticket, args.worktree, main_root)
    if not wt.is_dir():
        print(f"ERROR: worktree not found: {wt}", file=sys.stderr)
        return 2

    code, output = run_orch_check(
        args.ticket, wt, main_root,
        skip_check=args.skip_check,
        outbox_lines=args.outbox_lines,
        runner=runner,
    )
    print(output)
    return code


if __name__ == "__main__":
    sys.exit(main())
