# Detailní plán oprav: efektivita orchestrátorů, `wi-qa` a nástroje (2026-12-02)

> **Účinný verdikt (doplněno 2026-12-03, orchestrátor; plán níže je historický návrh beze změny):** uživatel 2026-12-02 ~14:50 (`decisions/USER_DECISIONS.md`, D-048) a 2026-12-03 (D-049): orchestrace přímo přes Opus **bez subagentů** (PD-008) — **BUG-02** (odblokování subagentů) a všechny kroky plánu, které na něm stojí (`wi-qa-run`/`wi-verify`/`wi-explore` v orchestraci), jsou **vyřazené**; **BUG-01** a zkrácení `ORCH_RULES` jen k průzkumu; Fáze 1 a 2 = WI-075 a WI-076. Nové funkční tickety drží hold PD-010.

- **Vstupní buglist:** `research/claude/orchestrator-qa-tools-buglist-20261202.md` (`BUG-01`..`BUG-14`).
- **Zdrojová relace:** Antigravity `6f112d11-ae4c-4d8f-be2d-07a3a5294928`.
- **Provedení:** orchestrátor `what_if` zpracuje body níže formou `ZONIO-REQ` (změny v `D:/workspace/zonio_app` dle `agent_pool/shared/requests/README.md`) a ticketů v `what_if` (`pool.py`). Úpravy nesmí porušit vlastnictví pravidel (`tools/knowledge/audit-memory-layer.py`, `memory-rules.v1.json`).

---

## Fáze 0 — Kros-repo požadavek `ZONIO-REQ-002` (`zonio_app/tools/agents/pool-supervisor.js`)

**Řeší:** `BUG-01`, `BUG-02`, `BUG-05`.
**Postup:** orchestrátor založí `agent_pool/shared/requests/ZONIO-REQ-002-supervisor-orchestrator-efficiency.md` (podle `agent_pool/shared/requests/README.md`) a předá zonio lane (nebo v mezích povolení uživatele).

### Požadované změny v `D:/workspace/zonio_app/tools/agents/pool-supervisor.js`
1. **Kvótové vyvažování a rozumný model orchestrátora (`BUG-01`):**
   - V `routeOrchestrator()` (`:646-658`) nahradit slepé `preferOrder(cfg)` výběrem podle zůstatku kvót: pokud je nastaven `runner: 'auto'`, přepnout na `agy` (`gemini-4-hydrogen-high` / `medium`), jakmile má Claude výrazně vyšší týdenní spotřebu než `agy` (např. podle `balanceMarginPct` nebo konfigurovatelného prahu `orchestrator.preferAgyAboveWeekPct`, místo čekání až na `97 %`).
   - Přidat možnost lehčího výchozího profilu pro běžné review/release dávky (např. `orchestrator.model: 'sonnet'`, `effort: 'medium'` nebo pro Opus `effort: 'medium'`), a Opus `high` držet pro eskalace / `WAIT_USER` / 2. rework / plánování nových vln (lze předat přes `kick` nebo argument `launch`/konfig v `supervisor.json`).
2. **Odblokování read-only subagentů pro PD-008 (`BUG-02`):**
   - Odebrat plošné `denyTools: ['Agent']` pro orchestrátora (`:68`) nebo ho nahradit pravidlem/hookem, který zakazuje pouze spouštění implementačních workerů přes `Agent`, ale **povoluje** projektové read-only subagenty definované v `.claude/agents/*.md` (`wi-explore`, `wi-verify`, `wi-qa-run`), které hlídá `pin-subagent-model.js`.
   - V `ORCH_RULES` (`:1164`) změnit *„Workery nespouštěj a nepoužívej subagenty“* na *„Workery nespouštěj; read-only subagenty (PD-008: `wi-explore`, `wi-verify`, `wi-qa-run`) použij na objemný průzkum, verifikaci a lab běhy (pozor na 5h limit inferencí u drobných dotazů).“*
