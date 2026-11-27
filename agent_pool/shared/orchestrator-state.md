# What If — orchestrator handover

Přepisuje se (ne připisuje) na konci každé relace orchestrátora. Nástroj: `python -X utf8 -I tools/review/trim-handover.py` (limit 12 kB).

## Resume here
**2026-11-27 ~14:38 (orchestrátor pod supervizorem): Schváleny a mergnuty `WI-041` (`research/claude/wi041-elektro-architecture.md`) a `WI-042` (`research/claude/wi042-elektro-mtp-hdo.md`), aktualizována wiki (`wiki/entity/workshop-elektro.md`, `workshop.md`, `index.md`, `log.md`, `rag-evaluation.v1.json`), `scripts/check.ps1` (`37/37`, `104 s`) + `verify-hygiene.ps1` zelené, založeny a předány ne-elektro tickety `WI-044` (`sonnet/medium`, `--gpu yes`) a `WI-045` (`sonnet/medium`, bez GPU); `WI-043` zůstává `blocked` do ruční validace elektrikáře.**
- **Schválen `WI-041` (`agent/claude/WI-041` -> `main`, review `agent_pool/shared/reviews/WI-041.md`):**
  - `research/claude/wi041-elektro-architecture.md` pokrývá všech 5 sekcí: výchozí stav `WhatIf.Workshop` (chybí `id` v `SiteElementDef`, elektro šachty, 3D povrchy/kapacita `SlotDef`, prostupy a mutace), model `ElectroComponentDef`/`ElectroTerminalDef`/`ElectroCableDef`/`ElectroRouteSegmentDef`/`BuildingPenetrationDef`, dualitu `ElectroBackboneGenerator` + `ElectroMutationLog`, oddělení Reality 1 vs 2, rozpad `E1`–`E4` (vše `blocked`) a 6 otázek pro elektrikáře.
  - Spot-check `>= 5` citací ověřen (`BuildingModel.cs`, `BuildingGenerator.cs`, `SiteModel.cs`, `SiteLayout.cs`, `ProtocolModels.cs`, `ZonioUnitRegistry.cs`, `WorkshopStateStore.cs`, `DECISION_LOG.md`). Drobný nález v review: `WorkshopServerHost.cs:189-193,514-521` v §4 je posunuto z `ZONIO-UNIT-ASSEMBLY-CONTRACT.md:257`, aktuálně `:209-230,547-675`; chování je správně.
  - Brány: `branch-scope.py` (`failures=0, unlisted=1` outbox), `verify-hygiene.ps1` (`1908 files clean`), `check.ps1` (`37/37` po merge).
- **Schválen `WI-042` (`agent/claude/WI-042` -> `main`, review `agent_pool/shared/reviews/WI-042.md`):**
  - `research/claude/wi042-elektro-mtp-hdo.md` rozebírá `research/user/elektro-neprime-mereni-mtp-vyrobna-100kw.jpg` (`Přívod | Měření | Vývod`, `FA01 400A`, `FU01`, `MTP1–3` `P1(K)/P2(L)/S1(k)/S2(l)` + `S1(k)` `zž` na `PEN`, `ZS`, `ELM+BS`, `OR`, `HDO K1 a/b -> N 0%` z `L1` za `ZS`/`FU01`, `TUV (AKU)` čárkovaně / `PV (TUV)` plně), srovnání přímé/nepřímé měření, HTML stav ČEZ/PRE/EG.D (bez stahování PDF dle `research-rules.md` §4), kritické fail stavy (zákaz rozpojení sekundáru `MTP` pod zátěží bez zkratu v `ZS`, fail-safe `NO`/`NC` `N 0%` a ztráta `L1`, oddělení VN/VVN areálu `site.v0.json` od nn výrobny `<= 100 kW`), mapování ID komponent a 7bodový validační checklist + seznam PDF URL.
  - Brány: `branch-scope.py` (`failures=0, unlisted=1` outbox), `verify-hygiene.ps1` (`1908 files clean`), `check.ps1` (`37/37` po merge).
- **Wiki & RAG:** založena `wiki/entity/workshop-elektro.md`, aktualizovány `wiki/entity/workshop.md`, `wiki/index.md`, `wiki/log.md` a `tools/knowledge/rag-evaluation.v1.json` (`wi-workshop-elektro`).
- **Předané tickety (čekají na doběhnutí pod supervizorem, max. 2 workery, disjunktní write scope):**
  - `WI-044` (`Implementation`, `sonnet/medium`, **`--gpu yes`**, job `20261127T133731142523Z_WI-044`, worktree `D:\workspace\what_if-worktrees\claude-WI-044`, vlastní `tools/zonio-lab/test-reality1-live.ps1` + `experiments/zonio-lab-ab/REALITY1-LIVE-E2E.md`): první živý E2E kouřový test `Unity WhatIfWorkshop.exe -> WhatIf.Workshop.Server -> zonio_app/simulace fw_twin_cpp/viz/server.mjs` (po `WI-039` + `WI-040`, bez změn v `zonio_app`).
  - `WI-045` (`Implementation`, `sonnet/medium`, bez GPU, job `20261127T133732969961Z_WI-045`, worktree `D:\workspace\what_if-worktrees\claude-WI-045`, vlastní `rust/crates/whatif-time/src/{leap.rs,astro.rs}`, `tests/**`): oprava validace skoků `DTAI` v `LeapTable::parse` a chování `Ut1::to_utc` u záporného/ne-`+1` skoku (`follow-ups.md:70-71`).
