# What If – Planetary Engine

Architektonický výzkum univerzální simulační platformy: jeden autoritativní fyzikální svět od povrchu planety po meziplanetární prostor. Postava, auto, letadlo, raketa a kosmická loď sdílí stejný čas, stejné souřadnice a stejnou identitu objektů.

**Fáze:** konsolidace architektury (Master Architecture Baseline) a práce nad převzatým planetárním enginem a world generatorem v C#. Jazyk autoritativního jádra je Rust (D-018); A/B test Rust vs C# (WI-022, D-031) režii neukázal (D-032). První crates jsou v `rust/` (WI-011). Pracovní stack: Rust (autoritativní runtime), Node.js (control plane), Unity (jen klient), Python (vědecká a validační vrstva).

**Agentní workflow:** pool, tickety `WI-xxx`, skilly orchestrátor/worker a znalostní vrstva (wiki, RAG, GraphRAG-lite) převzaté z race_game 2026-11-16. Vstup pro agenty: `AGENTS.md`, `.planning/what-if/README.md`, `agent_pool/README.md`. Zdroje: PD-002 v `.planning/what-if/docs/decisions.md` (platí jen `research/gpt/`, `final_for_orchestrator.md` je nejvyšší vrstva).

## Stav

Živý stav ticketů a plán: `python -X utf8 agent_pool/scripts/pool.py status` a `pool.py next` (kanonický `.planning/what-if/task_pool.json`; přehled `.planning/what-if/TASKS.md` je generovaný), handover orchestrátora `agent_pool/shared/orchestrator-state.md`, rozhodnutí `decisions/USER_DECISIONS.md` a `decisions/DECISION_LOG.md`.

### Historie: snímek 2026-11-16 (neaktualizuje se)

| Krok | Stav |
| --- | --- |
| Výzkumy W01–W09 | jen nástřel, smazáno 2026-11-24, nepoužívat |
| Audit W10 v0.1 (cross-system validace) | hotovo, `audit/WORKER_10_REVIEW.md` |
| Doplňující výzkumy W01–W09 podle W10 §12 | jen nástřel, smazáno 2026-11-24, nepoužívat |
| Sloučení: rozpory, otevřené otázky, kontrakty | hotovo, `audit/CONFLICTS.md`, `audit/OPEN_QUESTIONS.md`, `integration/` |
| GPT-01..08 (osm návrhů řešení konfliktů) a integrované hodnocení | hotovo, `research/gpt/` (`final_for_orchestrator.md`) |
| Rozhodnutí uživatele (OQ priorita 1) | čeká, podklad WI-007 |
| Master Architecture Baseline | rozpracováno tickety WI-002..006 v `.planning/what-if/task_pool.json` (blokátory B1–B4) |
| `architecture/` | čeká na WI-002..006 |

## Struktura

```
research/gpt/             jediný platný výzkum: final_for_orchestrator.md (nejvyšší vrstva), gpt01..08.md; research/worker-0N smazán 2026-11-24 (PD-002)
research/claude/          výzkumy a plány orchestrátora (datované; účinný verdikt v jejich záhlaví nebo v decisions/)
architecture/             konsolidovaná architektura (po druhém auditu W10)
integration/              jen rejstřík ID (INT-/C-); vzniklo nad W01–W09, roadmapa je historie (PD-002)
decisions/ADR/            rozhodnutí ADR-001..018 (stavy: decisions/ADR/README.md)
audit/                    jen rejstřík ID (C-/NC-/OQ-): audit W10, rozpory, otevřené otázky (PD-002)
src/ tests/ tools/        planetární engine a world generator (C#), experimenty, nástroje
.planning/what-if/        backlog (task_pool.json), procesní rozhodnutí PD-xxx, historie z race_game (docs/race_game-lane-history, plány RG-xxx)
agent_pool/ wiki/         pool a znalostní vrstva (druhý mozek)
.claude/skills/           wi-orchestrator, wi-worker, wi-knowledge, wi-cleanup, wi-qa (registr: wiki/entity/agent-skills.md)
```

## Historie: výzkumné workery W01–W10 (2026-11)

W01–W09 byly jen nástřel, jsou smazané a zakázané (PD-002); tabulka je jen historie názvů.

| Worker | Oblast | Doplňující úkol (W10 §12) |
| --- | --- | --- |
| W01 | Universal World Architecture: planetární geometrie, souřadnice, environment interface | Finální prostorový a časový kontrakt |
| W02 | Universal Physics Runtime | Physics islands přes regionální hranice |
| W03 | Entity Physics: postavy, vozidla, letadla, drony, rakety, lodě | Přechody mezi fyzikálními doménami |
| W04 | Celestial & Universe Simulation | Sjednocení gravitačních providerů |
| W05 | Authoritative Server Runtime | Fencing, ownership a fault recovery |
| W06 | Gameplay, strategie a stavba světa | World Mutation lifecycle a revision consistency |
| W07 | Unity klient a síťová synchronizace | Unity prediction při akcelerovaném čase |
| W08 | Vědecká a environmentální simulace | Conservation-aware LOD coupling |
| W09 | Výkon, škálování, distribuovaná simulace | Distributed time a boundary synchronization |
| W10 | Cross-system validátor | Druhý audit a Master Architecture Baseline |

## Pravidla repa

- Originály v `research/**` se obsahově nemění; integrace jde do nových souborů (`AGENTS.md`). Rozpory uvnitř `research/gpt` se hlásí, nemažou (PD-002).
- Diagramy se píší jako ```` ```mermaid ```` bloky, GitHub je vykreslí.
- Nový výzkum: přes ticket v poolu, výstup do `research/claude/` (externí GPT výstup do `research/gpt/`, PD-006); rozhodnutí do `decisions/`.

## Asset Library

The CC0-only content catalog and acquisition workflow are maintained separately from simulation architecture in [`asset-library/`](asset-library/README.md). The accepted registry is intentionally empty until individual assets pass the license-evidence and technical-validation gates. Orchestrator entry point: [`asset-library/orchestration/ORCHESTRATOR_HANDOFF.md`](asset-library/orchestration/ORCHESTRATOR_HANDOFF.md).
