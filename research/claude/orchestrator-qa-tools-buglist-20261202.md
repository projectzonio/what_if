# Buglist: efektivita orchestrátorů, QA skill (`wi-qa`) a nástroje (2026-12-02)

> **Účinný verdikt (doplněno 2026-12-03, orchestrátor; buglist níže je historický beze změny):** **BUG-02 vyřazen** — orchestrace běží bez subagentů (PD-008; `decisions/USER_DECISIONS.md` 2026-12-02 ~14:50 a 2026-12-03, D-048, D-049). **BUG-01** a zkrácení `ORCH_RULES` (BUG-05) jen k průzkumu. Postup: `research/claude/orchestrator-qa-tools-plan-20261202.md` (verdikt v jeho záhlaví).

- **Autor / zdroj:** Antigravity session `6f112d11-ae4c-4d8f-be2d-07a3a5294928` (2026-12-02 ~14:23 CET).
- **Měřené období:** týden od `2026-11-29T03:00:00Z` do `2026-12-02T13:25:00Z`.
- **Účel:** podklad pro detailní plán oprav (`research/claude/orchestrator-qa-tools-plan-20261202.md`), doplnění skillu `wi-qa` a upgrade nástrojů v `what_if` i `zonio_app` (přes `ZONIO-REQ`).

## 0. Naměřená výchozí čísla (důkaz)

- **Týdenní kvóty (2026-12-02):**
  - Claude `/usage` (`D:\workspace\.pool-monitor\usage-panel.jsonl`, `2026-12-02T13:16:42Z`): `weekPct = 63 %`.
  - `agy` (`pool-supervisor.js status --all` v `what_if`): `5h = 4 %`, `týden = 15,8 %`.
- **Souhrn Claude transcriptů v `what_if` za týden:**
  - **Orchestrátor (`claude-opus-5-5`, `effort: high`):** **13** neprázdných relací, **792** inferencí, `502,7k` output, `1,76M` cache creation, `90,33M` cache read. Startovní kontext: `42k–49k` tokenů; špička kontextu: `90k–213k` tokenů.
  - **Claude workeři (`claude-sonnet-5-5`):** **10** relací, **587** inferencí, `598,4k` output, `1,74M` cache creation, `98,20M` cache read. (Zbytek workerů běžel na `agy` jako `gemini-4-hydrogen-medium`.)
  - **Ruční `opus-5-5` relace mimo supervizor** (`D:\workspace`, `zonio_app`, `what_if`): **11** relací, **981** inferencí, `182M` cache read.
  - **Subagenti orchestrátora:** **0** ze všech 13 relací.
- **Rozpad 792 inferencí orchestrátora podle fáze:**
  - `code/doc_reading_&_inspect`: `170` inferencí (`21,5 %` inferencí, `19,5 %` odhadované ceny)
  - `release_handoff` (briefy, `handoff`, `launch-line`): `142` (`17,9 %`, `16,5 %` ceny)
  - `outcome_test` (Unity/server/lab): `124` (`15,7 %`, `14,8 %` ceny)
  - `wiki_rag_lint_build_eval` + `wiki_edit_read`: `90 + 64 = 154` (`19,5 %`, `19,6 %` ceny)
  - `review_gates` (`branch-scope`, `check.ps1`, `verify-hygiene.ps1`, merge, `approve`): `88` (`11,1 %`, `10,3 %` ceny)
  - `end_handover` (`orchestrator-state.md`, `trim-handover.py`, `audit-memory-layer.py`): `60` (`7,6 %`, ale `11,7 %` ceny kvůli kontextu 130k–213k na konci relace)
  - `takeover/pool_status` + `final_response`: `35 + 19 = 54` (`6,8 %`, `7,5 %` ceny)
- **Rozpad volání nástrojů orchestrátora:** `Bash` `645×`, `PowerShell` `89×`, `Write` `38×`, `Read` `18×`, `Skill` `11×`, `Edit` `6×`, `Grep` `5×`, `ToolSearch` `3×`, `Monitor` `1×`, `TaskStop` `1×`.

---

## Skupina A — Efektivita orchestrátorů a spotřeba tokenů

