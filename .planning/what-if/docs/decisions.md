# What If — procesní rozhodnutí (PD-xxx)

Architektonická rozhodnutí (ADR, PE) žijí v `decisions/`. Tady jsou jen rozhodnutí o způsobu práce, převzatá z race_game a upravená. Při rozporu ke stejné věci platí novější pokyn uživatele (user 2026-12-03); záznam, který upřesnění mění, zůstává jako „původní záznam“ a účinný stav nese datum a říká, co nahrazuje.

## PD-001 — Autonomie orchestrátoru (z race_game ADR-028, 2026-10-22)
Rutinní kroky se nepotvrzují: review od začátku do konce v jedné relaci, merge a approve po zelených check/hygiene/branch-scope. Uživatel rozhoduje o: architektonických rozhodnutích a přijetí ADR (USER-001..010, OQ-xx), změně acceptance kritérií, licencích a zdrojích dat, instalacích a stahováních, C:, push, spuštění workerů. Sbírá se to na konci relace jedním blokem.

## PD-002 — Zdroje (user, 2026-11-16; účinné znění od 2026-11-24)
Platí jen `research/gpt/` (uživatel 2026-11-24), čte se odzadu: 1. `research/gpt/final_for_orchestrator.md` (GPT Final), 2. `research/gpt/gpt01..08.md` (návrhy architektury GPT-01 až GPT-08). `research/worker-0N/**` (W01–W09) byly jen nástřel: smazané a v gitu zablokované, nečti je, necituj a neobnovuj; odkaz na ně v historickém ticketu, briefu nebo plánu je překonaný. `audit/` a `integration/` z nich vznikly: ber je jen jako rejstřík ID (C-/NC-/OQ-/INT-/PE-), nikdy jako zdroj tvrzení. Rozpory uvnitř `research/gpt` se hlásí, nemažou. GPT výstup je návrh, ne rozhodnutí.
Historie: 2026-11-16 platilo pořadí final → GPT-01..08 → supplementy → originály W01–W09 → audit; nahrazeno 2026-11-24 (znění výše).

## PD-003 — Převzetí race_game (user, 2026-11-16)
Pool, ticketový systém, skilly orchestrator/worker, znalostní vrstva (wiki, RAG, GraphRAG-lite) a nástroje jsou převzaté z race_game jako základ. Planetary engine (`src/WhatIf.Planet*`) a world generator (`src/WhatIf.WorldGen`, `tools/worldgen`) vznikly v race_game jako testovací půda pro What If a jsou tady vlastní kód projektu. Převzato bez NightRacer části (Unity, KN5, fyzikální pluginy, závodní logika, manuální jízdy). race_game si svoji kopii ponechává, dokud uživatel nerozhodne o jejím vyřazení.

## PD-004 — Model a rozpočet (user, 2026-11-16; upřesněno 2026-12-02 a 2026-12-03)
Původní záznam (2026-11-16): Subagenti a běžní workeři Sonnet. Opus jen u WI-006 (Master Baseline) a WI-010 (ADR). Fable jen s výslovným svolením na ticket.
**Účinný stav (2026-12-03; nahrazuje původní záznam v části orchestrátor a subagenti):**
- **Orchestrátor:** relace orchestrace běží přímo na Opus (uživatel 2026-12-02 ~14:50: „pro orchestraci preferuji Oppus (můžeme otestovat Oppus medium)“). `agent_pool/supervisor.json` `orchestrator.model=opus`, `effort=medium` je test, nezměřeno. Subagenti v orchestraci: PD-008.
- **Workeři:** samostatné relace přes tickety (pool, worktree); model a effort na ticket uvádí orchestrátor u promptu (`launch-line`, `wi-orchestrator` §2). Pro workery platí původní záznam (Sonnet, Fable jen s výslovným svolením); `preferred_model=opus` mají v poolu i WI-021, WI-024, WI-037, WI-077, WI-080 — zda Opus na ticket s důvodem v briefu, je otevřená otázka pro uživatele (2026-12-03). Runner workera (Claude/agy) není model: volí ho pipeline (`.claude/skills/wi-orchestrator/references/runner-agy.md` § Kdo volí runner).

## PD-005 — Kapacita workerů (z race_game ADR-035)
2 sloty; 1 slot = 1 implementační worker nebo 3 `Research` ticketů. Výzkumný ticket nesahá do kódu ani nespouští dlouhé výpočty.

