# What If — orchestrator handover

Přepisuje se (ne připisuje) na konci každé relace orchestrátora. Nástroj: `python -X utf8 -I tools/review/trim-handover.py` (limit 12 kB).

## Resume here
**2026-11-27 ~19:18 (orchestrátor pod supervizorem): Schválen a mergnut `WI-051` (`data/workshop/zonio-boards.v0.json`, `ZonioBoardCatalog.cs`, `GET /v0/zonio/board-catalog`, `JsonUtility` DTO v `ProtocolModels.cs`/`ZonioModels.cs`, `ZonioBoardCatalogTests.cs`), aktualizována wiki + RAG (`57/57 pass`) a připraven + předán `WI-052` (procedurální 3D generátor desek, modulů a protoboardů v Unity).**
- **Schválen `WI-051` (`agent/claude/WI-051` `f60239f` -> `main` `d2c6611`, review `agent_pool/shared/reviews/WI-051.md`):**
  - `data/workshop/zonio-boards.v0.json`: katalog pro všech 6 aktivních SoC z `zrfw` (`esp32`, `esp32c3`, `esp32c6`, `esp32s3`, `esp8266`, `esp32s2`), 12 breakout modulů, 2 protoboardy (`breadboard-400`, `perfboard-50x70`) s roztečí `2,54 mm` a 18 `familyBindings`; všechny odhadnuté rozměry nesou `dimensionsProvisional: true` a označení `provisional` / `navrh, nezměřeno`.
  - `src/WhatIf.Workshop.Server/{ZonioBoardCatalog.cs,ProtocolModels.cs,WorkshopServerHost.cs}` a `engine-unity/WhatIf/Assets/Scripts/Workshop/ZonioModels.cs`: validace unikátnosti ID/pinů a referenční integrity, `FormatTerminalUid` (`<unitId>:pin:<pinId>`), `GET /v0/zonio/board-catalog` (`200` v Realitě 1, `404 zonio-observer-disabled` v Realitě 2), `JsonUtility`-kompatibilní DTO bez `Dictionary<,>`; ověřeno v `tests/WhatIf.Workshop.Server.Tests/{ZonioBoardCatalogTests.cs,Program.cs}`.
  - Brány ve worktree `claude-WI-051`: `branch-scope.py` (`failures=0, unlisted=1`), `verify-hygiene.ps1` (`1953 files clean`), `dotnet format` (exit 0), `compile-check.ps1` (`0` chyb), `check.ps1` (`37/37` v `90 s`, exit 0). Unity Editor/Player dle briefu nespouštěn.
- **Wiki & RAG:** aktualizovány `wiki/entity/workshop.md` (`sources:` doplněno o `reviews/WI-051.md`, `data/workshop/zonio-boards.v0.json`, `ZonioBoardCatalog.cs`, `ZonioBoardCatalogTests.cs`), `wiki/index.md`, `wiki/log.md` a `tools/knowledge/rag-evaluation.v1.json` (`wi-zonio-board-catalog`); `lint-wiki.js` (`0` fatal), `build-rag-index.js` (`5238 chunks`), `evaluate_rag.py` (`57/57 pass`), `rag-query.js` vrací `workshop.md` #1.
- **Předán `WI-052` (`Implementation`, `sonnet/medium`, `GPU: ano`):** job `20261127T181729230628Z_WI-052`, worktree `D:\workspace\what_if-worktrees\claude-WI-052`, vlastní `engine-unity/WhatIf/Assets/Scripts/Workshop/{ZonioBoardMeshBuilder.cs,ZonioBoardMeshBuilder.cs.meta,ZonioUnitAssembler.cs,ZonioWorkshopClient.cs,ZonioDesk3D.cs}`. Spouští `build-client.ps1` (pozor na obnovu `Workshop.unity` před commitem) a `measure-reality1-assembly.ps1` (1080p P95 / `PeakWorkingSet64`).
- **Stav ostatních ticketů:** `48` `done`, `1` `review` (`WI-017` — čeká na ruční jízdu uživatele v `race_game`, neblokuje), `2` `blocked` (`WI-008` zrušen; `WI-043` čeká na ruční elektro validaci uživatele), `2` `todo` (`WI-052` queued pro supervizor, `WI-053` čeká na `WI-052`).
- **Disk C: (PD-007):** nezapisovat a nemazat. `TEMP`/`TMP`/`TMPDIR` vždy jen pro daný proces na `<worktree>/artifacts/tmp/temp`.

