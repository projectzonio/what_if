# Memory — claude (WI-022)

- **Date:** 2026-11-25
- **Job ID:** `20261125T062430830293Z_WI-022`
- **Branch / worktree:** `agent/claude/WI-022` / `D:\workspace\what_if-worktrees\claude-WI-022`
- **Objective:** Rework 1 of Rust vs C# core A/B test harness (`experiments/core-lang-ab/`) without full measurement run.
- **Verified state:**
  - `normalize` isolated from sector physics; `cell_*`, `local_*`, and `Snapshot` included in checksum; `workload_start`/`workload_end` added (`ticks=120, worlds=2` keeps `out_of_sector <= 1%`).
  - Pre-allocated per-tick/per-frame timing arrays; S2 uses `GCHandle(..., Pinned)` + `IntPtr` and `frames_per_rep=100000`; K1 uses `black_box(dt)` inside loop; affinity `0x4` and `HIGH_PRIORITY_CLASS` enforced and verified across all child processes (`AbGen.Cs` via SHM, `mono_host` via Win32).
  - `run_ab.py --check-only`, `run_ab.py --smoke`, `scripts/check.ps1`, and `scripts/verify-hygiene.ps1` exit 0. Full benchmark and `--measure-build` intentionally unmeasured in this round.