- **Stav ostatních ticketů:** `40` `done`, `1` `review` (`WI-017` — čeká na ruční jízdu uživatele v `race_game`, neblokuje), `2` `blocked` (`WI-008` zrušen; `WI-043` čeká na ruční elektro validaci uživatele), `2` `queued` (`WI-044`, `WI-045`), `0` `todo`.
- **Disk C: (PD-007):** nezapisovat a nemazat. `TEMP`/`TMP`/`TMPDIR` vždy jen pro daný proces na `<worktree>/artifacts/tmp/temp`. Tato relace na C: nic nezapsala ani nesmazala (kromě systémových logů samotného harnessu).

## Decisions inbox (user)
- **Elektro lane GATE (validace `WI-041` + `WI-042` před odblokováním `WI-043`):**
  - Z `WI-041` (`research/claude/wi041-elektro-architecture.md` §5.2): (1) rozsah `v1` (`TN-S` vs `TN-C`/`TN-C-S`, `cos φ`, nesymetrie), (2) napěťové hladiny (`22 kV -> 400/230 V AC -> 24/12/5/3.3 V DC + PoE 48 V`), (3) povinné ochrany (`B`/`C`, `gG`, `RCD`, `SPD`), (4) měřicí nástroje v Unity, (5) přísnost stavebních pravidel (sloupy, požární ucpávky, plnění žlabů), (6) schválení zjednodušené tabulky průřezů `0.5–240 mm²`.
  - Z `WI-042` (`research/claude/wi042-elektro-mtp-hdo.md` §5.1–§5.2): (1) práh přechodu přímé vs. nepřímé měření (A/kW), (2) jmenovitá hodnota `FU01` a potvrzení napájení `HDO`/`OR` za `FU01`, (3) funkce `BS` v `ELM`, (4) polarita/fail-safe `K1` (`N 0%` `NO` vs `NC`) a modelování beznapěťového kontaktu `OR`/`HDO`, (5) rozdíl čárkované `TUV (AKU)` vs plné `PV (TUV)`, (6) převod/třída přesnosti `MTP` a průřezy k `ZS`, (7) potvrzení oddělení VN/VVN areálu od nn rozváděče `<= 100 kW` + případný souhlas ke stažení PDF příloh ČEZ Distribuce (`schema_4.pdf`, `schema_5.pdf`, `vp_b_pripojovaci_podminky.pdf`, `vp_03-stavy-povelovych-rele-prijimace-hdo.pdf`, `pripojovaci_podminky_nn.pdf`).
- **ADR-017 bod 3 (`Proposed`):** po schválení živého E2E (`WI-044`) navrhnout přijetí `ADR-017` bodu 3 (`Accepted`).
- **Nezodpovězené otázky z 2026-11-25 (neblokují `WI-044`/`WI-045`):** `TEMP` v `scripts/_common.ps1`, datová páteř (`zonio:261`), CC0 pro data Dílny (odložit na F4), katalog `PROVISIONAL`/`CALIBRATED` pro Realitu 2, zda `audit/` je jen rejstřík ID.

## Pending manual tests
- **WI-017 jízda v motokárové hale** (neblokuje žádný ticket): v `D:/workspace/race_game-worktrees/claude-WI-017` spustit `powershell -NoProfile -ExecutionPolicy Bypass -File tools/whatif-workshop/run-manual.ps1 -Kart`.
- **Elektro validace (`WI-041` + `WI-042`)**: ruční kontrola architektury (`research/claude/wi041-elektro-architecture.md` §5.2) a schématu/zapojení `MTP/HDO/OR` (`research/claude/wi042-elektro-mtp-hdo.md` §5.1–§5.2) uživatelem před odblokováním `WI-043`.

## Pending from the user
- Push do `projectzonio/what_if` i `zonio_app`: nepushovat, vše zůstává lokálně (včetně lokálních commitů `61a133b`, `fdfb99a`, `c68dee6` v `zonio_app/simulace`).

## Next step
1. **Zrevidovat doběhnuté `WI-044` a `WI-045`:**
   - U `WI-044` (`--gpu yes`, worktree `claude-WI-044`) ověřit živý E2E výsledek proti `viz/server.mjs`, čistotu `D:/workspace/zonio_app` (žádné úpravy ani push), `branch-scope.py`, `check.ps1` a `verify-hygiene.ps1`.
   - U `WI-045` (worktree `claude-WI-045`) ověřit `cargo test -p whatif-time`, `rustfmt --edition 2024 --check` upravených souborů, `branch-scope.py`, `check.ps1` a `verify-hygiene.ps1`; po schválení zaškrtnout nález v `agent_pool/shared/follow-ups.md:70-71` a aktualizovat `wiki/entity/whatif-core-rust.md`.
2. **Po schválení `WI-044` a `WI-045`:**
   - Aktualizovat wiki (`workshop.md`, `external-tools-zonio.md`, `whatif-core-rust.md`, `index.md`, `log.md`, `rag-evaluation.v1.json`), zkontrolovat `lint-wiki.js` + `evaluate_rag.py`.
   - Pokud uživatel ještě nepotvrdí elektro (`WI-043` zůstává `blocked`), uvolnit další ne-elektro tickety (např. oprava zjištěných rozdílů z živého E2E `WI-044`, nebo model/API/vykreslení venkovních parcel `SiteLayout` z `WI-025` + `PlotKinds.Range300` z `follow-ups.md:42,63`).
   - Po doručení elektro validace uživatele odblokovat `WI-043` (`pool.py retry`) a rozpad `E1`–`E4`.
3. **Po verdiktu jízdy `WI-017`:** OK -> přenést/mergnout `KartTrack.cs` + `WorkshopKart` do `what_if`, `pool.py approve WI-017`, aktualizovat wiki `workshop`; FAIL -> `## Rework 2`.
