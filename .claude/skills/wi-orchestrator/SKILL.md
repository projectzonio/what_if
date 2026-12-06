---
name: wi-orchestrator
description: What If orchestrator loop (převzato z race_game rg-orchestrator, ADR-028) - take over orchestration, review a ticket in review, merge, approve, release the next tickets with start prompts, rewrite the handover, process GPT/external research; works directly, no subagents (PD-008). Use for "převezmi orchestraci", "WI-0xx je ready k review", "uvolni tickety", "připrav startovací prompty", "rework WI-0xx", "zpracuj GPT výstup".
---

# What If orchestrator — tested loop

Rules: `AGENTS.md`, `.planning/what-if/docs/decisions.md` (PD-xxx, one owner per rule), `agent_pool/README.md`. Origin and history of the loop: `wiki/concept/orchestration-workflow.md`. Runner-specific how-to (tool names, background runs, waiting): `references/runner-claude.md`, `references/runner-agy.md`. Runner (Claude Code / agy): the pipeline picks it from current limits; when to force one: `references/runner-agy.md` § Kdo volí runner. Acceptance is evidence in documents and tests; a ticket that changes player-visible behaviour or the Zonio integration also needs an outcome test the reviewer runs (PD-009; procedure: skill `wi-qa`).

## Role (user, 2026-10-28)
"Váš úkol je workerům pomoct, připravit úkol a potom zkontrolovat." The orchestrator is not a relay that turns a FAIL into a `## Rework N`.
- **Prepare:** pick the simplest mechanism that meets the acceptance before the worker starts; size the brief to the estimate; write the brief as current state + accepted verdicts + task.
- **Help:** treat "Limits", "Decisions for you" and "not measured" in every outbox as review findings and answer them. On a FAIL diagnose the root cause (document, code, log) and hand the worker a concrete design.
- **Check:** verify independently — open at least 5 cited `path:lines` per research deliverable and compare with the source; a research claim without a source is a finding; an unmeasured number presented as fact is a finding (AGENTS.md).
- **Step back at the second rework** of the same ticket: change the mechanism, do not patch the same approach again.

## What If specifics
- Sources: PD-002 (only `research/gpt/`, read from the end). GPT output is a proposal; ADR status `Accepted` only after the user decided (`decisions/USER_DECISIONS.md`).
- External GPT output enters through intake only (PD-006): the orchestrator copies it into `research/gpt/`, cleans UI junk with `python` one-offs and commits it as its own commit.
- Model: PD-004 (orchestration runs directly on Opus; workers per ticket). Subagents: none in orchestration (PD-008).
- `src/WhatIf.*` (planet engine, world generator) came from race_game: wiki `wiki/entity/what-if-planet-*.md`, history `.planning/what-if/docs/race_game-lane-history/`.

## 0. Takeover (≤ 5 tool calls)
1. `python -X utf8 agent_pool/scripts/pool.py status` and `pool.py next`.
2. Read `agent_pool/shared/orchestrator-state.md` (`## Resume here`, decisions inbox) and the newest dated sections of the active briefs.
3. Only when the handover is missing or contradicted: find the last orchestrator session with `node tools/knowledge/export-sessions.js` (skill `wi-knowledge`).
4. `python -X utf8 tools/knowledge/audit-memory-layer.py`: FAIL → skill `wi-cleanup` (or a follow-up when it is not quick).

## No subagents (PD-008)
Orchestration works directly: reads, audits, claim checks and oracle runs happen in this session (PD-008, effective 2026-12-03; parallel subagents cost more than a direct run). Deeper research or repo-writing work goes through a ticket. Workers run as their own sessions; a subagent as a worker died on session limits with unknown results (race_game 2026-10-21).

## 1. Review one ticket
1. Pre-review gates: `python -X utf8 -I tools/review/orch-check.py WI-0xx --worktree <wt>` (runs `pool.py status`, `branch-scope.py`, `git merge-tree --write-tree main agent/claude/WI-0xx`, `verify-hygiene.ps1`, `check.ps1` with `TEMP`/`TMP`/`TMPDIR` on D:, and prints the outbox tail; full log in `<worktree>/artifacts/tmp/orch-check-WI-0xx.log`; expected scope noise: pool projections, worker `MEMORY.md`, outbox; usual merge-tree conflict: `agent_pool/agents/claude/memory/MEMORY.md` -> keep both sides). Read the outbox (its first line names the runner): failures must be reported as failures. Outcome test (PD-009): run it yourself, whichever runner did the ticket; numbers from the worker's log are not a review (the WI-030..053 gap, `research/claude/env-gaps-20261129.md` §2).
2. OK -> merge (`--no-ff`), write `agent_pool/shared/reviews/WI-0xx.md` from `pool.py review-template WI-0xx` (one `## Acceptance` row per criterion, `PASS`/`FAIL`/`NEMĚŘENO VÝJIMKA:`/`VÝJIMKA:` + evidence), `pool.py approve WI-0xx --reviewer claude-opus-orchestrator --evidence agent_pool/shared/reviews/WI-0xx.md` (review = first `--evidence`; approve refuses a FAIL, a missing row or an unmeasured row without an exception: `agent_pool/README.md`).
3. Never approve a ticket whose output you edited yourself beyond the merge (send it back).
4. **Knowledge update (the graph is the point):** after each ticket make sure a wiki page exists for each area touched and its `sources:` list the current files, with `[[wikilinks]]` both ways, `index.md` line, `log.md` entry, and a case in `rag-evaluation.v1.json`. Run `python -X utf8 -I tools/knowledge/wiki-rag-gate.py` **once at the end of the batch** (not after every single ticket); check `rag-query.js --query "<an owned path>" --top 8` returns the page under Graph neighbors.

