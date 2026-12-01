---
name: wi-cleanup
description: What If memory-layer hygiene (WI-054) - find contradictions, duplicate rules and dead paths in AGENTS.md, skills, READMEs and PD-xxx, move a rule to its single owner and leave pointers elsewhere, measure takeover bytes. Use for "úklid paměťové vrstvy", "hledání rozporů a duplikací v mem vrstvě", "audit pravidel", "převzetí je moc velké", "změnil jsem pravidlo", "memory cleanup", "duplicate rules", "contradiction in instructions", at takeover and before ending a session.
---

# What If memory-layer cleanup — procedure

Why and how it works: `wiki/concept/memory-layer-hygiene.md`. Registry: `tools/knowledge/memory-rules.v1.json`. Tool: `tools/knowledge/audit-memory-layer.py`.

## When
- Orchestrator takeover (step 0.4 of `wi-orchestrator`), before ending a session that changed a rule, after the user decides something that changes a PD-xxx or an `AGENTS.md` rule, and when a review finds two files saying different things.

## Run
```powershell
python -X utf8 tools/knowledge/audit-memory-layer.py          # text; --json for the full report
python -X utf8 tests/knowledge/test_audit_memory_layer.py     # self-test of the tool
```
Exit 0 = PASS, 1 = FAIL, 2 = INVALID RUN. INVALID RUN is never a pass: a missing registry or input file, an owner anchor that moved, or a rule signature that no longer matches its own owner means the audit cannot see its subject. Fix the registry first.

## Read a FAIL
- `DUP [rule] file:line -> owner`: the block restates the rule (matches the rule's `signature`) and is longer than `pointer_max_chars`. Replace it with a pointer (`PD-002 — only research/gpt/`). Keep in the block what is specific to that file (a command, a path); drop the restated rule.
- `CONTRA [rule] fact: 'a' at …; 'b' at …`: two files give different values (date, slot count, path). `CONTRA … contradicts owner`: a known opposite phrasing (e.g. "no Unity ride" against PD-009). Correct the copy to the owner. When the **owner itself** might be wrong, do not choose: write both citations to the outbox / decisions inbox for the orchestrator or the user.
- `PATH file:line: <path>`: a cited path does not exist. Fix the path, or, when it is intentionally absent (a forbidden path, a runtime file, a template), add it to `path_exceptions` with a reason.
- `warn pointer-outside-allowed`: a short mention in a file not listed in the rule's `allowed_pointers`. Fine when it helps; add the file to the list or remove the mention.

## Move a rule to its owner
1. The owner keeps the rule **verbatim**; only pointers change. Never rephrase the owner while moving (trap below).
2. If the copy held something the owner lacks, it is either file-specific (stays at the copy) or a real part of the rule (goes to the orchestrator: the owner of `decisions.md` is the orchestrator, PD changes need the user when they change meaning).
3. New rule → one registry entry: `id`, `owner` (`file#anchor` — a heading or a unique text), `signature` (regexes that all match any restatement and the owner), optional `facts` (regex with group `v`) and `contradicts`, `allowed_pointers`.
4. Rerun the audit; then `node tools/knowledge/lint-wiki.js` if wiki changed.

## Traps
- **Rewriting changes the meaning, and copies go stale.** Before WI-054 the `wi-orchestrator` traps still limited subagents to one model after PD-008 had allowed a cheaper tier, and its intro still denied any ride or manual test after PD-009 required outcome tests. A pointer cannot go stale; a summary can. When in doubt, point.
- A signature that is too loose flags unrelated long blocks (first version of `worker-launch` matched every step mentioning "launch-line"); tighten the regex instead of shortening honest text.
- Ticket briefs, prompts and `orchestrator-state.md` are out of scan scope (they are per-ticket or session state); a contradiction there goes to the orchestrator, not into the registry.
- Runner-specific instructions (tool names of Claude Code or agy) belong in `.claude/skills/wi-orchestrator/references/runner-*.md`, not in the neutral core.
