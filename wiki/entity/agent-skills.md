---
type: entity
sources:
  - tools/knowledge/rag-query.js
  - .claude/skills/wi-orchestrator/SKILL.md
  - .claude/skills/wi-worker/SKILL.md
  - .claude/skills/wi-knowledge/SKILL.md
  - .claude/skills/wi-cleanup/SKILL.md
  - .claude/agents/wi-explore.md
  - .claude/agents/wi-verify.md
  - .claude/skills/wi-qa/SKILL.md
  - .claude/agents/wi-qa-run.md
updated: 2026-12-02
last_verified: 2026-12-02
status: implemented
aliases:
  - skilly
  - skills
  - dovednosti
  - dovednostní karty
  - skill cards
  - který skill načíst
  - registr skillů
---

# Skilly What If (registr a dovednostní karty)

Skill = **pořadí kroků, které fungovalo, a pasti s důkazem**; fakta zůstávají v docs,
briefech a nástrojích. Skilly jsou v `.claude/skills/<name>/SKILL.md` (Claude Code je
nabízí sám). `rag-query.js` k dotazu vypíše sekci **Skill cards**: který skill načíst,
proč (shoda s popisem skillu, výsledek ze skillu, nebo wiki stránka ve výsledcích, která
skill cituje v `sources`). Router se nepoužívá, karta je jen navigace ve výstupu dotazu.

| skill | kdy | související wiki |
| --- | --- | --- |
| `wi-orchestrator` | převzetí orchestrace, review ticketu (`orch-check.py`), approve, dávková znalostní brána (`wiki-rag-gate.py`), uvolnění ticketů, rework, handover, zpracování GPT výstupu, zdroje čtené odzadu | [[orchestration-workflow]], [[workflow-tools]], [[source-precedence]] |
| `wi-worker` | práce na ticketu ve worktree: claim, výzkumný/architektonický výstup s citacemi, outbox, `pool.py review` | [[orchestration-workflow]], [[agent-harness-traps]], [[research-evidence]] |
| `wi-knowledge` | RAG/graf/karty, transcripty (`export-sessions.js --session`), zápis wiki a skillu, evaluace | [[rag-knowledge-tools]], [[obsidian-wiki-conventions]] |
| `wi-cleanup` | úklid paměťové vrstvy: rozpory, duplicity, mrtvé cesty, bajty převzetí; přesun pravidla k vlastníkovi | [[memory-layer-hygiene]] |
| `wi-qa` | výsledkový test Dílny a herních ticketů (PD-009): `run-lab.ps1`, oracle cestou hráče, PASS/FAIL/INVALID RUN, šablona acceptance (WI-055) | [[workshop]], [[workshop-qa-lab]], [[workshop-console]], [[orchestration-workflow]] |

Runner přílohy (co v Claude Code a v agy znamenají neutrální pokyny jádra):
`.claude/skills/wi-orchestrator/references/runner-claude.md`, `runner-agy.md`.

**Pojmenovaní subagenti:** pravidlo vlastní PD-008; definice `.claude/agents/` (`wi-explore`, `wi-verify`, `wi-qa-run` z WI-055).

Skill `watch-the-watcher` (AI dohled nad pool-supervisorem) je v `D:/workspace/.claude/skills`, ne v repu.

## Jak přidat skill

1. Vytěžit opakovanou ztrátu (postup ve skillu `wi-knowledge`); nejdřív zkusit nástroj,
   skill jen tam, kde postup nejde zabalit do nástroje.
2. `description` nese české i anglické záměry (český dotaz anglický skill bez nich mine;
   `build-rag-index.js` ho indexuje jako `purpose`).
3. Řádek sem + cesta do `sources` (hrana grafu), případ do `tools/knowledge/rag-evaluation.v1.json`.

## Vznik

2026-11-16: skilly převzaty z race_game (`rg-orchestrator`, `rg-worker`, `rg-knowledge`, vytěženo z relací 2026-10-15 … 11-16),
Unity/KN5/notebook části vypuštěny, doplněno pravidlo čtení zdrojů odzadu a práce s GPT výstupem.
Zonio pool a router nebyly zdrojem ani cílem ([[knowledge-layer-separate-from-zonio]]).