3. **Vyčištění `ORCH_RULES` (`BUG-05`):**
   - Zachovat zákaz vypisování startovacích promptů uživateli (`:1165`) a zkrátit zbytečně dlouhé instrukce duplicitní se skillem (`:1162-1172`), aby se snížil startovní kontext (`42k–49k`).
4. **Ověření:**
   - `node D:\workspace\zonio_app\tools\agents\pool-supervisor.js --selftest` se `TEMP`/`TMP` přesměrovaným na `D:\workspace\zonio_app\artifacts\tmp\temp` (PD-007 — nikdy `C:`).
   - Nový selftest případ: `routeOrchestrator` při vysoké Claude týdenní kvótě a nízké `agy` zvolí `agy`; orchestrátorský `*.settings.json` nezakazuje `Agent` tam, kde je PD-008 povoleno.

---

## Fáze 1 — Ticket `what_if`: Upgrade orchestračních a knowledge nástrojů (`BUG-03`, `BUG-04`, `BUG-05`, `BUG-13`)

**Cíl:** srazit počet inferencí na jednu dávku orchestrátora z ~`61` na ~`15–20` a uvolnit `cache_read`.

### Rozsah zápisu (Write ownership)
- `tools/review/orch-check.py` (nový)
- `tools/knowledge/wiki-rag-gate.py` (nový)
- `tools/review/test_orch_check.py` (nový)
- `tools/knowledge/test_wiki_rag_gate.py` (nový)
- `tools/knowledge/rag-query.js`
- `agent_pool/shared/prompts/orchestrator-review.md`
- `.claude/skills/wi-orchestrator/SKILL.md`
- `wiki/entity/agent-skills.md` nebo `wiki/concept/orchestration-workflow.md`, `tools/knowledge/rag-evaluation.v1.json`

### Konkrétní úpravy
1. **Sloučený pre-review wrapper `tools/review/orch-check.py` (`BUG-03`):**
   - Vstup: `<WI-0xx> [--worktree <path>] [--skip-check]`.
   - Jedním spuštěním provede: `pool.py status` (stav ticketu), `tools/review/branch-scope.py`, `git merge-tree --write-tree main <branch>`, `scripts/verify-hygiene.ps1`, `scripts/check.ps1` (s `TEMP`/`TMP` v `<wt>/artifacts/tmp/temp`), a vytiskne posledních ~30 řádků z outboxu jobu.
   - Výstup do stdout: stručná 10–15řádková tabulka `PASS/FAIL` s cestou k plnému logu v `<wt>/artifacts/tmp/orch-check-<ticket>.log` (plný výpis jen při `FAIL`). Orchestrátor pak nečte `Temp/claude/...` po kouskách přes `cat`.
2. **Sloučený post-approve wrapper `tools/knowledge/wiki-rag-gate.py` (`BUG-03`, `BUG-04`):**
   - Jedním spuštěním provede: `node tools/knowledge/lint-wiki.js`, `node tools/knowledge/build-rag-index.js`, `python -X utf8 tools/knowledge/evaluate_rag.py`, volitelně `--end` přidá `audit-memory-layer.py` + `trim-handover.py --check`.
   - Vypíše stručný souhrn (`lint`, `rag-eval N/N`, `audit`, `trim` bytes + exit code).
3. **Oprava šablon a exportu (`BUG-05`, `BUG-13`):**
   - `agent_pool/shared/prompts/orchestrator-review.md:8`: odstranit větu *„Text každého startovacího promptu vlož do závěrečné odpovědi v code blocku a nad něj napiš složku, ve které se má relace otevřít.“* (supervizor prompty spouští sám a v `ORCH_RULES` to výslovně zakazuje).
   - `tools/knowledge/rag-query.js:1160`: smazat duplicitní položku `search` v `module.exports`.
