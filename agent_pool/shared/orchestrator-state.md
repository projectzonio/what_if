# What If — orchestrator handover

Přepisuje se (ne připisuje) na konci každé relace orchestrátora. Nástroj: `python -X utf8 -I tools/review/trim-handover.py` (limit 12 kB). Doslovné verdikty uživatele patří do `decisions/USER_DECISIONS.md`, ne sem.

## Resume here
**2026-12-01 16:01 (orchestrátor pod pipeline, Claude Opus 5.5, start dávky):** nic k review; WI-055 (claude sonnet/high, GPU) a WI-057 (agy) `in_progress`, WI-058/WI-060 předány ve frontě supervizoru (worktree připravené). `pool.py next`: WI-062, WI-063 = WAIT (PD-005 6/6 jednotek) — nehandoffováno, čeká na uvolnění slotu. Memory audit PASS (0 dup/0 rozporů/0 mrtvých cest).
- Příští relace (po doběhnutí dávky): review WI-055/057/058/060 podle `## Next step` 1–2, pak handoff WI-062 a WI-063 (`launch-line --runner claude --gpu no`), po WI-055 `done` handoff WI-056, po WI-058 WI-059.
- Dříve dnes (ruční relace): WI-061 a WI-054 `done`; briefy WI-055..057 a WI-062 podle `research/claude/dilna-defects-intake-20261201.md`; D-047 (T17 hook, T22 = ADR-018, implementace WI-063).
- Úklid později: worktree hotových ticketů `claude-WI-001`, `-054`, `-061` (skill `wi-cleanup`), ne během běhu workerů.

## Stav poolu
- `in_progress`: WI-055 (claude, GPU), WI-057 (agy); předané ve frontě supervizoru: WI-058, WI-060. `todo`: WI-056 (dep WI-055), WI-059 (dep WI-058), WI-062 a WI-063 (čekají na slot).
- `review`: WI-017 (stopka uživatele 2026-11-28). `blocked`: WI-008 (zrušen), WI-043 (rozpad E1–E4 až z WI-058..060).

## Decisions inbox (user)
- **2026-12-01 16:05, uživatel ruční relaci:** „a přeber funkci spojky, orchestrátora nasaď pod pipeline, ať funguje usage a handoff“.
  - Ruční orchestrace skončila (commity `172140d`, `0137ea3`); orchestraci od teď vede okno supervizoru, ruční relace dělá jen AI dohled (spojku).
  - Pipeline ON od 15:58 (supervizor bez `--adopt`, WI-017 má stopku). Běží WI-055 (claude sonnet, GPU) a WI-057 (agy); fronta WI-058, WI-060.
  - Hned: `pool.py handoff WI-062` a `WI-063` (`launch-line --runner claude --gpu no`), jakmile to strop 2 workerů pustí; pak skonči (dávka), review po doběhnutí workerů podle `## Next step`.
  - Kvóty 15:58: Claude 5h 70 % (reset 18:09), týden 17 %; agy ~0 %. Pool-monitor běží.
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
