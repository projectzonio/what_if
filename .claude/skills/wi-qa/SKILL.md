---
name: wi-qa
description: What If outcome QA for the Workshop (Dílna) and every feature ticket with a player-visible result - run the lab (run-lab.ps1), let the oracle walk the player's path (real UI clicks, unlocked cursor, raycast), read PASS / FAIL / INVALID RUN with screenshot and logs, write acceptance that a reviewer can run himself (PD-009). Use for "otestuj Dílnu", "oracle", "run-lab", "lab běh", "akce cestou hráče", "acceptance pro herní ticket", "review herního ticketu", "mock-zelený", "INVALID RUN", "logy serveru/klienta".
---

# Outcome QA in the Workshop (WI-055)

Why: WI-038..053 passed compile, perf and scripted API checks while a real player could not create a single unit (player.log 2026-11-28: zero POSTs from the UI; automation called `Boot.Zonio.CreateUnit` directly, the cursor stayed locked, nothing was logged). Rule source: PD-009 in `.planning/what-if/docs/decisions.md`. Method (read in place, never copy): Zonio `D:/workspace/zonio_app/.claude/skills/test-the-test/SKILL.md` and `D:/workspace/zonio_app/wiki/concept/live-twin-outcome-oracle.md`.

## Three results, not two
- **PASS** - every step ok AND the evidence exists (final screenshot, UI log, server request log) AND the logs back it (a click line per click step, a server POST line when the client posted).
- **FAIL** - the subject was reproduced and did not work: a click was blocked (locked cursor, covered, not interactable, off-screen) or an expectation was not met in time.
- **INVALID RUN** - the precondition was not reproduced: no server, Reality 1 off, upstream not `live`, `canAssemble=false`, scenario unreadable, client crashed/timed out, evidence missing. Never report it as PASS, never "almost PASS".
- **Mock-green is not live.** `-Upstream mock` proves the client/server path only; a feature that talks to Zonio needs `-Upstream viz` or `zonio`. Say which upstream a result came from.

