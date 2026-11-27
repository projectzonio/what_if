# What If — orchestrator handover

Přepisuje se (ne připisuje) na konci každé relace orchestrátora. Nástroj: `python -X utf8 -I tools/review/trim-handover.py` (limit 12 kB).

## Resume here
**2026-11-27 ~20:03 (orchestrátor pod supervizorem): Schválen a mergnut `WI-053` (`ZonioDupontWireRenderer.cs`, `ZonioUnitAssembler.cs`, `ZonioBuildPanel.cs`, `mock-zonio-upstream.mjs`), aktualizována wiki + RAG (`59/59 pass`). Žádný další připravený ticket v `pool.py next` nezbývá (`50 done`, `1 review`, `2 blocked`) — čeká se na rozhodnutí uživatele (`WAIT_USER`).**
- **Schválen `WI-053` (`agent/claude/WI-053` `7f6de37` -> `main`, review `agent_pool/shared/reviews/WI-053.md`):**
  - `tools/whatif-workshop/mock-zonio-upstream.mjs`: doplněna obsluha `action === 'link.create'` a `'link.remove'` v `handleControl()` podle kontraktu `ZonioControlClient.cs:638-725` (uzavřen nález z `WI-052` v `follow-ups.md`).
  - `engine-unity/WhatIf/Assets/Scripts/Workshop/ZonioDupontWireRenderer.cs` (+ `.meta`): `public sealed class ZonioDupontWireRenderer : IDisposable` se sdílenými cube/cylinder meshi a předalokovanými signálními materiály (`ShadowCastingMode.Off`, bez `Collider`ů), kvadratické Bézierovy oblouky (`DupontWireSpec`, `DefaultSegments = 10`, rozměry označené `návrh, nezměřeno`) s M/F koncovkami pro vnitřní zapojení jednotky (deska `<unitId>:pin:<pinId>` <-> moduly / napájecí lišty protoboardu `<unitId>:<subComponentId>:pin:<pinId>`) i meziunitové `ZonioUnitLinkDef` (`hatchery_c6` -> `pwm_tester_s2`, signál + `gnd`).
  - `ZonioUnitAssembler.cs` + `ZonioBuildPanel.cs`: přestavba vodičů pouze v `Rebuild(floorIndex)`, vystaveno `ActiveDupontWireCount` (`| Wires: <N>` v `_capText`), zachována izolace Reality 2 (`enabled=false`), `ActiveUnitVisualCount`, `ActiveLinkVisualCount` a `Link_<linkId>`; `Workshop.unity` zůstalo čisté.
  - Brány ve worktree `claude-WI-053`: `branch-scope.py` (`failures=0, unlisted=1`), `verify-hygiene.ps1` (`1963 files clean`), `compile-check.ps1` (`0` chyb), `check.ps1` (`37/37` v `90 s`, exit 0). Měření v Unity (`artifacts/wi053/build-measure.log`, `artifacts/wi040/*`): `build-client.ps1` exit 0; `measure-reality1-assembly.ps1` exit 0 (`createStatus`/`linkStatus`/`removeStatus = confirmed`, `NEW_RUN` `run_002`, Realita 2 `enabled=false`, 1080p patro 0 `P95 = 3.049 ms`, patro 5 `P95 = 2.593 ms`, `PeakWorkingSet64 = 317.45 MB`); `measure-reality1.ps1` exit 0 (`writeCount = 0`, `3.007` / `2.555 ms`, `313.73 MB`).
- **Wiki & RAG:** aktualizovány `wiki/entity/workshop.md` (`sources:` doplněno o `reviews/WI-053.md` a `ZonioDupontWireRenderer.cs`), `wiki/log.md`, `agent_pool/shared/follow-ups.md` a `tools/knowledge/rag-evaluation.v1.json` (`wi-zonio-dupont-wire-renderer`); `lint-wiki.js` (`0` fatal), `build-rag-index.js` (`5279 chunks`), `evaluate_rag.py` (`59/59 pass`), `rag-query.js` vrací `workshop.md` #1.
- **Stav poolu:** `50` `done`, `1` `review` (`WI-017` — čeká na ruční jízdu uživatele v `race_game`), `2` `blocked` (`WI-008` zrušen; `WI-043` čeká na ruční elektro validaci uživatele), `0` `todo` / připravených ticketů (`pool.py next` prázdné).
- **Disk C: (PD-007):** nezapisovat a nemazat. `TEMP`/`TMP`/`TMPDIR` vždy jen pro daný proces na `<worktree>/artifacts/tmp/temp`.