4. **Aktualizace procesu v `.claude/skills/wi-orchestrator/SKILL.md` (`BUG-03`, `BUG-04`):**
   - Přepnout §1 na použití `tools/review/orch-check.py` a `tools/knowledge/wiki-rag-gate.py` místo řetězu dílčích příkazů.
   - Wiki & RAG politiku upravit pro dávkový režim: rutinní aktualizaci konkrétní wiki stránky dávat do write ownership implementačního ticketu; `wiki-rag-gate.py` pouštět **jednou na konci celé dávky** (po všech `approve` v relaci), ne po každém jednotlivém ticketu.
   - Doplnit kontextový strop: při kontextu nad `~120k` po review/approve nedělat přípravu nové velké vlny briefů v téže relaci — zapsat handover a nechat uvolnění na čerstvý start (`~43k`).
   - Přidat výslovné využití `wi-qa-run` / `wi-verify` / `wi-explore` pro PD-008 po odblokování `ZONIO-REQ-002`.

### Akceptace Fáze 1
- `orch-check.py` i `wiki-rag-gate.py` mají deterministické unit/integrační testy (`pytest`/unittest) pokrývající `PASS`, `FAIL` (včetně zachycení logu v `artifacts/tmp/`) a `TEMP` mimo `C:`.
- `scripts/check.ps1`, `scripts/verify-hygiene.ps1`, `python -X utf8 tools/knowledge/audit-memory-layer.py` a `python -X utf8 tools/knowledge/evaluate_rag.py` projdou s exit `0`.

---

## Fáze 2 — Ticket `what_if`: Doplnění QA skillu (`wi-qa`, `wi-worker`) a upgrade QA nástrojů (`BUG-06`..`BUG-12`, `BUG-14`)

**Cíl:** zjednodušit PD-009 outcome testy na jednopříkazové spuštění, odstranit falešné pády `check.ps1` na `main` a sladit `wi-qa/SKILL.md` se skutečným stavem po WI-064..WI-074.

### Rozsah zápisu (Write ownership)
- `.claude/skills/wi-qa/SKILL.md`
- `.claude/skills/wi-worker/SKILL.md`
- `.claude/agents/wi-qa-run.md`
- `tools/whatif-workshop/run-lab.ps1`
- `tools/whatif-workshop/test-zonio-preflight.ps1`
- `tools/whatif-workshop/measure-reality1.ps1`
- `tools/whatif-workshop/measure-reality1-assembly.ps1`
- `tools/whatif-workshop/oracle/console-dash-offline.json` (nový)
- `tests/WhatIf.Workshop.Server.Tests/ZonioObserverTests.cs`

### Konkrétní úpravy
1. **Sjednocení `-OracleMutant` (`BUG-07`):**
   - V `tools/whatif-workshop/run-lab.ps1:34-35` buď rozšířit `ValidateSet` o všechny mutanty podporované klientem (`values-ignore-telemetry`, `dash-empty` a další z `WorkshopAutomation.cs`), nebo odstranit `ValidateSet` a nechat validaci neznámého mutanta na klientovi (který vrátí čitelný `INVALID RUN` / `FAIL`).
2. **Odstranění závislosti `zonio-preflight-selftest` na `artifacts/wi015/build` (`BUG-08`):**
   - V `tools/whatif-workshop/test-zonio-preflight.ps1:70-78, 204-207` předávat `-Exe` na testovací stub/neexistující cestu (nebo v `run-lab.ps1 -DryRun` při chybějícím stampu na cizím buildu hlásit varování místo exit `3`, pokud testuje jen preflight env/parametry), aby `scripts/check.ps1` na `main` nepadal `44/45` jen kvůli neaktuálnímu git-ignored `artifacts/wi015/build`.
3. **Pořadí kontroly build stampu před zamčením slotu (`BUG-09`):**
   - V `tools/whatif-workshop/measure-reality1.ps1:12-25`, `measure-reality1-assembly.ps1:13-26` a `env.ps1:3-5` (`Use-NotebookSlot`) oddělit zjištění cest (`$script:Root`, `$script:Exe`) a `Test-ClientBuildStamp` před převzetí `.git/nightracer-slot.lock`, aby zamítnutí starého buildu nezanechalo zámek viset.
