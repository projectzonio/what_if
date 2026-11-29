# What If — orchestrator handover

Přepisuje se (ne připisuje) na konci každé relace orchestrátora. Nástroj: `python -X utf8 -I tools/review/trim-handover.py` (limit 12 kB). Doslovné verdikty uživatele patří do `decisions/USER_DECISIONS.md`, ne sem.

## Resume here
**2026-11-29 (orchestrátor Claude Opus 5.5, převzetí po Gemini sérii WI-030..053):** Uživatel hlásí, že Dílna prakticky nefunguje a Gemini pipeline ukázala nedostatky prostředí. Průzkum read-only subagenty (PD-008) + vlastní ověření: `research/claude/env-gaps-20261129.md`. Hlavní nález: acceptance WI-038..053 nikdy nežádala akci cestou hráče; v jízdě 2026-11-28 nepřišel z UI ani jeden POST (kurzor zamčený do Tab, UI akce se nelogují); observer čte jen grow-LED běh, Home Sim se nečte.
- **Odpověď uživatele (D-045, doslova v `USER_DECISIONS.md` „Odpovědi uživatele 2026-11-29 (odpověď na decisions inbox)“):** souhlas se vším — PD-009 přijato, runner Claude, příkazy konzole WI-056 (přiřazení funkce = `home.bind`), WI-055 smí převzít `play.ps1`, stažení manuálů SolaX (WI-058), ADR-017 bod 3 `Accepted`. KN5 je NightRacer only → WI-061. **Pořadí: nejdřív paměťová vrstva (WI-054), potom herní tickety.**
- **Předáno (nic nespuštěno):** WI-054 (`D:/workspace/what_if-worktrees/claude-WI-054`, sonnet/high, větev srovnaná na `42ce063`) a WI-061 (`claude-WI-061`, sonnet/medium, GPU kvůli `compile-check.ps1`; disjunktní s WI-054, není herní).
- **WI-055:** job zrušen (`pool.py cancel`), worktree `claude-WI-055` zůstává (na `5dce4f9`) — po WI-054 znovu `pool.py handoff WI-055` + `git merge main` ve worktree + `launch-line --gpu yes`.
- **KN5 inventura (read-only subagent, ověřeno 3 tvrzení):** v gitu žádný `.kn5`/`.acd`, `tools/kn5-unity` ani `src/NightRacer.Kn5` nejsou; race_game bere Workshop ze značky `workshop-v0` a spouští `D:/workspace/what_if/tools/whatif-workshop/run-server.ps1` z pracovní kopie (nepřesouvat). `src/NightRacer.*` jsou sdílené funkce bez KN5 (Unity používá Audio, Nitro, Racing, Streaming, Physics.*).
- **Paměť relace:** `D:/workspace/.claude-memory/D--workspace-what-if/` — `feedback-orchestrator-subagents.md`, `feedback-dev-feedback-surfaces.md`, `project-kn5-nightracer-only.md`, `MEMORY.md`. Sloučení se starými poznámkami v `D--workspace/` dělá WI-054.

## Stav poolu
- queued: WI-054, WI-061. `todo`: WI-055 (worktree připraven), WI-056 (dep WI-055), WI-057, WI-058, WI-059 (dep WI-058), WI-060.
- `review`: WI-017 (stopka uživatele 2026-11-28). `blocked`: WI-008 (zrušen), WI-043 (rozpad E1–E4 až z WI-058..060).
- Pozn.: `pool.py next` simuluje přidělení podle priority — WI-055 (P0) tam ukazuje START a „zabírá“ slot, i když se čeká na WI-054; to je očekávané.

## Decisions inbox (user)
- Prázdné po D-045. Otevřené z dřívějška: datová páteř `zonio:261`, CC0 dat Dílny (F4), katalog `PROVISIONAL`/`CALIBRATED`, `audit/` jen rejstřík ID, velikost věže WI-016; race_game cesty mimo KN5 (follow-ups 2026-11-29); WI-017 rework až po stopce.

## Pending from the user
- Spuštění workerů WI-054 a WI-061 (prompty `agent_pool/shared/prompts/WI-054.md`, `WI-061.md`).
- Push do `projectzonio/what_if` i `zonio_app`: nepushovat, vše lokálně.
- Disk C: (PD-007): nezapisovat, nemazat; `TEMP`/`TMP`/`TMPDIR` jen per proces na `<worktree>/artifacts/tmp/temp`.

## Next step
1. Review WI-054 (`wi-orchestrator` §1): spusť `tools/knowledge/audit-memory-layer.py` sám, otevři 5 přesunutých pravidel a porovnej znění s vlastníkem; ověř FAIL/INVALID RUN testy.
2. Review WI-061: `rg -i kn5` na vlastněných cestách, `scripts/test.ps1`, `compile-check.ps1`, race_game `git status` beze změny; pak wiki `what-if-planet-viewer.md` + index řádek.
3. Po WI-054 `done`: re-handoff WI-055 (viz výše), potom WI-056; při volném slotu research WI-057 + WI-058 + WI-060.
4. Na konci relace spusť `wi-cleanup` audit a přepiš tento soubor.
