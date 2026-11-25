# Memory — claude (WI-022)

- **Date:** 2026-11-25
- **Job ID:** `20261125T062430830293Z_WI-022`
- **Branch / worktree:** `agent/claude/WI-022` / `D:\workspace\what_if-worktrees\claude-WI-022`
- **Objective:** A/B benchmark Rust vs C# (`experiments/core-lang-ab/`).
- **Verified state:**
  - Rust (`ab_server.exe`, `ab_core.dll`, `mono_host.exe`), C# (`WhatIf.Core.Cs.dll`, `AbGen.Cs.exe`, `AbServer.Cs.exe`), and Mono (`AbMonoClient.exe`) all build cleanly.
  - Checksums for S1a, S1b, S2, K1, K2, K3, K4, K6 match **bit-for-bit** between Rust and C#.
  - Waiting to measure because `WI-017` is `in_progress` and `D:\workspace\race_game\.git\nightracer-slot.lock` is present.
- **Next command (once WI-017 is in review/done and locks are gone):**
  - `python -X utf8 experiments/core-lang-ab/run_ab.py`