## 2. Release next tickets (do not ask "mám připravit?")
0. **Hold (PD-010; ACTIVE again since 2026-12-06 — lifted 2026-12-05 (D-051), reinstated by the user as premature):** if a hold is set, `next` says HOLD and `queue`/`handoff` refuse a held ticket; this also applies when the supervisor asks to fill capacity. Never remove `execution_policy.hold` without the user's release recorded in PD-010.
1. `pool.py next` -> START/WAIT/HOLD (capacity: PD-005, `next` counts it). Do not list the shared `agent_pool/agents/claude/memory/MEMORY.md` as owned.
2. In the brief commit `### Exact write ownership` (paths from the acceptance — never trimmed so that `next` says START) and `## Prepared handoff — <date>`; fill `### Knowledge pointers` with `python -X utf8 tools/knowledge/brief-graph-check.py WI-0xx`.
3. `pool.py handoff WI-0xx` (queue + worktree + `make-prompt.py start`; launches nothing).
4. The prompt file `agent_pool/shared/prompts/WI-0xx.md` is the handover; print it only in a manual session (who starts workers: AGENTS.md).
5. **Model and effort with every prompt (user, 2026-11-25):** right after `pool.py handoff` / `rework` (handoff rewrites the prompt file) run `node D:/workspace/zonio_app/tools/agents/pool-supervisor.js launch-line --project D:/workspace/what_if <ticket> --model sonnet|opus [--effort low|medium|high|xhigh|max]` and repeat its output next to the prompt. Leave the runner to the supervisor (`--runner auto`); force `--runner claude|agy` only with a reason in the brief, `--gpu yes` for a measurement that needs the notebook: `references/runner-agy.md`.
6. Who launches: AGENTS.md (worker launch preference).

## 3. Rework
1. Merge `main` into the ticket branch first. 2. Add a dated `## Rework N (orchestrator, <date>)` section: verdict verbatim, root cause, what stays, what changes, how verified. 3. `pool.py rework WI-0xx --reason "<verdict>"`; prompt `python -X utf8 tools/review/make-prompt.py rework WI-0xx` (writes `agent_pool/shared/prompts/WI-0xx-rework.md`, which the supervisor prefers; `--print` writes nothing), then `launch-line`. Ticket-specific bans (no `check.ps1` during a measurement) go into that file, not into `WI-0xx.md`.

## 4. End of session
- Context ceiling: above `~120k` tokens (návrh, nezměřeno) after review/approve, do not prepare a new wave of briefs in the same session — write the handover and leave the release to a fresh session.
- Overwrite (not append) `agent_pool/shared/orchestrator-state.md`: `## Resume here` (this session only), decisions inbox, `## Next step` (imperative). Read the file before rewriting it.
- New findings without a ticket -> `agent_pool/shared/follow-ups.md`. Before the commit: `python -X utf8 -I tools/review/trim-handover.py` (exit 1 over 12 kB: shorten by hand; exit 3 lists uncommitted pool files: commit them), then `python -X utf8 -I tools/knowledge/wiki-rag-gate.py --end` (runs `lint-wiki.js`, `build-rag-index.js`, `evaluate_rag.py`, `audit-memory-layer.py`, `trim-handover.py --check`, exit 0).
- Changed a rule? Write it once at its owner, point elsewhere, run the audit (skill `wi-cleanup`).
- Ask the user only for what PD-001 reserves — one block at the end.

## Traps
- Worker loops are the expensive thing: look at a finished session with `python -X utf8 -I tools/knowledge/loop-stats.py --session <id> --detail`. Size the run time of measurement-heavy tickets in the brief; no single wait > 45 min (cache expiry); a plan over ~1 h of runs means split the ticket.
- Handover text "ask the user which ticket to launch" makes the next orchestrator wait: keep `## Next step` imperative.
- Worker `pool.py` from a worktree writes the main checkout and prints which one; evidence must be committed on the ticket branch, `done` needs it merged. A second `pool.py review` fails "requires in_progress" -> `review --amend`.
- Never put a git-ignored file (`artifacts/`) into a wiki page's `sources:` — `evaluate_rag.py` passes in worktrees and fails on main.
- Background runs, waiting, long files: `references/runner-claude.md` / `references/runner-agy.md` (each trap there cost a session).
