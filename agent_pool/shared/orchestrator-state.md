# What If — orchestrator handover

Přepisuje se (ne připisuje) na konci každé relace orchestrátora. Nástroj: `python -X utf8 -I tools/review/trim-handover.py` (limit 12 kB).

## Resume here
**2026-11-27 ~13:24 (orchestrátor pod supervizorem): Schválen a mergnut `WI-037` (kontrakt obousměrného sestavování jednotek + `ADR-017`, `37/37` runnerů, `44/44` RAG eval), odblokován a znovu předán `WI-036` (`sonnet/medium`, `--gpu no`), založeny `WI-038`..`WI-040` a předán `WI-038` (`sonnet/medium`, `--gpu no`) do plné kapacity 2/2 workerů (`a618b3d`).**
- **Schválen `WI-037` (`agent/claude/WI-037` -> `main`, review `agent_pool/shared/reviews/WI-037.md`):**
  - Vytvořeny `architecture/workshop/ZONIO-UNIT-ASSEMBLY-CONTRACT.md` a `decisions/ADR/ADR-017-workshop-bidirectional-units.md`, doplněno `decisions/ADR/README.md`.
  - Směr `D-044` bod 2 `Accepted`, technický zápisový kontrakt i `ADR-017` bod 3 `Proposed`; pojistky `agent-capabilities.v1.json:19-25` (`gate.configcmd` vs `gate.configcmd.real`, `AA:BB:CC:DD:EE:*`, `zonio/sim/...`, `controllers.db`) zachovány; všechna prahová čísla (`1000 ms`, `4 Hz / 250 ms`, `45 s`, `1000` záznamů) označena jako `návrh, nezměřeno`.
  - Aktualizovány `wiki/entity/workshop.md`, `wiki/concept/planetary-engine-research.md`, `wiki/index.md`, `wiki/log.md` a `tools/knowledge/rag-evaluation.v1.json` (`lint-wiki.js` 0 fatal, `evaluate_rag.py` `44/44 pass`).
- **Předané tickety (čekají na doběhnutí pod supervizorem, kapacita 2/2, disjunktní write scope):**
  - `WI-036` (`Implementation`, `sonnet/medium`, `--gpu no`, job `20261127T122342302270Z_WI-036`, worktree `D:\workspace\what_if-worktrees\claude-WI-036`, prompt `agent_pool/shared/prompts/WI-036.md`, vlastní `experiments/zonio-lab-ab/**`): odblokováno rozhodnutím orchestrátora (`D-044` bod 1) — přidat `arduino_shim\src\Preferences.cpp` do `$GroupMain` v `D:/workspace/zonio_app/simulace/fw_twin_cpp/build_grow_led_v4.ps1` (lokální commit v `zonio_app/simulace`, bez pushe), přebuildit `fw_twin_grow_led_v4_candidate.exe` (`fw_twin_weather_candidate.exe` již přebuilděno `651776 B`, SHA-256 `AB9E8038...`), spustit `ab_wi036_live` (`30 s`) a zapsat `experiments/zonio-lab-ab/{RESULTS.md,summary.json}`. (`main` mergnut do worktree `claude-WI-036`.)
  - `WI-038` (`Implementation`, `sonnet/medium`, `--gpu no`, job `20261127T122343098710Z_WI-038`, worktree `D:\workspace\what_if-worktrees\claude-WI-038`, prompt `agent_pool/shared/prompts/WI-038.md`, vlastní `src/WhatIf.Workshop.Server/**`, `data/workshop/modules.reality1.v0.json`, `architecture/workshop/PROTOCOL-v0.md`, `tests/WhatIf.Workshop.Server.Tests/**`): Krok 2 z `WI-037` §7 — `ZonioUnitRegistry`, `ZonioControlClient`, `ZonioRequestStore`, `/v0/zonio/{units,units/{id}/remove,links,requests/{id}}`, `WS zonio-units-delta` + `zonio-request-status`, `idempotencyKey`, kill/restart recovery, sim-only pojistky, testy proti mock upstreamu a oprava `PROTOCOL-v0.md:5`.