### BUG-01: 100 % orchestrátorů běží na Claude Opus (`effort: high`) bez kvótového vyvažování
- **Kde:** `D:\workspace\zonio_app\tools\agents\pool-supervisor.js:63-66`, `:646-658`.
- **Nález:** Výchozí konfigurace je `orchestrator: { runner: 'auto', model: 'opus', effort: { opus: 'high', sonnet: 'medium', haiku: 'high' } }`. Funkce `routeOrchestrator()` nepoužívá `runnerOrder()` (`spread` s vyvažováním podle zátěže a kvót jako `routeWorker()`), ale `preferOrder(cfg)`. Při `routing.prefer = 'claude'` jdou všechny relace orchestrátora na Claude Opus až do `claudeWeekStopPct = 97 %`.
- **Dopad:** Týdenní kvóta Claude vyčerpána na `63 %` převážně orchestrací na Opus `high`, zatímco `agy` je na `15,8 %`.

### BUG-02: Pravidlo PD-008 (levnější subagenti) i `wi-qa-run` jsou v supervizoru zablokované
- **Kde:** `D:\workspace\zonio_app\tools\agents\pool-supervisor.js:68`, `:730`, `:792`, `:1164`; protějšek v `what_if`: `.planning/what-if/docs/decisions.md:26-31` (PD-008), `.claude/agents/{wi-explore,wi-verify,wi-qa-run}.md`, `.claude/settings.json` (`pin-subagent-model.js`), `agent_pool/shared/follow-ups.md:4`, `.claude/skills/wi-qa/SKILL.md:22`.
- **Nález:** `DEFAULTS.orchestrator.denyTools = ['Agent']` zapisuje do `*.settings.json` orchestrátora `"permissions": { "deny": ["Agent"] }` a `ORCH_RULES` přikazuje „nepoužívej subagenty“. Připravené read-only subagenty (`wi-explore` Haiku, `wi-verify` Sonnet, `wi-qa-run` Sonnet) proto orchestrátor nikdy nemůže zavolat (`0` subagentů v praxi).
- **Dopad:** Veškerý průzkum, ověřování citací, rozbor logů i běhy QA oraclu probíhají v hlavním kontextu Opus `high` a nafukují ho na `140k–213k` tokenů. *(Pozn.: dle `zonio_app/tools/agents/usage-guard.js:145` subagent šetří kontext a týdenní váženou cenu, ale 5h okno může počítat inference 1:1 — proto delegovat jen objemnější průzkum/verifikaci, ne triviální jednočtení.)*

### BUG-03: Drobení rutinních kontrol do desítek samostatných `Bash`/`PowerShell` inferencí
- **Kde:** `.claude/skills/wi-orchestrator/SKILL.md:23-28, 34-40, 53-57` + absence složených gate skriptů v `tools/review/` a `tools/knowledge/`.
- **Nález:** Orchestrátor volal `Bash` (`645×`) a `PowerShell` (`89×`) po jednom úkonu (`pool.py status`, `pool.py next`, `branch-scope.py`, `check.ps1`, `verify-hygiene.ps1`, `git merge-tree`, `trim-handover.py`, `audit-memory-layer.py`, `22×` `cat` na dočasné výstupy v `Temp/claude/...`). Navíc `end_handover` běží až v maximálně nafouknutém kontextu (`130k–213k`), takže `7,6 %` inferencí dělá `11,7 %` odhadované ceny.
- **Dopad:** Průměrně ~`61` inferencí na jednu relaci orchestrátora (špičky `86`, `91`, `125`) a kvadraticky rostoucí `cache_read` (`90,33M`).

### BUG-04: Údržba wiki a RAG po každém ticketu pálí ~20 % orchestrátora na Opus `high`
- **Kde:** `.claude/skills/wi-orchestrator/SKILL.md:40`, `agent_pool/shared/prompts/orchestrator-review.md:8`.
- **Nález:** Po každém schváleném ticketu orchestrátor ručně čte a edituje wiki stránky, `index.md`, `log.md`, `rag-evaluation.v1.json` a postupně pouští `lint-wiki.js`, `build-rag-index.js`, `evaluate_rag.py` a `rag-query.js`. Za týden to stálo `154` inferencí (`19,5 %` z `792`).
- **Dopad:** Rutinní dokumentační a indexační kroky pálí nejdražší model místo workerů nebo jednorázového dávkového wrapperu.

