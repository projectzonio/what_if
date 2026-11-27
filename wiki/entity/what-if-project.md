---
type: entity
sources:
  - README.md
  - AGENTS.md
  - .planning/what-if/README.md
  - .planning/what-if/task_pool.json
  - agent_pool/README.md
  - WhatIf.sln
  - architecture/blockers/B2-causal-recovery.md
  - architecture/blockers/B4-cross-domain-transitions.md
  - integration/CODE_GAP_ANALYSIS.md
  - architecture/blockers/B1-cross-island-interaction.md
  - architecture/blockers/B3-mutation-activation.md
  - decisions/USER_DECISIONS.md
  - agent_pool/shared/reviews/WI-027.md
updated: 2026-11-27
status: implemented
aliases:
  - what if
  - what_if
  - přehled projektu
  - project overview
  - kde co je
  - převzetí race_game
---

# What If: přehled projektu

Repo `projectzonio/what_if` (lokálně `D:\workspace\what_if`). Cíl: perzistentní fyzikální vesmír od povrchu planety po meziplanetární prostor; sdílený čas, souřadnice a identita objektů. Pracovní stack: Rust (autoritativní runtime), Node.js (control plane), Unity (jen klient), Python (věda a validace).

| oblast | kde |
| --- | --- |
| výzkum W01–W10, GPT-01..08, integrované hodnocení | `research/`, `audit/`, [[planetary-engine-research]], [[source-precedence]] |
| architektura, kontrakty, ADR | `architecture/`, `integration/`, `decisions/` |
| backlog a pool (WI-001..) | `.planning/what-if/task_pool.json`, `agent_pool/`, [[workflow-tools]] |
| planetární engine (C#) | `src/WhatIf.Planet*`, [[what-if-planet-engine]] |
| Rust jádro, kontrakty (WI-011) | `rust/`, [[whatif-core-rust]] |
| world generator (C# + Python) | `src/WhatIf.WorldGen`, `tools/worldgen`, [[worldgen]] |
| Unity projekt a vozidlový základ | `engine-unity/WhatIf`, `src/NightRacer.*`, [[what-if-unity-vehicle-base]], [[workshop]] |
| druhý mozek, GraphRAG-lite | `wiki/`, `tools/knowledge`, [[rag-knowledge-tools]] |
| skilly | `.claude/skills/wi-*`, [[agent-skills]] |

Původ workflow a kódu: převzato z race_game 2026-11-16 (PD-003). Planetary engine a world generator vznikly v race_game jako testovací půda pro What If; historie je v `.planning/what-if/docs/race_game-lane-history/`.

Vztah k race_game (ADR-042 v race_game `.planning/race-game/docs/decisions.md`, bod 6 doplněn 2026-11-23):
- Po importu historie (filter-repo, RG-237 + WI ticket importu) je what_if jediný vlastník WorldGenu, planetárního enginu a Unity kódu planety.
- race_game (NightRacer, osobní KN5 sandbox) What If odebírá jako závislost, žádný fork:
  - knihovny `WhatIf.*` jako hotové DLL připnuté na tag what_if;
  - Unity kód planety jako UPM balíček (pracovní název `com.whatif.planet`).
- Závislost vede jen z what_if do race_game. what_if nesmí odkazovat na race_game a nesmí obsahovat KN5 kód ani KN5/AC data.
- Kvůli tomu se API knihoven a balíčku verzuje tagy.
