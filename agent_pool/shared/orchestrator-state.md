# What If — orchestrator handover

Přepisuje se (ne připisuje) na konci každé relace orchestrátora. Nástroj: `python -X utf8 -I tools/review/trim-handover.py` (limit 12 kB; exit 3 = necommitnutý stav poolu → commitni, pak `--check` = 0). Doslovné verdikty uživatele patří do `decisions/USER_DECISIONS.md`, ne sem.

## Resume here
**2026-12-01 ~21:00 (orchestrátor pod pipeline, Claude Opus 5.5; dávka WI-062 + nevyřízený WI-055):**
- **WI-062 `done`** (merge `bc05b0e`, review `agent_pool/shared/reviews/WI-062.md`): brána `pool.py approve` (review = první `--evidence`, sekce `## Acceptance`, řádek PASS/VÝJIMKA na kritérium), `pool.py review-template`, `trim-handover.py` exit 3/4. Ověřeno vlastními testy + 5 vlastními mutanty (všechny shodí test). Šablony promptů teď nesou `$sources` (odkaz na PD-002), legacy přepis v `make-prompt.py` smazán (`48e4426`).
- **WI-055 `done`** (merge `80f67b3`, review `agent_pool/shared/reviews/WI-055.md`): reviewer přebuildil klienta (build workera byl starší než `WorkshopAutomation.cs`), sám spustil oracle: PASS / mutant FAIL / bez upstreamu INVALID RUN + `dashboard-unreachable` PASS; gates zelené. Kritéria 4 (dashboard OpenURL — směr změněn uživatelem) a 7 (subagent `wi-qa-run` — supervizor zakázal subagenty) jako VÝJIMKA s náhradním důkazem.
- **Směr Dílny uživatele 2026-12-01 (16:10/16:20) propsán:** `USER_DECISIONS.md` § „směr Dílny“ doslova; WI-056 přepsán (pravé panely se **ruší**, `//dash` pryč, oracle scénáře panelů → konzolové; brief § „Změna směru — 2026-12-01“); nové tickety **WI-064** (server telemetrie, WI-057 A), **WI-065** (klient `//values`, WI-057 B), **WI-066** (dashboard = herní obrazovka), **WI-067** (preflight `-Upstream zonio`: IP v `.env`, readiness, token).
- **Předáno:** WI-059 (research, sonnet/medium, manuály SolaX zkopírovány do worktree). WI-063 předán minulou relací. Oba ve frontě supervizoru.
- Wiki dluh splacen: `workshop-elektro` §3–4 (WI-058/060), `workshop` (WI-057, QA lab WI-055, směr), `workflow-tools` (brána approve), `agent-skills` (`wi-qa`); lint 0 fatal, RAG 65/65, audit PASS.

## Stav poolu
- `review`: WI-017 (stopka uživatele 2026-11-28). Fronta: WI-063 (impl.), WI-059 (research) = 4/6 jednotek (PD-005).
- `todo` připravené (WAIT na slot): **WI-056** (P0, GPU, dep hotová), WI-064 (P1, bez GPU), WI-067 (P1, bez GPU, S). Čekají na závislost: WI-065 (WI-064 + WI-056), WI-066 (WI-065).
- `blocked`: WI-008 (zrušen), WI-043 (rozpad E1–E4 z WI-058/060 — viz follow-ups).

## Decisions inbox (user)
- **2026-12-01 ~20:30, AI dohled (spojka):** pipeline byla přerušena limitem Claude a výpadkem internetu; restart supervizoru bez `--adopt`, s `--kick`. Zpracováno touto relací (worktrees WI-055/062 čisté, nic ztraceno).
- **2026-12-01 ~16:10 a ~16:20, uživatel (směr Dílny, PRIORITA; token / IP v `.env`):** zpracováno — viz Resume here a `USER_DECISIONS.md` § „směr Dílny“. `.env` v `zonio_app` z what_if nepřepisovat; přepis IP dělá uživatel (`node D:/workspace/zonio_app/tools/maintenance/sync-bench-ip.js --dry-run` / `--ip <ip>`). WI-067 to diagnostikuje a hlásí, nic nemění.
- **2026-12-01 16:05, uživatel:** orchestraci vede okno supervizoru, ruční relace dělá jen AI dohled (spojku).
- Otevřené z dřívějška: datová páteř `zonio:261`, CC0 dat Dílny (F4), katalog `PROVISIONAL`/`CALIBRATED`, `audit/` jen rejstřík ID, velikost věže WI-016; WI-017 rework až po stopce. Fáze 2 ADR-018 až před vyřazením race_game.

## Pending manual tests
- WI-017 (stopka uživatele 2026-11-28) — žádný předaný ticket na něm nezávisí.

## Pending from the user
- Otázky k rozpadu research (sebrat do jednoho bloku, až budou tickety připravené): WI-057 §7 (rodiny zařízení, Home Sim live/dry, ovládání žaluzie — blokuje WI-057 C/D), WI-058 §5, WI-060 §6 (rozpad WI-043).
- Push do `projectzonio/what_if` i `zonio_app`: nepushovat, vše lokálně.
- Disk C: (PD-007): nezapisovat, nemazat; `TEMP`/`TMP`/`TMPDIR` jen per proces na `<worktree>/artifacts/tmp/temp`.

## Next step
1. Review dávky, kterou supervizor doběhne (WI-063, WI-059): `pool.py review-template WI-0xx > agent_pool/shared/reviews/WI-0xx.md`, vlastní výsledkový test (WI-063: `link-store.ps1` dvakrát, `verify-store.py`, race_game `git status` beze změny), approve přes bránu.
2. Při volném slotu handoff v pořadí **WI-056** (sonnet/high, GPU), **WI-064** (sonnet/high), **WI-067** (sonnet/medium) — briefy mají Prepared handoff; před handoffem `brief-graph-check.py` + `pool.py next`. Po handoffu `launch-line`.
3. Rozpad WI-043 (E1/E2/E-FVE/E-SOLAX/E3/E4 + E-PM-01) z WI-058 §4 / WI-060 §5 a otázky uživatele do jednoho bloku; WI-057 C/D až po odpovědi na §7.
4. Follow-upy: `wi-qa-run` subagent jednou spustit (relace se subagenty), T20 (`context-router.js --explain`), zbytky KN5 z review WI-061, úklid worktree hotových ticketů (WI-054/055/057/058/060/061/062; `wi-cleanup`).
5. Na konci relace `trim-handover.py` (exit 3 = commitni pool) a přepiš tento soubor.