### BUG-05: Rozpor v šablonách promptů orchestrátora
- **Kde:** `agent_pool/shared/prompts/orchestrator-review.md:8` vs. `D:\workspace\zonio_app\tools\agents\pool-supervisor.js:1165`.
- **Nález:** `orchestrator-review.md:8` přikazuje „Text každého startovacího promptu vlož do závěrečné odpovědi v code blocku a nad něj napiš složku…“, zatímco `ORCH_RULES` v supervizoru to v téže výzvě zakazují („Startovací prompty nevypisuj uživateli k ručnímu vložení.“).
- **Dopad:** Zbytečné myšlení a výstupní tokeny; mimo supervizor vs. pod supervizorem je pravidlo rozporné.

---

## Skupina B — QA skill (`wi-qa`), QA subagent a QA/review nástroje (`what_if`)

### BUG-06: Živé outcome testy (PD-009) nemají jednotný jednopříkazový smoke wrapper
- **Kde:** `.claude/skills/wi-qa/SKILL.md`, `.claude/agents/wi-qa-run.md`, orchestrátorové běhy `outcome_test` (`124` inferencí / `15,7 %`).
- **Nález:** Při ověřování PD-009 orchestrátor opakovaně spouští server/klienta/lab, polluje porty, čte více logů a ručně volá `TaskStop` (u dávky `WI-067+WI-056` celkem `125` inferencí a `213k` kontextu). Navíc `wi-qa-run` je zablokovaný přes `BUG-02`.
- **Dopad:** Vysoká spotřeba inferencí při review a riziko úniků procesů/portů.

### BUG-07: `run-lab.ps1 -OracleMutant` má zastaralý `ValidateSet`
- **Kde:** `tools/whatif-workshop/run-lab.ps1:34-35`; `agent_pool/shared/follow-ups.md:165`.
- **Nález:** `[ValidateSet('', 'create-no-listener', 'cover-build-panel', 'spawn-broken', 'cover-popup')]` nezná novější mutanty z WI-065/066 (`values-ignore-telemetry`, `dash-empty`), které proto jdou spustit jen přes env proměnnou `WHATIF_ORACLE_MUTANT`. `wi-qa/SKILL.md:20` uvádí jen staré dva mutanty.
- **Dopad:** Nekonzistentní CLI vs env ovládání v `wi-qa` a v briefech ticketů.

### BUG-08: `zonio-preflight-selftest` v `check.ps1` závisí na stavu `artifacts/wi015/build`
- **Kde:** `tools/whatif-workshop/test-zonio-preflight.ps1:70-78`, `:204-207`; `tools/whatif-workshop/run-lab.ps1:135`; `agent_pool/shared/follow-ups.md:158, 167`; `agent_pool/shared/orchestrator-state.md:8`.
- **Nález:** Po merge Unity ticketu zůstává na `main` v git-ignored `artifacts/wi015/build` starší build bez odpovídajícího `whatif-build-stamp.json`. `run-lab.ps1 -DryRun` pak vrací exit `3` a `check.ps1` padá (`44/45`), dokud orchestrátor ručně nezkopíruje build z worktree nebo nespustí `build-client.ps1`.
- **Dopad:** Falešné selhání `check.ps1` na `main` při každém merge Unity ticketu a zbytečné opravné tahy orchestrátora.

### BUG-09: `measure-reality1*.ps1` kontrolují build stamp až po zamčení slotu notebooku
- **Kde:** `tools/whatif-workshop/env.ps1:3-5` (`Use-NotebookSlot` + `Assert-NoMeasureLock`), `tools/whatif-workshop/measure-reality1.ps1:12-25`, `tools/whatif-workshop/measure-reality1-assembly.ps1:13-26`; `agent_pool/shared/follow-ups.md:155`.
- **Nález:** Oba měřicí skripty dot-sourcují `env.ps1` (ř. `12` / `13`), což na `env.ps1:4` okamžitě převezme `.git/nightracer-slot.lock`, ještě před voláním `Test-ClientBuildStamp` (`measure-reality1.ps1:15-25`, `measure-reality1-assembly.ps1:16-26`). Výjimka na zastaralém buildu nechá zámek viset do dalšího běhu.
- **Dopad:** Zbytečné zamykání a falešné „stale lock“ stavy při QA měřeních.

