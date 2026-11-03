# Agent port (RG-124, ADR-033)

A live local command channel into the running KN5 test player: look → act → look in **one** process, instead of one player
launch per question. Tool for AI agents (no user rides). No MCP, no TCP/UDP, no `eval`: a fixed command table, JSON in → JSON out.

## Start a player with the port

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File tools/kn5-unity/run-kn5.ps1 -Mode stream -WorldGen -Series agent1 `
  -ReportDir artifacts/agent-port/agent1 -Windowed -Resolution 1280x720 -NoSummary -TimeoutS 1800 `
  -PlayerExtra "--stream-run agent --agent-port --worldgen-seed 1"
```

- Launch it **non-blocking** (`run_in_background`, or `subprocess.Popen` as `demo-loop.py` does); `run-kn5.ps1` takes the notebook slot itself (ADR-028: wait, never ask).
- `--stream-run agent`: the car is parked at the route start, no PathBot, no input controller, chase camera; the run ends on `quit`
  (or `--kn5-seconds <s>`; `-TimeoutS` of run-kn5 kills the player). It needs `--agent-port`.
- `--agent-port` also works with the other stream run kinds (`manual`, `fly`, ...): `state`/`tree`/`shot`/`log`/`set` work, `drive` does not
  (the input controller / PathBot owns the input), `quit` only in `manual`.
- Always pass `-NoSummary` for an agent run: `run-kn5.ps1` treats every stream run other than `manual|none` as a bench run and would
  otherwise run `summarize.py` on a frame CSV the agent run does not write.
- Options: `--agent-port-transport auto|pipe|mailbox` (default `auto` = pipe, mailbox if the pipe cannot be created), `--agent-port-per-frame <n>`
  (requests executed per frame, default 4).
- The port opens after the world is generated and the start sectors are loaded (seed 1: ~40-60 s). Wait for `<ReportDir>/agent-port.json`.
- A `NIGHTRACER_RETAIL` build compiles the port out; `--agent-port` is refused there (exit 2).

## Client: `nr.py`

```powershell
python -X utf8 -I tools/agent-port/nr.py --report-dir artifacts/agent-port/agent1 state
python -X utf8 -I tools/agent-port/nr.py --report-dir artifacts/agent-port/agent1 --pretty teleport node:945
"state`nteleport spawn:tunnel`nshot t1" | python -X utf8 -I tools/agent-port/nr.py --report-dir artifacts/agent-port/agent1 --session
```

- Exit codes: **0** ok, **1** the command answered `{"ok": false, "error": ...}` (in `--session`: any of them), **2** no port
  (no `agent-port.json` = not started with `--agent-port`, not ready yet, or already finished; or the endpoint does not answer).
- One answer = one JSON line (`--pretty` indents). Every answer has `id`, `ok`, `cmd`, `exec_ms` (main-thread time incl. waiting for
  long commands); errors have `error`.
- `--session`: one connection, commands from stdin, one per line (`cmd arg arg` with shell quoting, or `{"cmd": ..., "args": [...]}`), `#` comments.
- In Python import it by path (works under `-I`): `spec_from_file_location("nr", "tools/agent-port/nr.py")`, then
  `with nr.Port(report_dir) as p: p.call("state")` -> dict; `p.last_rtt_ms` is the last round trip.
- The pipe serves **one client at a time**. Close a session before running a one-shot `nr.py` (it waits `--connect-timeout`, default 5 s, then exit 2).
- Long commands (`teleport`, `drive`, `wait`, `shot`) answer when they end; `--timeout` (default 180 s) bounds the wait.

## Commands

| command | answer (besides id/ok/cmd/exec_ms) | example |
| --- | --- | --- |
| `help` | `commands[]` (name, usage, help), `set_keys`, `spawn_names`, `protocol` | `nr.py ... help` |
| `state` | `state` (below) | `nr.py ... state` |
| `tree [path] [--depth n] [--components] [--max-nodes n] [--max-bytes n]` | `path`, `tree` (nested `name`, `active`, `children`, `pos` for levels <= 1, `comps` with `--components`, `kids`), `nodes`, `truncated` | `nr.py ... tree /StreamedSectors --depth 1` |
| `teleport x,y,z[,yawDeg]` \| `node:<id>` \| `spawn:<name>` `[--settle s]` | `target`, `target_pos`, `target_yaw`, `applied`, `settled`, `settle_s`, `dxz_m`, `dy_m` (car y - node / spawn height), `state` | `nr.py ... teleport node:945` |
| `drive <throttle> <steer> <brake> <seconds>` | `driven_s`, `cancelled`, `state` | `nr.py ... drive 0.6 0 0 5` |
| `stop` | `cancelled` (`"drive"` or null), `state` | `nr.py ... stop` |
| `wait <seconds>` | `waited_s`, `state` | `nr.py ... wait 2` |
| `shot <name> [x,y,z,yaw,pitch] [--size WxH]` | `file` (PNG path), `width`, `height`, `bytes`, `pose_pos` / `cam_pos` | `nr.py ... shot over-portal 120,90,-40,35,20` |
| `set <key> <value>` | `key`, `value` | `nr.py ... set timescale 0.5` |
| `get [key]` | `key`+`value`, or `values{}` | `nr.py ... get` |
| `log [n]` | `lines[]` (`t`, `level`, `text`), last n (default 20, max 500) | `nr.py ... log 50` |
| `quit` | `finishing`; the report is written, the player exits | `nr.py ... quit` |

Details:

- **state** (< 2 kB): `t` (s since start), `frame`, `run`; `car` {`pos` [x,y,z], `yaw` deg, `speed_kmh`, `gear`, `rpm` (null if the plugin
  has no telemetry), `wheels` (in contact), `input` [throttle, steer, brake]} or null; `cam` {`pos`, `yaw`, `pitch`, `mode`};
  `surface` {`kind` road|ground|tunnel|viaduct|other|none, `collider`, `below_m`} (ray down from the car, or the camera without a car;
  `road` on a tunnel / bridge edge is reported as `tunnel` / `viaduct`); `wg` {`node` {id, kind, d_m, y, layer}, `edge` {id, a, b, s_m from node a,
  len_m, span, class, layer, d_m}} on worldgen maps; `sectors` {`loaded`, `cell` (planner car cell), `cells` (first 48)}; `fps` {`p50_ms`,
  `p95_ms`, `fps`, `frames`} over the last 2 s; `log` {`errors`, `exceptions`, `warnings`} **since the previous state**; `paused`, `timescale`,
  `fps_cap`, `busy` (running long command).
- **teleport** streams the destination first (sectors + colliders, lamps, far ring), stops a drive, zero input, then
  `adapter.RequestTeleport` (the car is placed 0.3 m above the target). It answers when the car settled (|v| < 0.3 m/s, >= 3 wheels in
  contact for 0.3 s) or after `--settle` (default 5 s, `settled: false`). `node:<id>` faces along the node's first incident edge;
  `spawn:` names: `start` (route start of this run) and the worldgen features `bridge|interchange|t-junction|x-junction|city|village|viaduct|tunnel`
  (the same rules as `--worldgen-spawn`). Refused while paused.
- **drive** holds the input for the given **game** seconds (timescale applies), then zero input. Only in `--stream-run agent`. `stop` is taken
  even while a drive runs (every other request waits in order until the long command ends).
- **shot** without a pose renders the current camera at the end of the frame; with a pose (`yaw` deg, `pitch` deg, + = down) it detaches the
  camera rig, streams the sectors at the pose, renders, then puts the camera back. Files: `<ReportDir>/agent-shots/<name>.png` (outside Git).
  Read them with the Read tool.
- **set / get** table: `timescale` 0.05..10; `paused` true|false (timescale 0, the previous timescale comes back); `fps-cap` `vsync` | `0`
  (uncapped) | 10..240; `camera` `chase` | `bumper` | `free` (free = rig detached, the camera stays where it is). Anything else is refused.
- **tree** paths are exact GameObject names separated by `/` (`/` = scene roots). Roots of a worldgen agent run (seed 1): `Kn5Test`,
  `Main Camera`, `Sun`, `StreamedSectors` (~540 children: `Sector x,z` with `Ground`, `Road`, `Tunnel`, `TunnelLamps`, `Viaduct`, plus
  `Far x,z` far-ring chunks and `TunnelLight n`), the car `nr-placeholder-car` (body LODs, wheels). `tree / --depth 2` = ~550 nodes / ~60 kB.
  Budget default 2000 nodes / 200 kB of output; beyond it `ok: true` with `truncated: true`.

## Wire protocol (for other clients)

`<ReportDir>/agent-port.json`: `{"protocol":1,"transport":"pipe"|"mailbox","endpoint":...,"token":...,"pid":...,"run":...,"pipe_spike":...}`;
removed when the run finishes. Request = one UTF-8 JSON line `{"id": n, "token": "...", "cmd": "...", "args": ["..."]}` (args are strings,
max 64 kB). Answer = one JSON line.

- **pipe**: `\\.\pipe\nightracer-agent-<pid>`, byte mode, `\n`-terminated lines both ways, one client at a time (a new instance after each disconnect).
- **mailbox** (fallback): `<ReportDir>/agent-port/`; write `cmd-<id>.json.tmp`, rename to `cmd-<id>.json` (`id` = `[A-Za-z0-9_-]{1,64}`);
  the player answers `res-<id>.json` the same way (tmp + rename), polled once per frame. Delete the answer after reading.
- A wrong token answers `{"ok": false, "error": "bad token ..."}`. The token keeps other local processes out of a running player; the pipe
  has the default pipe ACL (no TCP surface at all).

## Threading and cost

The transport thread only moves bytes; parsing and execution run on the main thread in `AgentPort.Update`, at most `--agent-port-per-frame`
requests per frame, so every Unity API call is safe. Long commands are coroutines. The port measures its own idle `Update` cost and writes it
into the run report notes (`agent port: ... idle Update cost ...`).

## Proof and measurements

- `python -X utf8 -I tools/agent-port/demo-loop.py [--rtt 200] [--negatives]` — starts the player (seed 1, agent run), runs
  state → teleport node:945 → state → drive 0.6 0 0 5 → state → shot portal-945 → tree / --depth 2 → quit, exit 0 when every step answered
  ok and the teleport checks hold; transcript JSON (token redacted) into `--out`.
- `python -X utf8 -I tools/agent-port/idle-cost.py [--pairs 2]` — fly runs with / without `--agent-port` (ABBA), frame p95 per pair, plus
  the "without the flag nothing listens" check (no info file, no mailbox folder, no `nightracer-agent-*` pipe, `nr.py` exit 2).
- `python -X utf8 -I tools/agent-port/test_nr.py` — client framing unit tests (no Unity).

## Code

`engine-unity/NightRacer/Assets/Scripts/Runtime/AgentPort/`: `AgentPort.cs` (component, queue, log/fps rings, host interface),
`AgentTransport.cs` (pipe thread, mailbox), `AgentCommands.cs` (the command table, worldgen nearest node/edge index), `AgentJson.cs`
(request DTO, JSON writer), `Kn5TestRunner.AgentPort.cs` (the runner as host, `--stream-run agent`, retail stubs).