4. **Regresní offline scénář (`BUG-10`):**
   - Přidat `tools/whatif-workshop/oracle/console-dash-offline.json` (podle ad-hoc scénáře z WI-066: `requires: ["reality1"]`, `//dash`, kontrola `text(…/Body/BannerText)~UPSTREAM OFFLINE`, `Esc`) a otestovat pod `-Upstream none` / bez `waitReady` na živý upstream.
5. **Oprava flaky testu `ZonioObserverTests.cs:139-149` (`BUG-14`):**
   - Nahradit křehký timeout `5000` ms v `WaitForStateAsync` (`tests/WhatIf.Workshop.Server.Tests/ZonioObserverTests.cs:139`) delším nebo event-driven čekáním na synchronizaci observeru, aby test nepadal při souběžném `dotnet build` (`CURSOR_EVICTED … resync=False`).
6. **Doplnění skillů `.claude/skills/wi-qa/SKILL.md` a `.claude/skills/wi-worker/SKILL.md` (`BUG-06`, `BUG-11`, `BUG-12`):**
   - Do `wi-qa/SKILL.md`:
     - Přidat sekci **Jednopříkazový smoke / outcome běh pro reviewera (PD-009)**: worker dodá kompletní scénář `tools/whatif-workshop/oracle/<feature>.json` + přesný příkaz `run-lab.ps1` včetně mutantů; orchestrátor neskládá server/klienta z ručních `Invoke-WebRequest` smyček v chatu, ale spustí jeden příkaz (ideálně přes subagenta `wi-qa-run` po odblokování `ZONIO-REQ-002`).
     - Zapsat správnou cestu `tools/game-unity/compile-check.ps1` jako povinnou bránu Unity ticketů (totéž jedním řádkem s odkazem v `wi-worker/SKILL.md`).
     - Zdokumentovat `-OracleMutant` vs `WHATIF_ORACLE_MUTANT` a postup pro offline scénáře mimo `waitReady`.
     - Doplnit pravidlo po merge Unity ticketu na `main`: obnova `artifacts/wi015/build` (nebo čistý výstup selftestu po opravě `BUG-08`).
   - Do `.claude/agents/wi-qa-run.md`: sladit předávání `-OracleMutant` / `WHATIF_ORACLE_MUTANT` a výstupní formát s aktualizovaným `wi-qa/SKILL.md`.
   - Dodržet pravidlo jednoho vlastníka (`memory-rules.v1.json`) a ověřit přes `audit-memory-layer.py`.

### Akceptace Fáze 2
- `scripts/check.ps1` projde bez falešného pádu `zonio-preflight-selftest` i bez čerstvého `artifacts/wi015/build` v `main`.
- `tools/whatif-workshop/test-zonio-preflight.ps1` a `test-build-stamp.ps1` jsou zelené.
- `run-lab.ps1 -DryRun -Oracle tools/whatif-workshop/oracle/console-dash-offline.json -Upstream none` projde; na buildu Dílny `console-dash-offline.json` vrátí `PASS` se screenshotem `UPSTREAM OFFLINE` (a s `dash-empty` / porušeným mutantem `FAIL`).
- `scripts/verify-hygiene.ps1` a `python -X utf8 tools/knowledge/audit-memory-layer.py` vrátí exit `0`.

---

## Pořadí provádění pro orchestrátora
1. **Ihned:** založit `ZONIO-REQ-002` (Fáze 0) a uvolnit ticket Fáze 1 (`orch-check.py`, `wiki-rag-gate.py`, `orchestrator-review.md`, `wi-orchestrator`), který nevyžaduje Unity build ani GPU slot.
2. **Paralelně / po uvolnění GPU slotu (po WI-072):** založit a uvolnit ticket Fáze 2 (`wi-qa` + QA nástroje + `console-dash-offline.json` + `ZonioObserverTests.cs`).
3. **Po uzavření `ZONIO-REQ-002`:** prověřit `pool-supervisor.js --selftest`, přepnout konfiguraci/model orchestrátora podle nové politiky a v prvním review ověřit reálný běh `wi-qa-run` (uzavře se i položka v `agent_pool/shared/follow-ups.md:4`).