### BUG-10: `oracle/console-dash.json` pod `-Upstream none` neověří offline obrazovku
- **Kde:** `tools/whatif-workshop/oracle/console-dash.json:6-15`, `.claude/skills/wi-qa/SKILL.md:29`, `agent_pool/shared/follow-ups.md:164`, `agent_pool/shared/orchestrator-state.md:7`.
- **Nález:** `console-dash.json` má `requires: ["reality1", "upstreamLive", "canAssemble"]` a krok `waitReady` (`:6-15`), takže pod `-Upstream none` končí `INVALID RUN` a offline banner `UPSTREAM OFFLINE` neověří. V review WI-066 ho orchestrátor musel obcházet ad-hoc scénářem.
- **Dopad:** Regrese offline stavu dashboardu není pokrytá stálým oracle scénářem.

### BUG-11: V `wi-qa` a `wi-worker` chybí cesta k `tools/game-unity/compile-check.ps1`
- **Kde:** `.claude/skills/wi-qa/SKILL.md:17-22`, `.claude/skills/wi-worker/SKILL.md:25, 34`, `agent_pool/shared/follow-ups.md:166`.
- **Nález:** Skript leží v `tools/game-unity/compile-check.ps1`, ale worker WI-066 ho hledal v `tools/whatif-workshop/` a bránu vynechal.
- **Dopad:** Vynechaná kompilační brána u Unity ticketů a nutnost zásahu reviewerem.

### BUG-12: `wi-qa/SKILL.md` nepokrývá nově zavedenou praxi z WI-064..WI-074
- **Kde:** `.claude/skills/wi-qa/SKILL.md:16-44`.
- **Nález:** Chybí zde: (a) postup s `WHATIF_ORACLE_MUTANT` / jednotným `-OracleMutant`, (b) pravidlo, jak ověřit offline stav, když `waitReady` vyžaduje živý upstream, (c) odkaz na `tools/game-unity/compile-check.ps1` a postup s `artifacts/wi015/build` po merge Unity ticketu, (d) požadavek na deterministický jednopříkazový smoke běh pro reviewera (místo ručního pollování v chatu orchestrátora).
- **Dopad:** Každá další relace zjišťuje stejná omezení znovu v drahém kontextu.

---

## Skupina C — Znalostní a testovací nástroje (`what_if`)

### BUG-13: Duplicitní export `search` v `rag-query.js`
- **Kde:** `tools/knowledge/rag-query.js:1157-1160`; `agent_pool/shared/follow-ups.md:153`.
- **Nález:** `module.exports` obsahuje `search` dvakrát (ř. `1158` a `1160`).

### BUG-14: Flaky časový test `ZonioObserverTests.cs:142` pod zátěží CPU
- **Kde:** `tests/WhatIf.Workshop.Server.Tests/ZonioObserverTests.cs:139-149` (`WaitForStateAsync(..., 5000)` + `check("CURSOR_EVICTED ...", ...)` na ř. `142`); `agent_pool/shared/follow-ups.md:131`.
- **Nález:** Test čeká pevným timeoutem `5000` ms (`WaitForStateAsync` na ř. `139`), takže při souběžném `dotnet build` / zátěži CPU občas vyprší dřív (`CURSOR_EVICTED … resync=False`) a vyžaduje opakování `check.ps1` orchestrátorem.

---

## Poznámka mimo kód (`pool-dohled` a ruční relace)
- Ruční relace a `pool-dohled` na `opus-5-5` tvořily tento týden dalších `981` inferencí. Podle `D:\workspace\.claude\skills\watch-the-watcher\SKILL.md` §1 má dohled běžet na lehčím modelu (`sonnet`) a při růstu kontextu nad `~150k` obnovovat relaci (jedna ze dvou dohledových relací `b3e290ba` už na `claude-sonnet-5-5` běží).
