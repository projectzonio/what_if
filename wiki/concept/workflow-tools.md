---
type: concept
sources:
  - agent_pool/scripts/pool.py
  - scripts/check.ps1
  - scripts/verify-hygiene.ps1
  - scripts/new-worktree.ps1
  - scripts/test.ps1
  - tools/review/README.md
  - tools/review/branch-scope.py
  - tools/review/make-prompt.py
  - tools/review/trim-handover.py
  - agent_pool/shared/reviews/_TEMPLATE.md
  - agent_pool/shared/prompts/worker-start.md
  - tools/knowledge/export-sessions.js
updated: 2026-12-01
status: implemented
aliases:
  - katalog úkonů
  - co tu umím udělat
  - existuje na to nástroj
  - než napíšeš skript
  - workflow tools
  - capability catalog
  - kontrola rozsahu větve
  - brána approve
  - review soubor s verdiktem ke každému kritériu
  - review-template
---

# Úkon → nástroj (What If)

Formulováno **úkonem**, ne jménem nástroje. Než napíšeš jednorázový skript, najdi úkon tady;
pokud chybí a nástroj existuje, doplň řádek. Externí Zonio nástroje: [[external-tools-zonio]].
Hledání: [[rag-knowledge-tools]]. Postupy: [[orchestration-workflow]].

## Pool a worktree

| úkon | nástroj | past |
| --- | --- | --- |
| stav ticketů, co dál, handoff | `python -X utf8 agent_pool/scripts/pool.py status|next|handoff WI-0xx` | `next` hlásí WAIT, když brief nemá `### Exact write ownership` |
| nový worktree | `scripts/new-worktree.ps1 -Agent claude -Ticket WI-0xx` (nebo `pool.py handoff`) | worktree vzniká v `D:\workspace\what_if-worktrees` |
| startovací prompt | `python -X utf8 -I tools/review/make-prompt.py start WI-0xx --print` | brief musí mít commitnutou „Prepared handoff“ |
| rozsah větve proti briefu: zkontrolovat, že větev mění jen vlastněné cesty (Exact write ownership) | `python -X utf8 -I tools/review/branch-scope.py --worktree <wt> --brief <brief>` | soubor nad 1 MB padá |
| zkrácení handoveru + kontrola commitnutého poolu | `python -X utf8 -I tools/review/trim-handover.py` | exit 1 nad 12 kB, exit 3 = necommitnuté soubory poolu (commitni, pak `--check` = 0), exit 4 = git selhal |
| kostra review souboru, schválení ticketu | `pool.py review-template WI-0xx > agent_pool/shared/reviews/WI-0xx.md`, pak `pool.py approve WI-0xx --reviewer … --evidence <review>` | approve čte PRVNÍ `--evidence` a odmítne review bez `## Acceptance` s řádkem PASS/VÝJIMKA na každé kritérium (WI-062) |
| dlouhý běh na pozadí | `tools/review/run-bg.ps1` + `tools/review/wait-run.ps1` | `&`, nohup, Start-Process notifikaci neposílají |

## Kontroly

| úkon | nástroj |
| --- | --- |
| lint, build, všechny testy | `scripts/check.ps1` (`WhatIf.sln`, `tests/*`, Python testy, cargo test když existuje `rust/`; runnery 4 naráz — časový test RG-207 proto opakuje medián až 3×, [[what-if-planet-surface]]) |
| hygiena repa (binárky, > 1 MB, UI zbytky v research/) | `scripts/verify-hygiene.ps1` |
| test poolu (27 testů) | `python -X utf8 agent_pool/scripts/test_pool.py` |

## Svět a planeta

| úkon | nástroj |
| --- | --- |
| experimenty planetárního enginu | `tools/whatif-planet`, `whatif-surface`, `whatif-farlayer`, `whatif-anchors`, `whatif-runtime` (`run-*.ps1`), viz [[what-if-planet-engine]] |
| generátor silnic a terénu | `tools/worldgen/` (`cli`), viz [[worldgen]] |

## Znalosti a transcripty

| úkon | nástroj |
| --- | --- |
| hledání ve wiki, výzkumu a kódu | `node tools/knowledge/rag-query.js --query "<téma>" --top 8` |
| integrita wiki | `node tools/knowledge/lint-wiki.js` |
| regrese hledání | `python -X utf8 tools/knowledge/evaluate_rag.py` |
| přepis relace | `node tools/knowledge/export-sessions.js --session <id>` |
| cena a smyčky relace | `python -X utf8 -I tools/knowledge/loop-stats.py --session <id> --detail` |