## PD-006 — Externí (GPT) práce
Externí workeři nemají slot a nepíšou do repa ani poolu. Výstup vkládá orchestrátor do `research/gpt/` samostatným commitem; UI zbytky (favicony, `utm_source=chatgpt.com`, `images.openai.com`, `GitHub+N`) se čistí a `scripts/verify-hygiene.ps1` je hlídá.

## PD-007 — Disk C: nezapisovat a nemazat (user, 2026-11-25)
Uživatel doslova: „Rust na disk D, disk C čeká fyzická výměna (kondice 85%, je na konci životnosti- proto je zákaz zápisu. Mazání z disku C je ještě horší, než zápis)“. Platí pro všechny agenty, i pro Git Bash `/tmp` a úklid po sobě: soubor omylem zapsaný na C: se nechá být a nahlásí. Scratch jen do `<worktree>/artifacts/tmp/`. Build a testy píšou a mažou v TEMP, proto se `TEMP`/`TMP`/`TMPDIR` nastaví tomu jednomu procesu na `<worktree>/artifacts/tmp/temp`. To poslední je odvození orchestrátora (dřívější „do not override `$env:TEMP`“ v `AGENTS.md` by zápis na C: vynucovalo), ne slova uživatele.

## PD-008 — Subagenti v orchestraci (user, 2026-11-29; upřesněno 2026-12-02 a 2026-12-03)
**Účinný stav (2026-12-03; nahrazuje povolení z 2026-11-29):** orchestrační relace pracuje přímo (Opus, PD-004), **bez paralelních subagentů**. Hlubší research a práce, která píše do repa, jde přes ticket (samostatný worker). Uživatel 2026-12-02 ~14:50 doslova: „Ohledně subagentů v orchestrační session- testovali jsme a bylo to drahé. Oppus si nastavil Sonnet na high, což bylo ve 4-5 paralelních agentech s 80-100k kontextem dost drahé.“ Upřesnění uživatele 2026-12-03 (předání, ne doslovně): validace dvou ticketů a release dalších stály přibližně 14 USD při pěti paralelních Sonnet High agentech s kontextem 60–120 tisíc tokenů na agenta plus orchestrátor; obvyklý přímý běh přes Opus High 4–7 USD. Jde o zkušenost z konkrétní práce, ne o měření. Pojmenované definice `.claude/agents/*.md` a hook níže v repu zůstávají; v orchestraci se nevolají.

Původní záznam (2026-11-29, nahrazen): uživatel doslova „Chci orchestrátorům povolit subagenty pro plnění orchestrace“ a „Znalosti projektů si načti přes levnější agenty (sonnet a haiku podle náročnosti), hlubší research/práce přes ticket.“ — delegace čtení/auditů na haiku/sonnet subagenty; celé znění v `decisions/USER_DECISIONS.md` (2026-11-29) a v gitu tohoto souboru. Platí dál: práce do repa a hloubka přes ticket; hook `pin-subagent-model.js` v `.claude/settings.json` (D-047) odmítne subagenta bez modelu ve volání i ve frontmatteru.

## PD-009 — Funkční akceptace (návrh orchestrátora z feedbacku uživatele, přijato uživatelem 2026-11-29 „Souhlasím se vším“, D-045)
Uživatel: tlačítka nic nedělají, zpětnou vazbu nemám, jednotka nic neměří (série WI-038..053 schválená na kompilaci, výkonu a mock běhu). Ticket, který mění chování viditelné hráčem nebo integraci se Zonio, má v acceptance **výsledkový test** (akce stejnou cestou jako hráč → pozorovatelný výsledek ve stavu klienta, logu nebo screenshotu), s výsledkem PASS / FAIL / INVALID RUN (test, který svůj předmět nevidí, není zelený). Mock-zelený běh nenahrazuje živý. Reviewer výsledkový test spouští sám, čísla z logu workera nestačí.

## PD-010 — Hold nových funkčních ticketů (user, 2026-12-02 ~14:50)
Uživatel doslova: „Nové tickety nech zablokovat, mem vrstva má přednost.“ Účinný stav: nový funkční ticket se **nesmí uvolnit ani předat** (release, `pool.py handoff`), dokud není hotová paměťová vrstva a uživatel práci neuvolní; `pool.py next` → START hold neruší. Výjimky dal uživatel jen jmenovitě: motokára WI-077..079 (2026-12-02 ~17:00) a trať v2 WI-080..082 (~19:55). Rework, review a dokončení už rozdaných ticketů hold neblokuje. Konec holdu zapíše orchestrátor sem s citací pokynu uživatele (`decisions/USER_DECISIONS.md`).
