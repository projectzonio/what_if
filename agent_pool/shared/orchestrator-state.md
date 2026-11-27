# What If — orchestrator handover

Přepisuje se (ne připisuje) na konci každé relace orchestrátora. Nástroj: `python -X utf8 -I tools/review/trim-handover.py` (limit 12 kB).

## Resume here
**2026-11-27 ~15:41 (orchestrátor pod supervizorem): Schváleny a mergnuty `WI-046` (opravy živého E2E Reality 1: `configgate` retry/MQTT, `canLinkHttp=true` + `link_bridge`, `WorkshopAutomation.cs`) a `WI-047` (`PlotKinds.Range300` v `SiteModel.cs` + testy `SiteLayoutGenerator`), aktualizována wiki (`workshop.md`, `index.md`, `log.md`, `rag-evaluation.v1.json` `53/53`), založen a předán `WI-048` (`sonnet/medium`, `--gpu yes`, max. 1 worker na agy); `WI-043` zůstává `blocked` do ruční elektro validace.**
- **Schválen `WI-047` (`agent/claude/WI-047` -> `main`, review `agent_pool/shared/reviews/WI-047.md`):**
  - `src/WhatIf.Workshop/SiteModel.cs:15`: doplněno `PlotKinds.Range300 = "range-300"`; `SiteLayout.cs:45,107` zachovává zpětně kompatibilní `SiteLayoutGenerator.Range300PlotKind = PlotKinds.Range300` a používá `PlotKinds.Range300`; `tests/WhatIf.Workshop.Server.Tests/Program.cs:257-265,385,400-403` přidává explicitní aserce a přepíná testy. Uzavřen nález `agent_pool/shared/follow-ups.md:62-63`.
  - Brány ve worktree: `branch-scope.py` (`failures=0, unlisted=1`), `verify-hygiene.ps1` (`1928 files clean`), `check.ps1` (`37/37` v `93 s`).
- **Schválen `WI-046` (`agent/claude/WI-046` -> `main`, review `agent_pool/shared/reviews/WI-046.md`):**
  - `ZonioControlClient.cs:453-459,703-753`: `PostGateSelfConfigWithRetryAsync` (`200 ms` retry do `10 s`, vrací ihned `2xx`/`401`/`403`) + `WaitForConfigGateMqttReadyAsync` (čeká na `fw.console` `[MQTT] connected`, `500 ms` grace pro mock bez `fw.console`; prahy návrh, nezměřeno pod zátěží).
  - `ZonioUnitRegistry.cs:380,440-462` + `ZonioControlClient.cs:366-380,604-666`: `canLinkHttp = true` pro `viz-lab` (read-only/offline `false`), `link_bridge` (`link.create` + `RegisterLink`; `matchPlain`/`outputPlain` v `ZonioLinkRequest` zatím chybí -> `null`), `WorkshopAutomation.cs:226` přepnuto na `canLinkHttp ? "link_bridge" : "home_binding"`.
  - Nové testy v `ZonioUnitBridgeTests.cs:589-737` a živý `tools/zonio-lab/test-reality1-live.ps1` (`REALITY1-LIVE-E2E.md`, `artifacts/wi044/live-e2e-summary.json` `overallOk: true`, `directionB_unityToSim.ok == true` pro `grow_led` `provision=true`, `POST /v0/zonio/links` `202 -> confirmed`). `D:/workspace/zonio_app` i `zonio_app/simulace` čisté (`c68dee6`).
  - Brány ve worktree: `branch-scope.py` (`failures=0, unlisted=1`), `verify-hygiene.ps1` (`1928 files clean`), `check.ps1` (`37/37` v `93 s`).
- **Wiki & RAG:** aktualizovány `wiki/entity/workshop.md`, `wiki/index.md`, `wiki/log.md` a `tools/knowledge/rag-evaluation.v1.json` (`wi-workshop-plotkinds-range300`, `wi-zonio-live-e2e-link-bridge`); `lint-wiki.js` (`0` fatal), `evaluate_rag.py` (`53/53 pass`).
- **Předaný ticket (čeká na doběhnutí pod supervizorem, strop 1 worker na agy):**
  - `WI-048` (`Implementation`, `sonnet/medium`, **`--gpu yes`** kvůli klidu notebooku při měření K2; Unity nespouští; job `20261127T144059918933Z_WI-048`, worktree `D:\workspace\what_if-worktrees\claude-WI-048`, vlastní `rust/crates/whatif-spatial/src/lib.rs`, `experiments/core-lang-ab/K2-NORMALIZE-DIAGNOSIS.md`): diagnostika a optimalizace Kernel K2 `SpatialState::normalize` proti C# (`follow-ups.md:67`) + krátké prokládané měření `k2` (`ab_server.exe` vs `AbServer.Cs.exe`) se zachováním bitové shody `chk` a `RESULTS.md` z `WI-022`.
- **Stav ostatních ticketů:** `44` `done`, `1` `review` (`WI-017` — čeká na ruční jízdu uživatele v `race_game`, neblokuje), `2` `blocked` (`WI-008` zrušen; `WI-043` čeká na ruční elektro validaci uživatele), `1` `todo`/`queued` (`WI-048`).
- **Disk C: (PD-007):** nezapisovat a nemazat. `TEMP`/`TMP`/`TMPDIR` vždy jen pro daný proces na `<worktree>/artifacts/tmp/temp`.

