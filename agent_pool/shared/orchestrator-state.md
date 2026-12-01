# What If — orchestrator handover

Přepisuje se (ne připisuje) na konci každé relace orchestrátora. Nástroj: `python -X utf8 -I tools/review/trim-handover.py` (limit 12 kB). Doslovné verdikty uživatele patří do `decisions/USER_DECISIONS.md`, ne sem.

## Resume here
**2026-12-01 odpoledne (orchestrátor Claude Opus 5.5, ruční relace):** uživatel: „agy pipeline splnila úkoly jen povrchně“, podklad `research/claude/dilna-defects-intake-20261201.md` (U1–U10, P1–P7, T1–T23).
- **WI-061 `done`** (merge, review `agent_pool/shared/reviews/WI-061.md`, guard probe `.kn5` → hygiene FAIL, check 37/37, compile-check 0); wiki `what-if-planet-viewer`, `worldgen` doplněny. Dříve dnes WI-054 `done`, runner D-046 (Claude výchozí, Claude + agy paralelně, `routing.strategy: spread`), `.agents/skills.json` pro agy.
- **Briefy podle podkladu:** WI-055 + subagent `wi-qa-run` (P4/T15), `--oracle-mutant` místo Zonio `mutate.js` (T16), konvence logů (T18), runner vynucen `claude` (oracle, na kterém stojí další review); WI-056 + kurzor/Tab po `//panel` (U2), popisek majáku (U7), důvod zakázané akce (T19); WI-057 acceptance X/I/N, ≥ 5 citací, výsledkový test u navržených ticketů, pokrytí U6/U8/U9.
- **Nový WI-062** (P0, runner `claude`): `pool.py approve` jen s verdiktem PASS/FAIL/NEMĚŘENO/VÝJIMKA ke každému acceptance kritériu (T13), `trim-handover.py` hlídá necommitnutý stav poolu (T14), údržba T21. `next` = WAIT (kapacita plná).
- **D-047 (uživatel: „T17 ano, T22 rozhodni“):** T17 = hook `pin-subagent-model.js` v `.claude/settings.json` (PD-008 doplněno); T22 = **ADR-018** sdílené úložiště `D:/workspace/shared-assets` mimo oba repozitáře (provenance v repu, fáze 1 junctiony do race_game bez přesunu, fáze 2 přesun před vyřazením race_game). Implementace **WI-063** (P1, runner `claude`, WAIT na slot). Wiki `decision/shared-asset-store.md`; dočasná výjimka cesty `D:/workspace/shared-assets` v `memory-rules.v1.json` (odstraní WI-063).
- **Předáno (fronta, nic nespuštěno):** WI-055 (`runner=claude gpu=yes`, worktree srovnaný s main), WI-057, WI-058, WI-060 (research, `runner=auto`, bez GPU). Pipeline OFF.

## Stav poolu
- queued: WI-055, WI-057, WI-058, WI-060. `todo`: WI-056 (dep WI-055), WI-059 (dep WI-058), WI-062 a WI-063 (čekají na slot).
- `review`: WI-017 (stopka uživatele 2026-11-28). `blocked`: WI-008 (zrušen), WI-043 (rozpad E1–E4 až z WI-058..060).

## Decisions inbox (user)
- Podklad chyb Dílny 2026-12-01 zpracován (briefy WI-055..057, WI-062); T17 a T22 rozhodnuty (D-047, ADR-018). Fáze 2 ADR-018 (přesun dat, záloha binárek) až před vyřazením race_game — tehdy otázka pro uživatele.
- Otevřené z dřívějška: datová páteř `zonio:261`, CC0 dat Dílny (F4), katalog `PROVISIONAL`/`CALIBRATED`, `audit/` jen rejstřík ID, velikost věže WI-016; WI-017 rework až po stopce.

## Pending from the user
- ~~Zapnutí pipeline~~ hotovo 2026-12-01 15:58 (uživatel: „ok, zapni pipeline“): supervizor bez `--adopt` (WI-017 má stopku) a bez `--kick`; WI-055 claude sonnet, WI-057 agy, WI-058/060 ve frontě.
- Push do `projectzonio/what_if` i `zonio_app`: nepushovat, vše lokálně.
- Disk C: (PD-007): nezapisovat, nemazat; `TEMP`/`TMP`/`TMPDIR` jen per proces na `<worktree>/artifacts/tmp/temp`.

## Next step
1. Po zapnutí pipeline spustí supervizor WI-055 (Claude, GPU) a souběžně research (spread → agy). Review WI-055: spusť oracle sám (`run-lab.ps1 -Oracle`, PASS + mutant FAIL + bez upstreamu INVALID RUN), pak `wi-qa` do `wi-orchestrator` (follow-up WI-054).
2. Review research WI-057/058/060: ≥ 5 citací otevřít a porovnat; WI-057 rozpad → implementační tickety s oracle scénáři (U6, U8, U9).
3. Při volném slotu `pool.py handoff WI-062`, potom `WI-063` (obojí `launch-line --runner claude --gpu no`); po WI-055 `done` handoff WI-056.
4. Follow-upy: T20 (`context-router.js` v what_if relacích `--explain`), zbytky KN5 z review WI-061.
5. Na konci relace `wi-cleanup` audit, `trim-handover.py` a přepiš tento soubor.