## Procedure: preflight -> liveness -> outcome
1. **Preflight** (seconds): `powershell -NoProfile -ExecutionPolicy Bypass -File tools/whatif-workshop/run-lab.ps1 -DryRun [-Upstream viz] [-Oracle <scenario>]` prints every port, path and command. Client built? (`tools/whatif-workshop/build-client.ps1`; after it `git checkout -- engine-unity/WhatIf/Assets/Scenes/Workshop.unity` if the build rewrote the scene). Ports: one `-VizPort` (default 4175) goes to the upstream AND the server; Workshop server `-ServerPort` 5280; Zonio app 3000.
2. **Liveness**: the scenario's `waitReady` step + `requires` (`reality1`, `upstreamLive`, `canAssemble`) turn a dead stack into INVALID RUN with the reason.
3. **Outcome**: `run-lab.ps1 -Upstream viz -Oracle tools/whatif-workshop/oracle/console-basic.json` (run it with the runner's background mode; a run is ~1-3 min). Result: `artifacts/workshop-lab/runs/<runId>/oracle-result.json`, exit 0/1/3.
4. **Prove the oracle can fail** once per new scenario: `-OracleMutant create-no-listener` (WI-056: the console spawn handler swallows the command, no POST, no answer; alias `spawn-broken`) and `-OracleMutant cover-build-panel` (invisible blocker over the screen, click on the popup "covered"; alias `cover-popup`) must give FAIL; `-Upstream none` must give INVALID RUN.

The reviewer runs the oracle himself (or through subagent `wi-qa-run`, `.claude/agents/wi-qa-run.md`: it runs and reports, it never approves - PD-008). A worker's "PASS" in an outbox is a claim until the reviewer's own run reproduces it.

## Scenario format (`tools/whatif-workshop/oracle/*.json`, client: `WorkshopAutomation.cs` region "WI-055 outcome oracle")
`{ "schema":"wi055-oracle-1", "name", "description", "timeoutS", "requires":[...], "steps":[...] }`. Steps:
- `waitReady {timeoutS}` - server Ready, Zonio probed, `requires` met (else INVALID); then the baseline (units, links) and the mutant are taken.
- `cursor {action: unlock|lock}` - the effect of Tab. The client starts in player mode: cursor locked, input on.
- `click {path, nth, expectBlocked}` - Button whose hierarchy path ends with `path` (`nth` 1-based in hierarchy order when ambiguous, 0 = must be unique). Passes only if interactable, cursor unlocked, centre on screen and `EventSystem.RaycastAll` at the centre hits this button first; then the input module's down/up/click sequence is sent. `expectBlocked: true` = negative control (must be refused).
- `key {key, expectBlocked}` (WI-056) - one key to the console through `ConsoleView.HandleKey`, the same entry as the keyboard (Return, Escape, F1, UpArrow, DownArrow, PageUp, PageDown); `type {text}` - text into the console input line (console must be open; `{lastUnit} {prevUnit} {lastLink} {lastSlot}` = ids from the previous answer); `teleport {x,z,yaw,pitch}` - player to a spot for a screenshot. Console scenarios: `tools/whatif-workshop/oracle/console-*.json` (the right-hand panels no longer exist). Caveat: `-Upstream none` always gives INVALID RUN in `lab-oracle.ps1`, also with `-Mode reality2` (use `-Upstream viz`, the server ignores it).
- `expect {timeoutS, checks[]}` - polled every 0.25 s. Check = `key op value`, op `= != >= <= ~`(contains). Keys: `unitsDelta linksDelta units links` (vs. baseline), `requestStatus requestOperation requestErrorCode` (only a request newer than the last click), `lastPostStatus postsSinceClick`, `serverLog~` / `uiLog~` (only lines written since the last click), `text(<path>)~`, `cursor`, `connection`, `canAssemble`, `reality1`, `lastCommandError`; console (WI-056): `consoleOpen popupOpen popupTitle~ popup~ chat~ inputText consolePending commands`.
- `wait {timeoutS}`, `screenshot {name}`; the final `oracle-final.png` is always taken, also on FAIL.

## Acceptance template for a feature ticket (PD-009)
"Player action -> observable result -> evidence": e.g. *In Reality 1 with `-Upstream viz`, a scenario in `tools/whatif-workshop/oracle/` named after the feature clicks <button path> with an unlocked cursor; within N s <check>; `oracle-result.json` = PASS with screenshot and both logs; the same scenario with a mutant = FAIL and with `-Upstream none` = INVALID RUN. Run: run-lab.ps1 -Upstream viz -Oracle <that scenario>.* Timeouts in checks follow the numbers rule of `AGENTS.md`.

## Logging convention (Workshop, from Zonio `D:/workspace/zonio_app/vanilla_v1.11/doc_23_12_25/debug/README.md`, user "konzoli, logy a komentáře jako součást kódu")
One line = `<UTC ISO ms> <LEVEL> <category> <text>`, same shape on server (`src/WhatIf.Workshop.Server/RequestLog.cs` -> `server-requests.log`, categories `http srv dash`) and client (`WorkshopUiLog.cs` -> `<player log name>.ui.log`, categories `ui http req cursor url oracle game unity`). Debug output is not deleted when it gets noisy: it moves to level DEBUG behind the switch (`--log-level` server, `--workshop-log-level` client). A non-obvious log line gets a comment saying why it exists. Logs live in the run directory on D:, never in `Application.persistentDataPath` (C:, PD-007). Keep field order stable: the oracle parses it.

## Traps
- A click that "works" from code (`Boot.Zonio.CreateUnit`) proves nothing about the button. Only `click` steps count.
- `-Upstream none` refuses to start when something listens on `-VizPort` (the run would not be "without upstream").
- `mock-zonio-upstream.mjs` reads its port only from `MOCK_ZONIO_PORT` (line 4); run-lab sets it.
- Windows: a TCP connect to a closed loopback port answers as `timeout` after ~2 s, not "refused" (measured in the server tests, WI-055).
- Měření/oracle na buildu bez shodného otisku (`whatif-build-stamp.json`) = INVALID RUN; `-AllowStaleBuild` jen pro diagnózu, nikdy jako důkaz acceptance (WI-073).