## Decisions inbox (user)
- **ADR-017 bod 3 (`Proposed` -> doporučeno přijmout `Accepted`):** po schválení zelených implementačních bran Reality 1 (`WI-038`, `WI-039`, `WI-040`, živý E2E `WI-046` `overallOk: true`, `WI-049`, `WI-051`) je technický zápisový a synchronizační kontrakt (`architecture/workshop/ZONIO-UNIT-ASSEMBLY-CONTRACT.md`, `decisions/ADR/ADR-017-workshop-bidirectional-units.md` bod 3) ověřený v kódu; doporučeno přijetí `ADR-017` bodu 3 (`Accepted`, prahové konstanty zůstávají `návrh, nezměřeno`).
- **Elektro lane GATE (validace `WI-041` + `WI-042` před odblokováním `WI-043`):**
  - Z `WI-041` (`research/claude/wi041-elektro-architecture.md` §5.2): (1) rozsah `v1` (`TN-S` vs `TN-C`/`TN-C-S`, `cos φ`, nesymetrie), (2) napěťové hladiny (`22 kV -> 400/230 V AC -> 24/12/5/3.3 V DC + PoE 48 V`), (3) povinné ochrany (`B`/`C`, `gG`, `RCD`, `SPD`), (4) měřicí nástroje v Unity, (5) přísnost stavebních pravidel (sloupy, požární ucpávky, plnění žlabů), (6) schválení zjednodušené tabulky průřezů `0.5–240 mm²`.
  - Z `WI-042` (`research/claude/wi042-elektro-mtp-hdo.md` §5.1–§5.2): (1) práh přechodu přímé vs. nepřímé měření (A/kW), (2) jmenovitá hodnota `FU01` a potvrzení napájení `HDO`/`OR` za `FU01`, (3) funkce `BS` v `ELM`, (4) polarita/fail-safe `K1` (`N 0%` `NO` vs `NC`) a modelování beznapěťového kontaktu `OR`/`HDO`, (5) rozdíl čárkované `TUV (AKU)` vs plné `PV (TUV)`, (6) převod/třída přesnosti `MTP` a průřezy k `ZS`, (7) potvrzení oddělení VN/VVN areálu od nn rozváděče `<= 100 kW` + případný souhlas ke stažení PDF příloh ČEZ Distribuce (`schema_4.pdf`, `schema_5.pdf`, `vp_b_pripojovaci_podminky.pdf`, `vp_03-stavy-povelovych-rele-prijimace-hdo.pdf`, `pripojovaci_podminky_nn.pdf`).
- **Nezodpovězené otázky z 2026-11-25 (neblokují `WI-052`..`WI-053`):** `TEMP` v `scripts/_common.ps1`, datová páteř (`zonio:261`), CC0 pro data Dílny (odložit na F4), katalog `PROVISIONAL`/`CALIBRATED` pro Realitu 2, zda `audit/` je jen rejstřík ID.

## Pending manual tests
- **WI-017 jízda v motokárové hale** (neblokuje `WI-052`): v `D:/workspace/race_game-worktrees/claude-WI-017` spustit `powershell -NoProfile -ExecutionPolicy Bypass -File tools/whatif-workshop/run-manual.ps1 -Kart`.
- **Elektro validace (`WI-041` + `WI-042`)**: ruční kontrola architektury (`research/claude/wi041-elektro-architecture.md` §5.2) a schématu/zapojení `MTP/HDO/OR` (`research/claude/wi042-elektro-mtp-hdo.md` §5.1–§5.2) uživatelem před odblokováním `WI-043`.

## Pending from the user
- Push do `projectzonio/what_if` i `zonio_app`: nepushovat, vše zůstává lokálně (včetně lokálních commitů `61a133b`, `fdfb99a`, `c68dee6` v `zonio_app/simulace`).

## Next step
1. **Zrevidovat doběhnutý `WI-052` (`D:/workspace/what_if-worktrees/claude-WI-052`):**
   - Ověřit `ZonioBoardMeshBuilder.cs`, `ZonioUnitAssembler.cs`, `ZonioWorkshopClient.cs`, `ZonioDesk3D.cs`, že `Workshop.unity` nebyla přepsána, výsledky `measure-reality1-assembly.ps1` (1080p P95 a `PeakWorkingSet64` bez regrese oproti `WI-040`: `3.296 ms` / `2.755 ms`, `292.6 MB`) + `measure-reality1.ps1` (`writeCount == 0`), `compile-check.ps1`, `check.ps1`, `verify-hygiene.ps1` a `branch-scope.py`.
   - Po schválení `WI-052` doplnit `ZonioBoardMeshBuilder.cs` a `reviews/WI-052.md` do `sources:` ve `wiki/entity/workshop.md`, aktualizovat `wiki/log.md` a `rag-evaluation.v1.json`, a připravit + předat `WI-053` (`ZonioDupontWireRenderer.cs` + dupont vodiče mezi svorkami `<unitId>:pin:<pinId>`).
2. **Rozhodnutí uživatele (až dorazí přes Decisions inbox):**
   - `ADR-017` bod 3 (`Accepted`?) -> aktualizovat `decisions/ADR/ADR-017-workshop-bidirectional-units.md` a `DECISION_LOG.md`.
   - Elektro validace `WI-041` + `WI-042` -> odblokovat `WI-043` (`pool.py retry`) a rozpad `E1`–`E4`.
   - Verdikt jízdy `WI-017` -> OK: přenést/mergnout `KartTrack.cs` + `WorkshopKart` do `what_if`, `pool.py approve WI-017`, aktualizovat wiki `workshop` a uvolnit vykreslení venkovních parcel (`WI-025`); FAIL: `## Rework 2`.
