---
type: decision
sources:
  - research/gpt/final_for_orchestrator.md
  - .planning/what-if/docs/decisions.md
  - .planning/what-if/project-policy.json
  - scripts/verify-hygiene.ps1
  - .gitignore
updated: 2026-11-24
status: implemented
aliases:
  - pořadí zdrojů
  - čtení odzadu
  - GPT odzadu
  - precedence
  - source precedence
  - který dokument má přednost
  - worker-01
  - W01–W09
  - nástřel
  - zakázané zdroje
---

# Platí jen research/gpt (uživatel 2026-11-24, nahrazuje PD-002 z 2026-11-16)

Uživatel 2026-11-24 doslova: „worker je jen nástřel!!! Platí D:\workspace\what_if\research\gpt. Workery jsem smazal – okamžitě je zablokuj v gitu.“

## Platné zdroje
1. `research/gpt/final_for_orchestrator.md`: integrované hodnocení (rozhodovací matice GPT-01..08, sdílené kontrakty §3, rejstřík rozporů §4, chybějící architektura §5, registr PE-001..020 §7, validační plán §8, čtyři blokátory §9.2).
2. `research/gpt/gpt01.md` … `gpt08.md`: osm návrhů řešení konfliktů (čas, gravitace, regiony vs. fyzikální ostrovy, identita entity, mutace, scheduler, determinismus, fidelity).

Vyšší vrstva přepisuje nižší jen tam, kde to výslovně říká. Rozpory uvnitř `research/gpt` se hlásí s oběma citacemi. GPT výstup je návrh: ADR je `Accepted` až po rozhodnutí uživatele. Čísla jsou „návrh, nezměřeno“, dokud je neměří benchmark.

## Zakázané
- `research/worker-0N/**` (W01–W09, originály i doplňky) byl jen nástřel. Je smazaný a zablokovaný: `.gitignore` obsahuje `research/worker-*/` a `scripts/verify-hygiene.ps1` hlásí každý takový soubor jako porušení. Nečíst, necitovat, neobnovovat z historie gitu.
- `audit/` (W10, CONFLICTS, OPEN_QUESTIONS) a `integration/` vznikly nad těmi nástřely. Slouží jen jako rejstřík ID (C-/NC-/OQ-/INT-/PE-). Zdrojem tvrzení nejsou.
- Výstupy psané podle starého pořadí (B1 WI-002, B3 WI-003, `decisions/USER_DECISIONS.md` WI-007, `integration/SOURCE_TRACE.md` WI-001) citují `worker-0N`. Do přepracování z `research/gpt` platí jen jako návrh.

Související: [[planetary-engine-research]], [[what-if-project]], [[orchestration-workflow]].
