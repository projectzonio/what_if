# What If (Planetary Engine) — agent instructions

Read `README.md`, `.planning/what-if/README.md`, `.planning/what-if/docs/decisions.md` (process rules PD-xxx: each rule is written there once, everything else points to it), `agent_pool/README.md`, your current ticket and its brief in `agent_pool/shared/briefs/`. Workflow origin: race_game (2026-11-16); the NightRacer game itself is not part of this repo.

## Scope and ownership

- What If = one persistent physical universe (surface of a planet to interplanetary space), architecture "Planetary Engine" W01–W10. Working stack from `research/gpt/final_for_orchestrator.md`: Rust (authoritative runtime), Node.js (control plane), Unity (client only, never authority), Python (scientific/validation tools). The C# planetary engine and world generator in `src/WhatIf.*` were built in race_game as the What If test bed and are the starting code here; the language of the authoritative core is **Rust** (D-018). The A/B test WI-022 against C# (user 2026-11-25, D-031; "c++" in the user's words was not literal, C++ is not a candidate) measured no overhead, so Rust stays (D-032, `experiments/core-lang-ab/RESULTS.md`); do not discuss or ask again. This existing C# code is not ported in Stage 1 (D-030): one C# generator runs server-side on demand, Rust consumes versioned sectors by hash; do not rewrite it (`decisions/ADR/ADR-016-planet-core-language.md`).
- **Sources:** PD-002 — only `research/gpt/` is valid, read from the end; GPT output is a proposal, ADRs are `Accepted` only after the user decided.
- Documents in `research/**` originals and supplements are not rewritten. Integration goes into new files (`architecture/`, `integration/`, `decisions/`).
- Claude Opus orchestrates (skill `wi-orchestrator`): plan, briefs, pool tooling, docs, verification, integration. Workers own focused work through tickets. Model and budget (orchestrator vs. workers): PD-004; subagents: PD-008 (orchestration runs directly, none); outcome test for feature/integration tickets: PD-009. Runner (Claude Code or agy) is picked by the pipeline from current limits: `.claude/skills/wi-orchestrator/references/runner-agy.md` § Kdo volí runner. A newer user instruction wins over an older one on the same matter (header of `decisions.md`).
- Worker launch preference (race_game, user 2026-10-10, unchanged): the user starts Claude manually (or the pool-supervisor does, see skill `watch-the-watcher`). The orchestrator prepares briefs, reservations and worktrees but does not launch workers unless the user asks. Queueing a ticket alone does not authorize launch.
- Do not start the next ticket implicitly. Only claim a queued ready task; no dependency bypass. Hold mechanism for new functional tickets: PD-010 (hold ACTIVE again since 2026-12-06 — user: lift on 2026-12-05 was premature, memory layer has gaps).
- Autonomy: PD-001 — routine steps are not confirmed; what belongs to the user is listed there and collected in one block at the end of the session.
- Before any implementation report `git status --short`, branch/worktree and existing dirty state. One branch/worktree per worker (`D:\workspace\what_if-worktrees\claude-WI-xxx`, branch `agent/claude/WI-xxx`), disjoint write paths from the brief. Capacity: PD-005. External workers (ChatGPT etc.): PD-006.
- Never invent numbers. Every value in the research documents (time quantum, 2^15 m cell, frequencies, budgets) is "návrh, nezměřeno" until a benchmark gate measured it.
- **Disk C: write nothing and delete nothing (PD-007).** Scratch in the git-ignored `<worktree>/artifacts/tmp/`; for builds and tests set `TEMP`/`TMP`/`TMPDIR` of that one process to `<worktree>/artifacts/tmp/temp`.
- Shared data (CC0 textures/models, OSM/DEM): ADR-018 — one store outside both repos, `D:/workspace/shared-assets`; provenance (`assets/thirdparty/<id>/manifest.json`, licence evidence) stays in this repo. Never hard-code a path into `D:/workspace/race_game`.
- New dependencies and toolchain versions need actual tool/version evidence (dotnet SDK pinned by `global.json`, cargo available, Python 3.13, Node 22).

## Knowledge layer (first step before reading the tree)

- `node tools/knowledge/rag-query.js --query "<topic, ID (PE-/INT-/C-/OQ-/WI-), contract or file>"` finds docs, briefs, reviews, wiki, research and code; it rebuilds a stale index itself. A hit is navigation: open the cited `path:lines`. Ticket status comes live from the main checkout's `task_pool.json`.
- Project skills (tested procedure + traps): `.claude/skills/` — `wi-orchestrator`, `wi-worker`, `wi-knowledge`, `wi-cleanup`; registry `wiki/entity/agent-skills.md`. `rag-query.js` prints *Skill cards* for the query: load the carded skill before acting (agy sees them through `.agents/skills.json`; otherwise read its `SKILL.md`). Pool supervision: skill `watch-the-watcher` (in `D:/workspace/.claude/skills`).
- After changing `wiki/`: `node tools/knowledge/lint-wiki.js` (0 fatal); retrieval regression: `python -X utf8 tools/knowledge/evaluate_rag.py`.
- Memory layer (this file, skills, READMEs, PD-xxx): one owner per rule, registry `tools/knowledge/memory-rules.v1.json`, audit `python -X utf8 tools/knowledge/audit-memory-layer.py` (skill `wi-cleanup`).
- Harness traps measured over all race_game sessions: `wiki/concept/agent-harness-traps.md` (above all: files over ~6 kB with the file-write tool, never a shell heredoc). Runner-specific how-to: `.claude/skills/wi-orchestrator/references/runner-claude.md`, `runner-agy.md`.
- Occasional Zonio tools are used in place, never copied: `wiki/concept/external-tools-zonio.md`. Zonio pool/handoff conventions do not apply here.

## Pool protocol

- `.planning/what-if/task_pool.json` is canonical for task and dispatch state; task Markdown, `TASKS.md`, inbox/job headers, state JSON and `_pool.md` are derived projections (`pool.py render`). Never maintain ticket status in Markdown. Direct JSON edits of scope/dependencies: `pool.py validate` + `render` immediately, and update the brief.
- Mutate only via `python -X utf8 agent_pool/scripts/pool.py` (exclusive lock); lifecycle and commands: `agent_pool/README.md`.
- Evidence belongs in `agent_pool/agents/<agent>/{outbox,logs}` or project docs: exact commands/exit codes, changed files, failures, next action. Never copy tokens, credentials or raw environment secrets.
- Keep durable memory in `agent_pool/agents/<agent>/memory/MEMORY.md`, especially before long waits: job ID, objective, verified state, next command.
- Completion of a job is only a handoff: the task stays `review` until the orchestrator verifies all acceptance. Failures are reported as failures; missing measurements stay "unmeasured".
