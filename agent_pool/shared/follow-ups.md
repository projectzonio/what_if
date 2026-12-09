# What If — follow-ups (review findings without a ticket)

## Paměťová vrstva: RAG vrací zrušený hold PD-010 (2026-12-06)

Tento záznam popisuje reprodukci před obnovením holdu 2026-12-06. Pro aktuální dotazy a očekávání regrese platí účinné znění [PD-010](../../.planning/what-if/docs/decisions.md#pd-010--hold-nových-funkčních-ticketů-user-2026-12-02-1450).

- [ ] **Pro orchestrátora.** Podle uživatele už proběhly dva cleanupy paměťové vrstvy. PD-010 blokoval pipeline, proto jej uživatel uvolnil bez kontroly paměťové vrstvy, aby mohl pipeline nasadit. Účinný stav určuje D-051 z 2026-12-05: globální hold skončil, `execution_policy.hold` byl odstraněn. Dále platí kapacita a závislosti. WI-043 má samostatnou bránu. Viz `.planning/what-if/docs/decisions.md:43` a `decisions/USER_DECISIONS.md:421`.
- **Reprodukce na `8f45d57`.** `node tools/knowledge/rag-query.js --no-rebuild --query "smím uvolnit a předat nový funkční ticket" --top 5` vrátí jako první historický zákaz z `.planning/what-if/docs/decisions.md:40–41`. Zrušení na řádku 43 chybí v top 5. Stejný výsledek má varianta `--no-graph`. Případ `mem20261203-release-hold` v `tools/knowledge/rag-evaluation.v1.json:999` přitom vyžaduje právě starý zákaz. Regrese hlásí 117/117 a audit paměťové vrstvy PASS.
- **Ověření opravy.** Pro aktuální dotaz musí první vrácený kontext obsahovat účinný stav podle D-051. Upravit očekávání regrese tak, aby samotný historický zákaz znamenal FAIL. Prověřit, zda se jako aktuální pravidlo nevrací staré znění z `tools/knowledge/memory-rules.v1.json` (`hold`) nebo z historické části `wiki/concept/memory-layer-hygiene.md`. Řešit dokumentaci, index a regresi při uvolněné pipeline.

## Z review WI-055/WI-062 a směru Dílny (2026-12-01)
- ~~`wi-qa-run` subagent jednou spustit a porovnat s vlastním během~~ — **překonáno 2026-12-03:** orchestrace bez subagentů (PD-008), reviewer spouští oracle přímo (`wi-qa`).
- WI-057 C (zařízení v místnosti, GPU) a D (interaktivní stůl, GPU) nemají ticket: čekají na otázky `research/claude/wi057-zonio-unit-telemetry.md` §7 (rodiny, Home Sim live/dry, blind `button press` vs. `position`); doporučené výchozí jsou v §7.
- WI-043 (elektro) rozpad na E1/E2/E-FVE/E-SOLAX/E3/E4 + E-PM-01 z WI-058 §4 a WI-060 §5; otázky WI-058 §5 a WI-060 §6 sebrat do jednoho bloku pro uživatele.
- Mutační skript brány approve (WI-062 outbox § Mutace) je jen v `artifacts/tmp` — případně trvale `agent_pool/scripts/mutate_gate.py`.

## Z review WI-006 (2026-11-24)
- [x] (WI-023) B1/B2/B4 citují OQ vypuštěné v USER_DECISIONS (MB §7 K8): B1:82, B2:74, B2:93, B4:113-126. Úklid blokátorů.
- [x] (WI-023, označeno zastaralé) `integration/INTEGRATION_ROADMAP.md` (16 odkazů) a `integration/DEPENDENCY_GRAPH.md` (3) citují zakázané W0N. Přepsat z MB, nebo označit jako zastaralé.
- [x] (WI-023) `architecture/README.md` odkazuje na neexistující soubory a na `audit/W10_ROUND2_PROMPT.md`. Aktualizovat na MB + blokátory.
- [x] (WI-023) Pojmenování K1–K3 (`StreamKey`, `HistoryKey`, generace ostrova) propsat do B2/B3/B4 (wiki `planetary-engine-research` už má).

## Z review WI-015 (2026-11-24)
- race_game `Directory.Build.props` (`ArtifactsPath = artifacts/`) vyřadí zdroje pod `artifacts/` z globu — past pro každý další what_if -> race_game DLL sync (zdroj rozbalovat mimo repo, WI-015 používá `D:/workspace/dev-cache/`).
- race_game `Packages/manifest.json` nemá modul `screencapture`; snímky přes `ReadPixels` (patří do race_game wiki `unity-build-pipeline`).
- Klient Dílny kreslí jen aktuální patro, sloty se nekreslí, WebSocket `occupant-moved` se jen loguje (v0 = jeden hráč).

## Z review WI-010 (2026-11-24)
- [x] (WI-023) **R8 (nový rozpor v research/gpt):** kdo skládá gravitaci. Final §2.2 tabulka uvádí „Gravity composition — Gravity Service“ (`research/gpt/final_for_orchestrator.md:172`). Final §1.3 (`:113`), §3.3 (`:475`) a GPT-02 (`research/gpt/gpt02.md:60`, `:650`, `:754`) uvádějí Physics Runtime. MB i ADR-003 drží Physics. Doplnit do MB §8 a do wiki `planetary-engine-research` (nebo nechat na WI-021).
- PE-019 (větvení) je v ADR jen částečně (ADR-008) a PE-020 (přetížení) nemá ADR. Kandidáti na ADR-017/018 po WI-021/WI-012.
- [x] (WI-023) `architecture/blockers/B*` stále odkazují na vypuštěné OQ (MB §7 K8). Patří do WI-021.

## Z review WI-021 (2026-11-24)
- [x] (WI-023) **MB je zastaralý (RZ-07):** `architecture/MASTER_BASELINE.md:300` „Nic z tabulky není rozhodnuto“, §5 C-02/C-03/C-09 (`:214-221`) a §8 R1 (`:260`) neodpovídají rozhodnutím 2026-11-24. Odkazy MB §10 na UD míří na řádky z doby před WI-020. Spolu s úklidem blokátorů B* (K8) jeden dokumentační ticket.
- `research/claude/wi016-megatower-sizing.md:134-138` navrhuje WI-017..WI-021 s jiným obsahem než dnešní tickety. Střelnice 300 m a parcela trafostanice (D-013 bod 2) nemají ticket.
- [x] (WI-023, zapsáno jako otevřené) V `USER_DECISIONS.md` chybí otázky: datová páteř (zonio:261, licence a zdroje dat) a kompatibilita verzí modelů (gpt04:1524, rozhodnout před implementací perzistence).
- `research/claude/zonio-whatif-integration-20261123.md:284` (T7) odkazuje na dva zakázané nástřely. Kdo spustí T1–T7, je nesmí číst.
- ADR-010: pokud uživatel u RZ-03 rozhodne, že What If kopie bublinu nemá, zjednodušit `## Stav`.

## Z review WI-017, kolo 1 (2026-11-24)
- Automatické měření s autem musí zapisovat ujetou vzdálenost; `valid` jen z fullscreenu propustil stojící auto. Pro další měření s autodrive převzít jako pravidlo briefu.
- Wiki `workshop`: `build-client.ps1` nově potřebuje `sync-car.ps1` a `package-plugins.ps1` (doplnit při approve WI-017).

## Z D-029 (2026-11-25)
- Kampaň: kapitoly po rocích a zrychlený makročas (`research/claude/zonio-whatif-integration-20261123.md:48, :240, :252`) neodpovídají D-029 a musí se navrhnout jinak (na čase serveru). Bez ticketu.
- [x] (WI-023) `architecture/MASTER_BASELINE.md`: místa o bublinách a T1–T7 srovnat v dokumentačním ticketu MB.
- Položka „ADR-010 zjednodušit `## Stav`“ z review WI-021 je hotová.

## Z D-030 / review WI-012 (2026-11-25)
- Založit ticket: kontrakt sektoru planety (verze generátoru, hash, kolizní obsah) pro C# generátor na serveru -> Rust autorita. Po approve WI-012.
- Založit ticket: podloží a kolize silnic z race_game `PlanetRoad.cs` přesunout z Unity do knihovny volatelné na serveru (souvisí s RG-237).

## Z review WI-017, po Rework 1 (2026-11-25)
- Měření snímků bez uživatele u PC: `PrintWindow` vrací bílé okno a `CopyFromScreen` přehrávač nezachytí, i když je v popředí. Není jisté, že se snímky prezentují, P95 pak vychází nízko (1,7–2,7 ms proti 4,3 ms prázdného patra ve WI-015). Příčina neurčená; před dalším měřením rozpočtu scény ověřit za přítomnosti uživatele.
- Hook supervizoru odmítá v relaci orchestrátora odpojené spouštění procesů i úloh na pozadí z PowerShellu. Sondu se serverem a přehrávačem skládat ze dvou nástrojových běhů (server přes `run_in_background`, přehrávač v popředí).
- Obsah venkovních parcel ve WI-025 je jen model; vykreslení v Unity nemá ticket (po merge WI-017).

## Z review WI-024, kolo 1 (2026-11-25)
- Generátor planety existuje ve dvou verzích: what_if `src` (snímek 2026-11-16) a novější race_game `src` (RG-187, RG-192, RG-206, profil V2; seznam souborů `reviews/WI-024.md` nález 1). Sjednocení patří k RG-237 (ADR-042 bod 6–7), ten je `blocked` pokynem uživatele. Dokud neproběhne, WI ticket „headless podloží silnic“ nemá na čem stát.
- `PlanetRoad.Bake` v race_game: dosah podloží je z mřížky vlastního sektoru (`PlanetRoad.cs:220`), na hraně dvou sektorů může podloží dostat jen jeden. Neměřeno; opravu navrhne kontrakt WI-024 (T5b).
- Po approve WI-024: wiki stránka pro `architecture/contracts/`, do `what-if-planet-anchors` a `what-if-planet-runtime` vynechaná pole `SectorHash` a vazba na `PlanetRoad`/`WorldGenMap`.

## Z review WI-023 (2026-11-25)
- [x] (D-042) MB:167 „Přijetí ADR čeká na uživatele“: ADR-001, 008, 010, 013 a 016 už přijaté jsou. Opravit uvnitř řádku při příštím zásahu do MB.
- [x] (WI-038) `architecture/workshop/PROTOCOL-v0.md:5` „dílna jako 1× real-time bublina“: po D-029 neplatí (kopie Dílny ve What If jede na čase serveru). Vlastník `architecture/workshop/**` při příštím ticketu Dílny.

## Z review WI-024, kolo 2 (2026-11-25)
- race_game `PlanetRoad.LakeFix` (`PlanetRoad.cs:321-323`): předčasný konec na mřížce po 4 vrcholech může na hraně sektorů snížit sdílený vrchol jen v jednom. Neměřeno; ticket 1c z `PLANET_SECTOR`.
- race_game `BenchPoints` (`PlanetRoadMap.cs:561`): nestabilní řazení podle `Grp`, vstup závisí na výřezu sektoru. Neměřeno; ticket 1c.
- race_game `AnchorWorld.LoadV2Rules` (`AnchorWorld.cs:131-164`): chybějící soubor pravidel V2 tiše nahradí `WorldRules.Synthetic()`. Při sjednocení generátoru (RG-237) změnit na chybu.

## Z review WI-024, kolo 3 (2026-11-25)
- Ticket 2 z `PLANET_SECTOR` (kanonický payload): doplnit pět drobností z `reviews/WI-024.md` kolo 3 (dvojí `N_rp`, prázdné části silnic, množina `settlements[]`, rozsah `failed_sources[]` + tabulka `reason_code`, verze formátu v hashi).
- [x] (WI-024) Wiki stránka pro `architecture/contracts/`: `what-if-planet-sector-contract`.

## Z review WI-025, kolo 2 (2026-11-25)
- [x] (WI-047) `SiteModel.cs` `PlotKinds`: doplnit `range-300` a přesunout tam `SiteLayoutGenerator.Range300PlotKind`, až bude ticket vlastnit `SiteModel.cs` (nejspíš vykreslení parcel).

## Z review WI-022, kolo 5 (2026-11-25)
- Cizí zátěž notebooku (asi minuta na 20–50 % systému, pozorováno kolem 11:39 a 12:10), viník neznámý. Příští měřicí runner má při rušeném procesu vypsat nejvytíženější procesy hned, ne až po scénáři.
- [x] (WI-048) Kernel K2 (`normalize`): Rust 1,84× pomalejší než C# (157,5 proti 85,7 ms). Příčina diagnostikována (`K2-NORMALIZE-DIAGNOSIS.md`) a horká cesta optimalizována v `whatif-spatial` (`161,90 -> 102,72 ms`, `r = 1,2050`, bitově shodné `chk`).
- [x] (D-033) `architecture/contracts/PLANET_SECTOR.md:3`, `:149`: po přijetí kontraktu uživatelem doplnit výsledek WI-022 (Rust, D-032); větev „C# v témže procesu“ je bezpředmětná.

## Z review WI-026, kolo 2 (2026-11-25)
- [x] (WI-045) `rust/crates/whatif-time/src/leap.rs` `LeapTable::parse` přijme skok DTAI jiný než +1 (i záporný); `Ut1::to_utc` pak v mezeře záporné přestupné sekundy vrátí zavádějící `Before1972`. Při příští změně souboru odmítnout jako chybu formátu, nebo záporný skok podporovat s vlastním testem.

## Z review WI-032, kolo 1 (2026-11-27)
- [x] (WI-035) `engine-unity/WhatIf/Library/` a `engine-unity/WhatIf/UserSettings/` nejsou v `.gitignore`, takže po `build-client.ps1` blokuje `scripts/verify-hygiene.ps1` stovky souborů v `Library/` (worker `WI-032` si `ScriptAssemblies` odkládal do `artifacts/wi032/ScriptAssemblies` a `Library/`/`UserSettings/` mazal). Přidat do `.gitignore` v dalším úklidovém ticketu.

## Z review WI-034, kolo 1 (2026-11-27)
- `D:/workspace/zonio_app/simulace/fw_twin_cpp/build/fw_twin_grow_led_v4_candidate.exe` (z 21. 7. 2026) odmítá současný Gate config JSON (`500: {"status":"error"}`, `run-grow-led-soak.mjs:713`), takže živý `run-ab` (`ab_wi034_live`) skončil `INCONCLUSIVE` (`observations = 0`). Pro platné A/B srovnání kandidáta je potřeba v `zonio_app` přebuildit `*_candidate.exe` ze shodného FW schématu (patří mimo repo `what_if`).

## Z review WI-052, kolo 1 (2026-11-27)
- [x] (WI-053) `tools/whatif-workshop/mock-zonio-upstream.mjs:110-207` nepodporuje `action === 'link.create'` ani `'link.remove'` (vrací `HTTP 400 unknown-action`), přestože `ZonioUnitRegistry.cs:419` od `WI-046` nastavuje `capabilities.canLinkHttp = true` při úspěšném `/api/families` a `WorkshopAutomation.cs:226` pak posílá `link_bridge`. Kvůli tomu `measure-reality1-assembly.ps1` končí na `linkStatus = "rejected"` před kroky 3–5 (`NEW_RUN`, 1080p assembly measure, Reality 2 check). Přiřazeno do write scope `WI-053`.

## Z převzetí orchestrace (Claude Opus 5.5, 2026-11-29; podklad `research/claude/env-gaps-20261129.md`)
- [→ ADR-018, WI-063] Operativní cesty do race_game v nástrojích what_if (sdílené funkce; KN5 = personal use only, nesdílet): `tools/assets/blender/veg_lab_species.py:60` a `tools/assets/build_vegetation.py:33` (`race_game/assets/thirdparty`), `tools/worldgen/osm_extract.py:67` (`race_game/temp/opendata`), `tools/whatif-viewer/run-viewer.ps1:22,29` (KN5 auto z race_game temp). Rozhodnout s uživatelem: sdílené úložiště assetů/dat mimo oba repozitáře, nebo env proměnná povinná bez defaultu; KN5 část z what_if odstranit.
- `tests/` v what_if obsahuje 14 projektů `NightRacer.*` (Audio, Nitro, Physics.*, Racing, Smoke, Streaming). Ověřit, zda jsou sdílená funkce, nebo zbytek před oddělením od NightRacer.
- `D:/workspace/race_game-worktrees/` má 21 složek (RG-033..238, WI-015, WI-017), paměť `disk-d-cleanup-20261111` tvrdí opak; kandidát pro `zonio_app/tools/maintenance/workspace-cleanup.js` (dry-run; race_game lane není v jeho konfiguraci).
- [x] (2026-12-01, `ORCH_RULES` doplněno: neověřené neschvalovat, výsledkový test spustit sám) Oprava pro zonio lane: `pool-supervisor.js` `ORCH_RULES` („Na workery ani na jejich měření nečekej … Co teď nejde ověřit, zapiš do handoveru“) tlačí orchestrátora ke schválení na důkazech workera; po PD-009 musí reviewer spustit výsledkový test sám. Nesahat z what_if, navrhnout v zonio lane.
- Dashboard `https://localhost:3000` při jízdě 2026-11-28: app běžela (`app.log`), příčina odmítnutí neověřena (IPv6 `::1` vs `0.0.0.0`, nebo klik po zastavení stacku) — měří WI-055 krok 4.
- (WI-061 mimo rozsah) Přejmenovat CLI `--kn5-test/-mode/-series/-report/-seconds/-night/-hold`, `WhatIfReport.kn5File` a report `kn5-<mode>-<series>.json` (protokol What If playeru bez KN5 dat; volají `demo.ps1`, `run-player.ps1`, `run-viewer.ps1`, `veg-lab/run-lab.ps1`) — samostatný ticket s aliasy. Komentáře/shader názvy `Kn5MixFog`, `Kn5_Opaque` ověřit a přejmenovat spolu.
- [→ ADR-018, WI-063] (WI-061 mimo rozsah) race_game cesty, které nejsou KN5: `experiments/core-lang-ab/run_ab.py:65` (`race_game/.git`) navíc k vegetaci a OSM výše.

## Z review WI-054 (2026-12-01)
- [x] (smyčka `tests/knowledge` od WI-062, ověřeno review WI-071) `scripts/test.ps1` nespouští `tests/knowledge` (`test_audit_memory_layer.py`, 12 testů); přidat do smyčky Python testů (`scripts/**` nebyl ve write scope WI-054).
- Případ do `tools/knowledge/rag-evaluation.v1.json` pro `memory-layer-hygiene` / `wi-cleanup` / `.agents/skills.json`.
- `tools/review/make-prompt.py` vkládá do promptů celý odstavec o zdrojích (kopie PD-002): rozhodnout, zda ponechat (samostatnost promptu), nebo nahradit odkazem.
- Po schválení WI-055 doplnit do `wi-orchestrator` odkaz na skill `wi-qa`.
- Po schválení WI-055 přenést konvenci logů a komentářů (T18, U4: „konzoli, logy a komentáře jako součást kodu“) z `wi-qa` i do `wi-worker` (jeden řádek s odkazem), aby platila pro všechny workery, ne jen pro review.
- T20 z podkladu `research/claude/dilna-defects-intake-20261201.md` §5: globální Zonio `context-router.js` (`~/.claude/settings.json`) běží i v what_if relacích se Zonio slovníkem karet; ověřit `--explain` na what_if promptech, případně podmínit cestou projektu (zonio lane, z what_if nesahat).

## Z review WI-061 (2026-12-01)
- Zbytkové KN5 odkazy bez funkce: `engine-unity/WhatIf/Assets/Scripts/GraphicsLab/GraphicsLabSession.cs:37` (komentář „KN5 report directory“), `tools/worldgen/dataset_stats.py:2` (docstring odkazuje na smazaný `road_stats.py`), `wiki/concept/agent-harness-traps.md:53` (`tools/kn5-unity/…`). Spojit s přejmenováním `--kn5-*` CLI výše.
- `.planning/what-if/docs/git-workflow.md:30`: `Mods/`, `results/`, kořenové `Library/`/`Temp/` nejsou v `.gitignore` — rozhodnout, zda je ignorovat.


## Z review WI-059 (2026-12-01)
- Nálezy N1–N3 (`agent_pool/shared/reviews/WI-059.md`): věty bez zdroje o vyrovnávání SOC přes CAN, o nemožnosti sdílet bateriový stack bez paralel boxu a o řadách 5–15 kW / 45 kW — ticket Z1 (zonio lane) je ověří v manuálu SolaX, jinak `návrh`.
- Rozpad Z1–Z4 (`research/claude/wi059-elektro-r2-zonio-fve-sim.md` §4) patří do zonio lane; Z4 čeká na E-FVE/E-SOLAX z rozpadu WI-043. Otázky §5 do bloku pro uživatele spolu s WI-058 §5 / WI-060 §6.

## Z review WI-063 (2026-12-01)
- `tools/assets/build_seasonal_vegetation.py:41` stále `NR_THIRDPARTY_ROOT` s repo-lokálním defaultem → přepnout na `store_paths.thirdparty_root()` / `asset_files()`.
- `fetch_texture.py` / `fetch_model.py`: režim `--store` (manifest v repu, soubory do `D:/workspace/shared-assets/thirdparty/<id>/files`).
- `polyhaven-gravel_ground_01`: manifest bez dat na stroji (verify-store MISSING) → re-fetch = stahování, souhlas uživatele.

## Z review WI-056 (2026-12-01)
- Popup `//log`: dlouhé řádky přetékají přes pravý okraj popupu až k okraji obrazovky (screenshot `06-log-popup.png` review běhu) → ořez/zalomení v `ConsoleView.cs` (kandidát pro WI-065, klient).
- HUD nápověda dole („WASD chůze … k dveřím výtahu = výběr patra“) překrývá vstupní řádek konzole vlevo dole (všechny screenshoty konzole) → posunout nápovědu nebo ji při otevřené konzoli skrýt (WI-065).
- Oracle posílá klávesy přes `ConsoleView.HandleKey`/`TypeText`, ne OS vstupem: reálné psaní do `InputField` a Enter/Esc/F1 ověří uživatel ručně (Pending manual tests).
- `//assign` kladná cesta (`home.bind` s HomeBridge) neběžela — ověřit až bude HomeBridge v labu.
- Kosmetika mimo ownership WI-056: `WorkshopOptions.cs` `--zonio-dashboard-url` v klientu bez účinku; `WorkshopUiLog.cs:24` zmiňuje `Application.OpenURL`.
- `architecture/workshop/PROTOCOL-v0.md` nezná `GET /v0/log/tail` ani `GET /v0/zonio/dashboard` (WI-055 nález 5) → doplnit s WI-064 (server).
- Serverový `DashboardProbe` (`WorkshopServerHost.cs`) hlásí zavřený loopback port jako `timeout` (`dash probe … addresses=[::1]:timeout,[127.0.0.1]:timeout` v `server-requests.log`); Windows vrací `ConnectionRefused` až po ~2,05 s (měřeno 2026-12-01, review WI-067) → stejná oprava jako WI-067 Rework 1 (poznámka v briefu WI-064).
- [x] (WI-070: zdroj `WorkshopHud.OnGUI`, −79 %) gen0 GC kolekce s konzolí +30 % (A/B/A 2026-12-01: 85/98 vs main 66/75 za 35 s, `measure-reality1.ps1`) → najít per-frame alokaci v `ConsoleView.cs`/`ConsoleRegistry.cs` (WI-065).

## Z review WI-067 (2026-12-02)
- [x] (WI-071) `tools/whatif-workshop/test-zonio-preflight.ps1` (37 kontrol) zapojit do `scripts/test.ps1` (WI-067 ho nevlastnil).
- Flaky `tests/WhatIf.Workshop.Server.Tests/ZonioObserverTests.cs:142` (`CURSOR_EVICTED … resync=False`) pod zátěží CPU (souběžný dotnet build); 2. běh check 40/40 → test nečekat na čas, ale na událost.

## Z review WI-064 (2026-12-02, ticket čeká na uživatele)
- fw-lab tap dostává retained zprávy z minulých běhů téhož `<family>/<n>` → vzorek se může jevit jako čerstvý u nové jednotky; návrh: ignorovat `data.retain` před `fw.mount` (neměřeno).
- `research/claude/wi057-zonio-unit-telemetry.md:67` (§3.1 bod 4) tvrdí čitelné `data.plain` pro 6 rodin — neplatí pro crypto v2 (light, blind, contact_c3, ambient_light; tap dešifruje s deviceId 0) → opravit ve wiki po merge WI-064.

## Z review WI-068/WI-069 a verdiktu A k WI-064 (2026-12-02)
- Holé názvy symbolů (`ZonioControlClient`, `WorkshopBootstrap`) nevrací zdrojový `.cs` v top 5 `rag-query` (vyhrají briefy WI-038/046) — textový ranking, případně bonus pro soubor, jehož název = dotaz.
- ZONIO-REQ-001 (`agent_pool/shared/requests/ZONIO-REQ-001-fw-lab-tap-deviceid.md`): fw-lab tap dešifruje crypto v2 s deviceId instance; `zonio_app` nemá pool v pool-supervisoru → předává uživatel / AI dohled. Po opravě: WI-064 živý `telemetry-check.ps1` (light) + měření throttle WS (acc. 4) v jednom kole.
- WI-065 má server z neschválené větve `agent/claude/WI-064` (verdikt A „odblokuj“): WI-065 mergovat až po WI-064 `done`.

## Z review WI-065 rework 1 / WI-069 (2026-12-02)
- Řádek gen0 z WI-056 (`ConsoleView.cs`/`ConsoleRegistry.cs`) vyvrácen bisectem WI-065 (konzole zdroj není) → měření a oprava HUD = WI-070.
- HUD nápověda přes vstup konzole → WI-070. Jednotka na `(0,0,0)` místo slotu → WI-072 (po WI-065).
- Holé názvy symbolů v `rag-query` → WI-071; `test-zonio-preflight.ps1` do `scripts/test.ps1` → WI-071.
- [x] (orchestrátor 2026-12-02, po merge WI-065) `oracle/console-basic.json:43` → `popup~Telemetrie`, na main PASS 37/37. `console-values-unreadable.json` → `console-values-light.json` v rámci WI-072.
- WI-066: závislost na WI-065 ponechána (potřebuje klientské DTO telemetrie z WI-065); WI-065 se merguje až po WI-064 `done`.

## Z review WI-070/WI-071 (2026-12-02)
- [x] (bez ticketu) `frametime.json` má `gc_gen0` = `gc_gen1` = `gc_gen2` ve všech bězích: kód je správně (`WorkshopAutomation.cs:352-376`, `GC.CollectionCount(0/1/2)`), Unity Boehm GC není generační, takže čísla = počet kolekcí celkem. Při příští změně měřicího kódu sloučit do jednoho `gc_collections` (nebo poznámka v JSON).
- [x] (WI-073 done 2026-12-02) Měřicí skripty (`measure-reality1*.ps1`, `run-lab.ps1 -NoBuild`) neověří, že build je novější než zdroj: WI-070 měřil `Assembly-CSharp.dll` 02:04 proti `WorkshopHud.cs` 02:11. Varování/odmítnutí při `Assembly-CSharp.dll` starším než nejnovější `.cs` v `engine-unity/WhatIf/Assets/Scripts/Workshop/**`; řádek do `wi-qa`.
- [x] (WI-074 done 2026-12-02) Flaky časový práh `WhatIf.Planet.Surface.Tests` `SurfaceSector.Sample median <= 1.5 ms` (1,849 ms při souběžné zátěži, outbox WI-071) — práh pod zátěží, nebo opakovat měření.
- Nit: `tools/knowledge/rag-query.js` `module.exports` uvádí `search` dvakrát.
- `ElevatorPanel` s aktivním panelem (u dveří) nezměřen (gen0/P95) — po WI-072 (jednotka na slotu) přidat do měření teleport ke dveřím.
- **Vyřešeno WI-076 (review 2026-12-02: stamp před slotem, zámek nezůstane).** `measure-reality1*.ps1` ověřují otisk buildu (WI-073) až po `env.ps1` → `Use-NotebookSlot`; throw na starém buildu i úspěšný běh nechá `.git/nightracer-slot.lock`, další běh ho uklidí jako „stale (process gone)“ (review WI-073). Návrh: otisk ověřit před převzetím slotu; uvolnění slotu je společné s race_game `measure-lock.ps1` (nevlastní what_if sám — ověřit).

## Z review WI-064 / WI-065 kolo 2, ZONIO-REQ-001 (2026-12-02)
- `zonio-preflight-selftest` (`test-zonio-preflight.ps1:74-78`, `:205-207`) závisí na stavu `artifacts/wi015/build`: exe bez `whatif-build-stamp.json` (build před WI-073) → `run-lab -DryRun` exit 3 a check na main FAIL 44/45 (změřeno 2026-12-02 na main; po `build-client.ps1` 45/45). Návrh: selftest předá neexistující `-Exe`, nebo `-DryRun` hlásí stav otisku bez exit 3.
- Nit: kódový throttle `zonio-unit-telemetry` 250 ms (`ZonioUnitRegistry.DeltaThrottleMs`) nemá unit test a živě se neuplatní (kadence upstreamu ~2 s, review WI-064). Test s fake clockem při další změně registru.
- Retained zprávy fw-lab u nové jednotky stejného `<family>/<n>` (outbox WI-064, neměřeno) — trvá.
- Zonio (jen informace, ne náš zápis): lab `link-bridge` radar→light je s light v4 mrtvý (zonio wiki `crypto-protocol-v2-chip-id-nonce.md`); `worlds/grow-tent-mvp.json` opraven u nich (`242a654`). Týká se what_if, až Dílna bude linkovat světlo na radar (`POST /v0/zonio/links` `link_bridge`).

## Z review WI-066 (2026-12-02)
- Oracle `console-dash.json` pod `-Upstream none` končí INVALID RUN na `waitReady`, stav offline obrazovky neověří. Reviewer ověřil ad-hoc scénářem (`claude-WI-066/artifacts/tmp/review-dash-offline.json`: `requires ["reality1"]`, `//dash`, `text(…/Body/BannerText)~UPSTREAM OFFLINE`, Esc). Commitnout jako `tools/whatif-workshop/oracle/console-dash-offline.json` (regrese), nejlépe s dalším ticketem na dashboardu.
- ~~`run-lab.ps1 -OracleMutant` má `ValidateSet` bez mutantů WI-065/066 (`values-ignore-telemetry`, `dash-empty`); ty jdou jen přes env `WHATIF_ORACLE_MUTANT`. Sjednotit (rozšířit `ValidateSet`, nebo ho zrušit a nechat validaci klientu).~~ **Uzavřeno WI-082 (2026-12-02)**, review `agent_pool/shared/reviews/WI-082.md`.
- `compile-check.ps1` leží v `tools/game-unity/`, worker WI-066 ho hledal v `tools/whatif-workshop/` a bránu vynechal. Doplnit cestu do skillu `wi-worker`/`wi-qa` (brány Unity ticketu).
- Main checkout po merge Unity ticketu: `artifacts/wi015/build` je zastaralý → `zonio-preflight-selftest` FAIL 44/45 (znovu 2026-12-02 po WI-066; vyřešeno kopií buildu z worktree se stejným otiskem). Stejná příčina jako follow-up výše (selftest závislý na buildu).

## Z review WI-072 (2026-12-02)
- Placement v datech je roh slotu: `ZonioWorkshopClient.CreateUnit` (`engine-unity/WhatIf/Assets/Scripts/Workshop/ZonioWorkshopClient.cs:148-157`) i `ZonioUnitRegistry.AssignDeterministicFloor0PlacementLocked` (`src/WhatIf.Workshop.Server/ZonioUnitRegistry.cs:781-790`) ukládají `x = slot.x, z = slot.z`. WI-072 to obchází jen při kreslení (`ZonioUnitAssembler.ResolveUnitPosition`). Sjednotit na střed slotu (klient + server + unit test), případně normalizaci v `ZonioControlClient.CreateUnitAsync`; návrh v outboxu WI-072 § „Pro orchestrátora“.
- `console-values.json`: teleport napevno na `f0-s0` (4, 1.5). Dokud `//spawn` vybírá první volný slot na prázdném labu, platí; robustnější je krok „teleport k jednotce `{lastUnit}`“ (nový typ kroku v `lab-oracle`/`WorkshopAutomation`).
- `console-values-light.json` nemá teleport ke světlu, screenshoty jednotku neukazují (důkaz je UI log + popup). Doplnit teleport spolu s předchozím bodem.
- `-OracleMutant` stále bez `placement-ignore-slot` (viz § WI-066).


## Z review WI-075 / WI-076 (2026-12-02)
- `orch-check.py`: brána `pool-status` je PASS, když `pool.py status` doběhne; nekontroluje, že ticket je v `review` (nit).
- Flaky `console-dash.json` na viz: po offline běhu `dash-empty` v klientovi navíc jednotka `sim:i1` → `unitsDelta=2` (1. běh FAIL, 2. PASS; WI-076 outbox). Příčina neměřena (stav fw-lab viz vs. klient).
- `build-client.ps1` pod `powershell -File` nechává osiřelý `.git/nightracer-slot.lock` (mrtvý pid); `Use-NotebookSlot` ho při dalším běhu nepozná jako mrtvý? Ověřit (WI-076 outbox).

## Z review WI-077 / WI-078 (2026-12-02)
- `scripts/test.ps1` globuje jen `tools/assets/test_*.py`; `tools/assets/blender/test_kart_model.py` a `test_veg_lab_species.py` nejsou v `check.ps1` (WI-077 outbox).
- ~~`lab-oracle.ps1:73-80`: `expectUpstream: none` v `reality1` odmítne běh jako INVALID, když klient poslal POST — i `POST /v0/elevator/request` (ne Zonio). `kart-track-walk.json` proto běží `-Mode reality2`. Rozlišit Zonio POSTy od výtahu (WI-078 outbox).~~ **Uzavřeno WI-082 (2026-12-02)**, review `agent_pool/shared/reviews/WI-082.md`.
- Brief/acceptance WI-078 a WI-079 píšou `run-lab.ps1 -Scenario`; skutečný parametr je `-Oracle <cesta>` (opravit v šablonách briefů).
- Oracle krok `elevator` volá `ElevatorPanel.Go` (panel je IMGUI `OnGUI`, raycast klik nejde); podmínkou je aktivní panel = hráč v dosahu dveří. Skutečný klik by chtěl uGUI panel.

## Z review WI-079 kolo 1 (2026-12-02)
- `tools/whatif-workshop/build-client.ps1` nebalí physics plugin `arcade-u2`; dnes to dělá `WorkshopBuilder.BuildPlayer()` přes `package-plugins.ps1 -Ids arcade-u2`. Přesunout do `build-client.ps1` (jedno místo pro build).
- `WorkshopKartBridge` loguje `WORKSHOP KART diag` každých 0,5 s v jízdě → za `--workshop-log-level debug`.
- `handling.default.json` motokáry: `suspension.naturalFrequencyHz 4.5`, `dampingRatio 0.65` (placeholder, nezměřeno) — kvůli dření `COL_body` o podlahu při 1,8 Hz.

## Z review WI-079 kolo 2 (2026-12-02)
- ~~Oracle `kart-drive.json` jede jen rovně (`hold W` 4,2 s); v 5 s narazí do bariéry 1. zatáčky a kolizní sféra `CameraRig` přitáhne kameru nad motokáru. Kamera u bariéry + oracle se zatáčením (celé kolo).~~ **Uzavřeno WI-082 (2026-12-02)**, review `agent_pool/shared/reviews/WI-082.md`.
- `WorkshopKartBridge.TryEnterKart` čte `camera.default.json` (`LoadDefaultLocations`) při každém nasednutí → načíst jednou.

## Z pokynu trať v2 (2026-12-02 ~20:30)
- Propojení trati se 6. patrem (rampa/spirála přes strop, výška stropu, výtah, kolize se střelnicí) — uživatel „klidně propojit 2 patra“ (volitelné); v2 zůstává na 12m patře 5. Ticket až po WI-081 a na pokyn.
- 2026-12-05 (WI-083 review, pro WI-084): oracle kontrola `uiLog~relay ON` falešně zasáhne první jednotku stejné rodiny, protože po druhém `//spawn` Unity přestaví všechny štítky (`unit label ...` pro všechny jednotky) dřív, než dorazí telemetrie nové jednotky. Kontroly štítků v oracle je potřeba vázat na `{lastUnit}`. Doklad: run `20261205-170855-zonio-mqtt-diag` (FAIL krok 26) ve worktree `claude-WI-083`.
- 2026-12-05 (WI-083 approve, pro ZONIO-REQ-004/005): ESP32 rodiny `blind_controller`, `hrv_controller` a `csi_node` počítají `deviceId` v nonce crypto v2 jako `getEfuseMac() >> 16`, tedy `chipId << 8` (`zonio_app/simulace/fw_twin_cpp/arduino_shim/src/Arduino.cpp:612`, `FW/zrfw/esp32s3/blind_controller/v1/v1.ino:8-16`). Ostatní (`light`, `viz/server.mjs:442`, registr) ale počítají s `chipId`. Externí klient s `chipId` proto u `blind` selže, s `chipId << 8` projde (`architecture/workshop/ZONIO-MQTT-DIAGNOSTIC.md` §3–§4). Patří do zadání ZONIO-REQ-004/005 pro zonio lane; what_if kód zonio_app neopravuje.
- 2026-12-05 (WI-083, zonio lane): `FW/zrfw/esp32s3/blind_controller/v1/PROTOCOL.md:12` uvádí u `position/set` jen „AES“, ale `app_blind_manifest.cpp:9` spolu s `blind_peer_policy.h:13-21` vynucují plné HMAC FW_TO_FW → opravit dokumentaci nebo kód.

## Z review WI-095 / WI-096 (2026-12-05)
- Nový ZONIO-REQ „FVE multi-inverter SolaX Ultra + TriplePower v Zonio sim + čtecí/záměrové API pro What If“ (WI-095 §8.3: Z1 + Z2 + nový Z4). Číslo a text až po odpovědích k bodu 12, protože Q5 (čas 1:1) a Q6 (kde žije Cloud sim v7) určují rozhraní.
- WI-043 po „ano“ k bodu 12: do scope zapracovat WI-095 Z1 a §6 (E1–E4 bez ATS a EPS, s vazebním spínačem a UPS, FVE jen uzel) a z WI-096 T1 (pravidla výkazu kabelů) a T2 (katalog 8 symbolů → `catalogId`).
- Zonio lane (informativně, z WI-096): `simulace/plan_maker/server.js:104-117` přes `/source.pdf?file=` pošle libovolný soubor a `app.listen` poslouchá na všech rozhraních. Plan_maker se navíc nespustí (`express` se nenajde ze složky skriptu, nesoulad `/api/plan-editor` vs. `/api/plan-maker` bundle). Řešit jen podle Q1 z WI-096.
- Zonio lane (informativně, z WI-095): `solax_project/server.js:263` čte credentials z `versions/v6/`. Dokumenty o e2e solax sidecaru se rozcházejí (`mount.md:4` 10/10, `:37` 18/18, `IMPLEMENTATION_STATE.md:128` 16/16).
- `rag-query.js` možná po přestavbě indexu vrací exit 255, ačkoli výpis je úplný (hlášeno z WI-095, neověřeno).

## Z review WI-098 (2026-12-05)
- WI-090 (blocked): uložená trasa kabelu má mít vlastní ID úseků, aby ji K4 z `research/claude/wi098-konstrukce-model.md` §3 převedl na odkazy na nosné trasy. Doplnit do briefu WI-090 při jeho uvolnění.
- Brána WI-043: R3 z `wi098` §4 (vlastník `CutPenetration`/`SealPenetration` přechází z `ElectroMutationLog` WI-041 do konstrukčního žurnálu) mění návrh E1/E2. Zapracovat spolu s WI-095 Z1/§6 a WI-096 T1/T2.
- K0–K7 (`wi098` §3): implementační tickety konstrukce založit až po odpovědích QK2–QK5 a ADR konstrukce (K0). K1 sladit s formátem ID otvoru z WI-087.

## Z review WI-084 (2026-12-05)
- `ZonioRequestStore.CloneUnit` nekopíruje pole WI-084 (worker to obešel přes `ZonioUnitRegistry.CloneUnitWithIdentity`). Sjednotit v reworku WI-084 spolu s `CloneResponse`/`CloneRecord`.

- 2026-12-05 (review WI-086): `ZonioTelemetryTests` `TelemetryMockUpstream.Start` na `FreePort()` občas padá s `HttpListenerException` (2/37 běhů). Oprava: retry jako `MockZonioSpawnUpstream.Start()` (`WorkshopSpawnTests.cs:903`) nebo sdílený helper pro mocky. Ticket podle kapacity.
- 2026-12-06 (review WI-087): oracle `zone-fixture-mounts.json` po `STOP` kontroluje jen `blindPos` v rozsahu 5–95, ne shodu s `blindConfirmedPos`; mutant `blind-ignore-stop` padá už na kroku 81 (před `STOP`). Zpřísnit: přidat `blindPos≈blindConfirmedPos` po `STOP` a mutant, který ignoruje jen `IDLE` po pohybu. Vhodné přibalit k WI-089 (žaluzie/ESP-NOW) nebo WI-094.
- 2026-12-06 (review WI-087): `artifacts/knowledge/latest-code-graph.json` po WI-087 zastaralý → `node tools/knowledge/code-graph-cs.js --build` při příští práci s grafem.