## Decisions inbox (user)
- **ADR-017 bod 3 (`Proposed` -> doporučeno přijmout `Accepted`):** po schválení celé série Reality 1 (`WI-038`..`040`, živý E2E `WI-046`, `WI-049`, `WI-051`..`053`) je zápisový i 3D vizuální kontrakt (`architecture/workshop/ZONIO-UNIT-ASSEMBLY-CONTRACT.md`, `decisions/ADR/ADR-017-workshop-bidirectional-units.md` bod 3) ověřený; doporučeno přijetí `ADR-017` bodu 3 (`Accepted`, prahové konstanty zůstávají `návrh, nezměřeno`).
- **Elektro lane GATE (validace `WI-041` + `WI-042` před odblokováním `WI-043`):**
  - Z `WI-041` (`research/claude/wi041-elektro-architecture.md` §5.2): (1) rozsah `v1` (`TN-S` vs `TN-C`/`TN-C-S`, `cos φ`, nesymetrie), (2) napěťové hladiny (`22 kV -> 400/230 V AC -> 24/12/5/3.3 V DC + PoE 48 V`), (3) povinné ochrany (`B`/`C`, `gG`, `RCD`, `SPD`), (4) měřicí nástroje v Unity, (5) přísnost stavebních pravidel (sloupy, požární ucpávky, plnění žlabů), (6) schválení zjednodušené tabulky průřezů `0.5–240 mm²`.
  - Z `WI-042` (`research/claude/wi042-elektro-mtp-hdo.md` §5.1–§5.2): (1) práh přechodu přímé vs. nepřímé měření (A/kW), (2) jmenovitá hodnota `FU01` a potvrzení napájení `HDO`/`OR` za `FU01`, (3) funkce `BS` v `ELM`, (4) polarita/fail-safe `K1` (`N 0%` `NO` vs `NC`) a modelování beznapěťového kontaktu `OR`/`HDO`, (5) rozdíl čárkované `TUV (AKU)` vs plné `PV (TUV)`, (6) převod/třída přesnosti `MTP` a průřezy k `ZS`, (7) potvrzení oddělení VN/VVN areálu od nn rozváděče `<= 100 kW` + případný souhlas ke stažení PDF příloh ČEZ Distribuce (`schema_4.pdf`, `schema_5.pdf`, `vp_b_pripojovaci_podminky.pdf`, `vp_03-stavy-povelovych-rele-prijimace-hdo.pdf`, `pripojovaci_podminky_nn.pdf`).
- **Další otevřené otázky pro uživatele (neblokují, ale čekají na verdikt):** `TEMP` v `scripts/_common.ps1`, datová páteř (`zonio:261`), CC0 pro data Dílny (odložit na F4), katalog `PROVISIONAL`/`CALIBRATED` pro Realitu 2, zda `audit/` je jen rejstřík ID, velikost věže `WI-016` pro založení ticketů venkovní střelnice 300 m / trafostanice.

## Pending manual tests
- **WI-017 jízda v motokárové hale**: v `D:/workspace/race_game-worktrees/claude-WI-017` spustit `powershell -NoProfile -ExecutionPolicy Bypass -File tools/whatif-workshop/run-manual.ps1 -Kart`.
- **Elektro validace (`WI-041` + `WI-042`)**: ruční kontrola architektury (`research/claude/wi041-elektro-architecture.md` §5.2) a schématu/zapojení `MTP/HDO/OR` (`research/claude/wi042-elektro-mtp-hdo.md` §5.1–§5.2) uživatelem před odblokováním `WI-043`.

## Pending from the user
- Push do `projectzonio/what_if` i `zonio_app`: nepushovat, vše zůstává lokálně (včetně lokálních commitů `61a133b`, `fdfb99a`, `c68dee6` v `zonio_app/simulace`).

## Next step
1. **Po doručení rozhodnutí uživatele (Decisions inbox):**
   - `ADR-017` bod 3 (`Accepted`?) -> aktualizovat `decisions/ADR/ADR-017-workshop-bidirectional-units.md` a `decisions/DECISION_LOG.md`.
   - Elektro validace `WI-041` + `WI-042` -> odblokovat `WI-043` (`pool.py retry WI-043`), aktualizovat brief a předat `WI-043` (+ případný rozpad `E1`–`E4`).
   - Verdikt jízdy `WI-017` -> OK: přenést/mergnout `KartTrack.cs` + `WorkshopKart` do `what_if`, `pool.py approve WI-017`, aktualizovat `wiki/entity/workshop.md` a založit/uvolnit vykreslení venkovních parcel (`WI-025`). FAIL: `## Rework 2`.
   - Volitelně po potvrzení `WI-016`: založit tickety pro venkovní střelnici 300 m a parcelu trafostanice/generátorů (`follow-ups.md:21`).
