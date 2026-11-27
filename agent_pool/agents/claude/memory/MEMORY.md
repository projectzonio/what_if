# Memory — claude (WI-036)

- **Date:** 2026-11-27
- **Job ID:** `20261127T120643256028Z_WI-036`
- **Branch / worktree:** `agent/claude/WI-036` / `D:\workspace\what_if-worktrees\claude-WI-036`
- **Objective:** Rebuild `fw_twin_grow_led_v4_candidate.exe` and `fw_twin_weather_candidate.exe` in `zonio_app` and run live `ab_wi036_live` A/B measurement.
- **Verified state:**
  - `fw_twin_weather_candidate.exe` rebuilt (`exit 0`, `651776` B, SHA-256 `AB9E8038EF98AB20B572D91C7C0DF2AE5071B810ED15CC8A57CB635212816780`).
  - `build_grow_led_v4.ps1` failed (`exit 1`, `LNK1120`: 6 unresolved `Preferences::*` symbols from `zrt_board_esp32.obj` because `arduino_shim\src\Preferences.cpp` is missing in `$GroupMain` of tracked `fw_twin_cpp/build_grow_led_v4.ps1`).
  - `zonio_app` and `zonio_app/simulace` tracked trees remain clean; no `git push`.
- **Next step:** Await orchestrator/user decision on adding `arduino_shim\src\Preferences.cpp` to `build_grow_led_v4.ps1`, then rebuild `fw_twin_grow_led_v4_candidate.exe` and run `ab_wi036_live`.