## Decisions inbox (user)
- **ADR-017 bod 3 (`Proposed` -> doporučeno přijmout `Accepted`):** po schválení zelených implementačních bran Reality 1 (`WI-038`, `WI-039`, `WI-040`, živý E2E `WI-046` `overallOk: true`) je technický zápisový a synchronizační kontrakt (`architecture/workshop/ZONIO-UNIT-ASSEMBLY-CONTRACT.md`, `decisions/ADR/ADR-017-workshop-bidirectional-units.md` bod 3) ověřený v kódu; doporučeno přijetí `ADR-017` bodu 3 (`Accepted`, prahové konstanty zůstávají `návrh, nezměřeno`).
- **Elektro lane GATE (validace `WI-041` + `WI-042` před odblokováním `WI-043`):**
  - Z `WI-041` (`research/claude/wi041-elektro-architecture.md` §5.2): (1) rozsah `v1` (`TN-S` vs `TN-C`/`TN-C-S`, `cos φ`, nesymetrie), (2) napěťové hladiny (`22 kV -> 400/230 V AC -> 24/12/5/3.3 V DC + PoE 48 V`), (3) povinné ochrany (`B`/`C`, `gG`, `RCD`, `SPD`), (4) měřicí nástroje v Unity, (5) přísnost stavebních pravidel (sloupy, požární ucpávky, plnění žlabů), (6) schválení zjednodušené tabulky průřezů `0.5–240 mm²`.
  - Z `WI-042` (`research/claude/wi042-elektro-mtp-hdo.md` §5.1–§5.2): (1) práh přechodu přímé vs. nepřímé měření (A/kW), (2) jmenovitá hodnota `FU01` a potvrzení napájení `HDO`/`OR` za `FU01`, (3) funkce `BS` v `ELM`, (4) polarita/fail-safe `K1` (`N 0%` `NO` vs `NC`) a modelování beznapěťového kontaktu `OR`/`HDO`, (5) rozdíl čárkované `TUV (AKU)` vs plné `PV (TUV)`, (6) převod/třída přesnosti `MTP` a průřezy k `ZS`, (7) potvrzení oddělení VN/VVN areálu od nn rozváděče `<= 100 kW` + případný souhlas ke stažení PDF příloh ČEZ Distribuce (`schema_4.pdf`, `schema_5.pdf`, `vp_b_pripojovaci_podminky.pdf`, `vp_03-stavy-povelovych-rele-prijimace-hdo.pdf`, `pripojovaci_podminky_nn.pdf`).
- **Nezodpovězené otázky z 2026-11-25 (neblokují `WI-048`):** `TEMP` v `scripts/_common.ps1`, datová páteř (`zonio:261`), CC0 pro data Dílny (odložit na F4), katalog `PROVISIONAL`/`CALIBRATED` pro Realitu 2, zda `audit/` je jen rejstřík ID.

## Pending manual tests
- **WI-017 jízda v motokárové hale** (neblokuje `WI-048`): v `D:/workspace/race_game-worktrees/claude-WI-017` spustit `powershell -NoProfile -ExecutionPolicy Bypass -File tools/whatif-workshop/run-manual.ps1 -Kart`.
- **Elektro validace (`WI-041` + `WI-042`)**: ruční kontrola architektury (`research/claude/wi041-elektro-architecture.md` §5.2) a schématu/zapojení `MTP/HDO/OR` (`research/claude/wi042-elektro-mtp-hdo.md` §5.1–§5.2) uživatelem před odblokováním `WI-043`.

## Pending from the user
- Push do `projectzonio/what_if` i `zonio_app`: nepushovat, vše zůstává lokálně (včetně lokálních commitů `61a133b`, `fdfb99a`, `c68dee6` v `zonio_app/simulace`).

## Next step
1. **Zrevidovat doběhnutý `WI-048`:**
   - V `D:/workspace/what_if-worktrees/claude-WI-048` ověřit `experiments/core-lang-ab/K2-NORMALIZE-DIAGNOSIS.md`, bitovou shodu `chk` s `AbServer.Cs.exe`, beze změny `RESULTS.md` / `ab_results.json` z `WI-022`, nové unit testy v `rust/crates/whatif-spatial/src/lib.rs` (0 `unsafe`), `rustfmt --edition 2024 --check`, `cargo clippy -p whatif-spatial -- -D warnings`, `branch-scope.py`, `check.ps1` a `verify-hygiene.ps1`.
   - Po schválení odškrtnout `follow-ups.md:67`, doplnit `experiments/core-lang-ab/K2-NORMALIZE-DIAGNOSIS.md` a `reviews/WI-048.md` do `wiki/entity/whatif-core-rust.md` (`sources:`) + `wiki/index.md` + `wiki/log.md` + `rag-evaluation.v1.json`.
2. **Další fronta po `WI-048`:**
   - Pokud uživatel ještě nepotvrdí elektro (`WI-043` zůstává `blocked`), založit další ne-elektro ticket (např. předání `matchPlain`/`outputPlain` + `link.remove` v `ZonioLinkRequest` / `ZonioControlClient` / `ZonioModels.cs` z outboxu `WI-046`, nebo po případném merge `WI-017` vykreslení venkovních parcel z `WI-025` v Unity).
   - Po doručení rozhodnutí k `ADR-017` bodu 3 aktualizovat `decisions/ADR/ADR-017-workshop-bidirectional-units.md` a `DECISION_LOG.md`.
   - Po doručení elektro validace uživatele odblokovat `WI-043` (`pool.py retry`) a rozpad `E1`–`E4`.
3. **Po verdiktu jízdy `WI-017`:** OK -> přenést/mergnout `KartTrack.cs` + `WorkshopKart` do `what_if`, `pool.py approve WI-017`, aktualizovat wiki `workshop`; FAIL -> `## Rework 2`.
