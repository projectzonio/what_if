# What If — orchestrator handover

Přepisuje se (ne připisuje) na konci každé relace orchestrátora. Nástroj: `python -X utf8 -I tools/review/trim-handover.py` (limit 12 kB). Doslovné verdikty uživatele patří do `decisions/USER_DECISIONS.md`, ne sem.

## Resume here
**2026-12-01 (orchestrátor Claude Opus 5.5, ruční relace z `D:\workspace`):** převzetí po WI-054 (paměťová vrstva).
- **WI-054 `done`** (merge `7ff4b25`, review `agent_pool/shared/reviews/WI-054.md`): audit `tools/knowledge/audit-memory-layer.py` PASS a živá mutace → FAIL, check 37/37, hygiene, lint, RAG 59/59. Při převzetí spusť audit (skill `wi-orchestrator` krok 0.4).
- **Runner (D-046):** výchozí Claude, Claude a agy workery paralelně. pool-supervisor má `routing.strategy` (`spread` výchozí | `prefer`), `routing.slots`, `balanceMarginPct`; `agent_pool/supervisor.json` přepnut z agy-only na `auto`/`auto`, prefer `claude`, `spread`. `PS usage --fresh` ukázal: orchestrátor → claude, 1. worker → claude, 2. worker → agy. Vlastník pravidla: `.claude/skills/wi-orchestrator/references/runner-agy.md` § Kdo volí runner.
- **Instrukce pro agy:** `.agents/skills.json` zpřístupní `wi-*` skilly agy bez kopie (ověřeno živě se souborem a bez něj); `runner-agy.md` nese co agy načte samo, tabulku náhrad nástrojů a povinnosti tahu (outbox začíná `Runner:`; výsledkový test spustit sám). Worktree založený před tímto commitem musí `git merge main`.
- `ORCH_RULES` v supervizoru: neověřené neschvalovat, čísla z logu workera nejsou vlastní ověření.
- Pipeline what_if je OFF, supervizor neběží (zapíná uživatel).

## Stav poolu
- `review`: WI-061 (KN5 pryč z what_if, worktree `claude-WI-061`), WI-017 (stopka uživatele 2026-11-28).
- `todo`: WI-055 (worktree `claude-WI-055` na `5dce4f9`, job zrušen), WI-056 (dep WI-055), WI-057, WI-058, WI-059 (dep WI-058), WI-060.
- `blocked`: WI-008 (zrušen), WI-043 (rozpad E1–E4 až z WI-058..060).

## Decisions inbox (user)
- **2026-12-01 (uživatel, doslova):** „V té předchozí session jsem sepsal chyby implementace z agy pipeline, agent navrhnul tickety, ale upřednostnil jsem opravu mem vrstvy. Vytáhni ty problémy a připrav data pro orchestrátora.“ → podklad `research/claude/dilna-defects-intake-20261201.md` (10 chyb Dílny → příčina → WI-055/056/057, 7 požadavků na prostředí, mezery N: Tab u `//panel`, popisek majáku, QA agent pro reviewera, pravidlo „komentáře jako součást kódu“; §5 návrhy úprav nástrojů T1–T23: 12 pokryto/hotovo, 11 otevřených, nejdůležitější T13 approve brána podle acceptance a T14 commit stavu poolu). Mem vrstva hotová → na řadě herní tickety.
- Jinak prázdné po D-046. Otevřené z dřívějška: datová páteř `zonio:261`, CC0 dat Dílny (F4), katalog `PROVISIONAL`/`CALIBRATED`, `audit/` jen rejstřík ID, velikost věže WI-016; race_game cesty mimo KN5 (follow-ups 2026-11-29); WI-017 rework až po stopce.

## Pending from the user
- Zapnutí pipeline what_if (`PS on` / menu) — po něm supervizor spustí review WI-061 a předané workery.
- Push do `projectzonio/what_if` i `zonio_app`: nepushovat, vše lokálně.
- Disk C: (PD-007): nezapisovat, nemazat; `TEMP`/`TMP`/`TMPDIR` jen per proces na `<worktree>/artifacts/tmp/temp`.

## Next step
1. Review WI-061 (`wi-orchestrator` §1): `rg -i kn5` na vlastněných cestách, `scripts/test.ps1`, `compile-check.ps1`, race_game `git status` beze změny; pak wiki `what-if-planet-viewer.md` + index řádek.
2. Re-handoff WI-055: `pool.py handoff WI-055`, ve worktree `git merge main` (dostane `.agents/skills.json` a nový runner), `launch-line --gpu yes` bez `--runner` (rozhodne supervizor). Potom WI-056.
3. Při volném slotu research WI-057 + WI-058 + WI-060 (Research = 1/3 slotu, PD-005; vhodné pro agy).
4. Follow-upy z review WI-054 (`follow-ups.md`): `tests/knowledge` do `scripts/test.ps1`, RAG případ pro paměťovou vrstvu.
5. Na konci relace `wi-cleanup` audit a přepiš tento soubor.
