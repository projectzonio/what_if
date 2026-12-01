# What If — procesní rozhodnutí (PD-xxx)

Architektonická rozhodnutí (ADR, PE) žijí v `decisions/`. Tady jsou jen rozhodnutí o způsobu práce, převzatá z race_game a upravená.

## PD-001 — Autonomie orchestrátoru (z race_game ADR-028, 2026-10-22)
Rutinní kroky se nepotvrzují: review od začátku do konce v jedné relaci, merge a approve po zelených check/hygiene/branch-scope. Uživatel rozhoduje o: architektonických rozhodnutích a přijetí ADR (USER-001..010, OQ-xx), změně acceptance kritérií, licencích a zdrojích dat, instalacích a stahováních, C:, push, spuštění workerů. Sbírá se to na konci relace jedním blokem.

## PD-002 — Zdroje se čtou odzadu (user, 2026-11-16)
Pořadí (změna 2026-11-24): Platí jen `research/gpt/` (uživatel 2026-11-24): 1. `research/gpt/final_for_orchestrator.md`, 2. `research/gpt/gpt01..08.md`. `research/worker-0N/**` (W01–W09) byly jen nástřel: smazané a v gitu zablokované, nečti je, necituj a neobnovuj. `audit/` a `integration/` z nich vznikly: ber je jen jako rejstřík ID (C-/NC-/OQ-/INT-/PE-), nikdy jako zdroj tvrzení. Rozpory uvnitř `research/gpt` se hlásí, nemažou. GPT výstup je návrh, ne rozhodnutí.

## PD-003 — Převzetí race_game (user, 2026-11-16)
Pool, ticketový systém, skilly orchestrator/worker, znalostní vrstva (wiki, RAG, GraphRAG-lite) a nástroje jsou převzaté z race_game jako základ. Planetary engine (`src/WhatIf.Planet*`) a world generator (`src/WhatIf.WorldGen`, `tools/worldgen`) vznikly v race_game jako testovací půda pro What If a jsou tady vlastní kód projektu. Převzato bez NightRacer části (Unity, KN5, fyzikální pluginy, závodní logika, manuální jízdy). race_game si svoji kopii ponechává, dokud uživatel nerozhodne o jejím vyřazení.

## PD-004 — Model a rozpočet (user, 2026-11-16)
Subagenti a běžní workeři Sonnet. Opus jen u WI-006 (Master Baseline) a WI-010 (ADR). Fable jen s výslovným svolením na ticket. (Subagenti orchestrátoru: od 2026-11-29 PD-008.)

## PD-005 — Kapacita workerů (z race_game ADR-035)
2 sloty; 1 slot = 1 implementační worker nebo 3 `Research` ticketů. Výzkumný ticket nesahá do kódu ani nespouští dlouhé výpočty.

## PD-006 — Externí (GPT) práce
Externí workeři nemají slot a nepíšou do repa ani poolu. Výstup vkládá orchestrátor do `research/gpt/` samostatným commitem; UI zbytky (favicony, `utm_source=chatgpt.com`, `images.openai.com`, `GitHub+N`) se čistí a `scripts/verify-hygiene.ps1` je hlídá.

## PD-007 — Disk C: nezapisovat a nemazat (user, 2026-11-25)
Uživatel doslova: „Rust na disk D, disk C čeká fyzická výměna (kondice 85%, je na konci životnosti- proto je zákaz zápisu. Mazání z disku C je ještě horší, než zápis)“. Platí pro všechny agenty, i pro Git Bash `/tmp` a úklid po sobě: soubor omylem zapsaný na C: se nechá být a nahlásí. Scratch jen do `<worktree>/artifacts/tmp/`. Build a testy píšou a mažou v TEMP, proto se `TEMP`/`TMP`/`TMPDIR` nastaví tomu jednomu procesu na `<worktree>/artifacts/tmp/temp`. To poslední je odvození orchestrátora (dřívější „do not override `$env:TEMP`“ v `AGENTS.md` by zápis na C: vynucovalo), ne slova uživatele.

## PD-008 — Subagenti pro orchestraci (user, 2026-11-29; mění PD-004 v části „subagenti“)
Uživatel doslova: „Chci orchestrátorům povolit subagenty pro plnění orchestrace“ a „Znalosti projektů si načti přes levnější agenty (sonnet a haiku podle náročnosti), hlubší research/práce přes ticket.“
- Orchestrátor smí delegovat orchestrační práci: načtení znalostí, inventury, audity paměťové vrstvy, ověření citovaných tvrzení, rozbor logů. Mechanické čtení/existence = nejlevnější tier (haiku), rozbor příčin, audit rozporů a ověřování = sonnet. Model se v zadání vždy uvádí výslovně (nepřipnutý subagent dědí model hlavní relace).
- Subagent čte, nepíše do repa ani poolu; verdikt (approve, acceptance, oracle) zůstává orchestrátorovi. Práce, která píše do repa nebo potřebuje hloubku, jde přes ticket (pool, worktree, worker).
- Zadání subagenta: kritérium předem, hranice (read-only, nic na C:), co se už zkusilo, limit délky výstupu.
- Vynucení (D-047, 2026-12-01): hook `pin-subagent-model.js` v `.claude/settings.json` odmítne subagenta, který nemá model ve volání ani ve frontmatteru `.claude/agents/*.md`.

## PD-009 — Funkční akceptace (návrh orchestrátora z feedbacku uživatele, přijato uživatelem 2026-11-29 „Souhlasím se vším“, D-045)
Uživatel: tlačítka nic nedělají, zpětnou vazbu nemám, jednotka nic neměří (série WI-038..053 schválená na kompilaci, výkonu a mock běhu). Ticket, který mění chování viditelné hráčem nebo integraci se Zonio, má v acceptance **výsledkový test** (akce stejnou cestou jako hráč → pozorovatelný výsledek ve stavu klienta, logu nebo screenshotu), s výsledkem PASS / FAIL / INVALID RUN (test, který svůj předmět nevidí, není zelený). Mock-zelený běh nenahrazuje živý. Reviewer výsledkový test spouští sám, čísla z logu workera nestačí.