- **Nové `todo` tickety z rozpadu `WI-037` §7:**
  - `WI-039` (`P1`, `sonnet`, závisí `WI-037`): volitelné rozšíření `zonio_app/simulace/fw_twin_cpp/viz/*` o HTTP `link.create`/`link.remove`/`fw.close` a `/ai/v1/families` (uvolnit až po dokončení `WI-036`).
  - `WI-040` (`P0`, `sonnet`, `--gpu yes`, závisí `WI-038`): Krok 3 v `engine-unity/WhatIf` (`ZonioUnitAssembler`, `ZonioBuildPanel`, 1080p měření).
- **Stav ostatních ticketů:** `34` `done`, `1` `review` (`WI-017` — čeká na ruční jízdu uživatele v `race_game`, neblokuje), `1` `blocked` (`WI-008` — zrušen uživatelem), `2` `queued` (`WI-036`, `WI-038`), `2` `todo` (`WI-039`, `WI-040`).
- **Disk C: (PD-007):** nezapisovat a nemazat. `TEMP`/`TMP`/`TMPDIR` vždy jen pro daný proces na `<worktree>/artifacts/tmp/temp`. Tato relace na C: vědomě nic nezapsala ani nesmazala (kromě systémových logů samotného harnessu).

## Decisions inbox (user)
- **Nezodpovězené otázky z 2026-11-25 (neblokují `WI-036`/`WI-038`):**
  - `TEMP` v `scripts/_common.ps1` přímo (odpověď ano -> malý ticket `sonnet/medium`).
  - Datová páteř (`zonio:261`), CC0 pro data Dílny (doporučení odložit na F4), katalog `PROVISIONAL`/`CALIBRATED` pro Realitu 2, zda `audit/` je jen rejstřík ID.

## Pending manual tests
- **WI-017 jízda v motokárové hale** (neblokuje žádný ticket): v `D:/workspace/race_game-worktrees/claude-WI-017` spustit `powershell -NoProfile -ExecutionPolicy Bypass -File tools/whatif-workshop/run-manual.ps1 -Kart`. Otázky: vyjede auto z boxů a dá se objet kolo? Drží bariéry? Nejsou zatáčky R = 5 m moc ostré? Běží obraz plynule?

## Pending from the user
- Push do `projectzonio/what_if` i `zonio_app`: nepushovat, vše zůstává lokálně (včetně lokálního commitu `61a133b` a navazujícího commitu `build_grow_led_v4.ps1` v `zonio_app/simulace`).

## Next step
1. **Zrevidovat doběhnuté `WI-036` a `WI-038`:**
   - `WI-036`: ověřit `branch-scope.py`, lokální commit `build_grow_led_v4.ps1` a čistý sledovaný strom `zonio_app` (bez pushe), aktualizované `fw_twin_grow_led_v4_candidate.exe` + `fw_twin_weather_candidate.exe`, `ab_wi036_live` (`observations > 0` bez HTTP 500), `experiments/zonio-lab-ab/{RESULTS.md,summary.json}`, `tools/zonio-lab/test.mjs`, `verify-hygiene.ps1`, `check.ps1`; mergnout, `pool.py approve`, doplnit wiki `workshop.md` + `external-tools-zonio.md`.
   - `WI-038`: ověřit `branch-scope.py`, `WhatIf.Workshop.Server.Tests` (Směr A/B, `idempotencyKey`, kill/restart recovery, pojistky `403`/`501`, Realita 2 `404`), zachování `src/WhatIf.Workshop/**` a `0` NuGetů, opravu `PROTOCOL-v0.md:5` (`follow-ups.md:51` -> označit `[x]`), `verify-hygiene.ps1`, `check.ps1`; mergnout, `pool.py approve`, aktualizovat wiki `workshop.md`.
2. **Po schválení `WI-036` a `WI-038`:** připravit briefy a uvolnit `WI-039` (`zonio_app` HTTP `link.create`/`link.remove`/`fw.close` + `/ai/v1/families`, `sonnet/medium`, `--gpu no`) a `WI-040` (`Unity` Dílna `ZonioUnitAssembler` + `ZonioBuildPanel` + 1080p měření, `sonnet/medium`, `--gpu yes`).
3. **Po verdiktu jízdy `WI-017`:** OK -> přenést/mergnout `KartTrack.cs` + `WorkshopKart` do `what_if`, `pool.py approve WI-017`, aktualizovat wiki `workshop`; FAIL -> `## Rework 2` v `race_game`/`what_if`.
