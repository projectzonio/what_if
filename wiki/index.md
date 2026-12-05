# What If wiki — index

Jeden řádek na stránku: `- [type] slug — popis`. Konvence: [[obsidian-wiki-conventions]].
Stav ticketů sem nepatří: `task_pool.json` (main checkout) / `rag-query.js --query "WI-0xx stav"`.

## Decision

- [decision] knowledge-layer-separate-from-zonio — race_game pool/plán kanonický, Zonio pool zastaralý; nástroje se nekopírují, nové v Pythonu, občasné Zonio nástroje na místě
- [decision] source-precedence — platí jen `research/gpt/`, čte se odzadu: GPT Final -> GPT-01..08 (návrhy architektury); W01–W09 smazané a zakázané, `audit/` a `integration/` jen rejstřík ID (PD-002, 2026-11-24)
- [decision] shared-asset-store — sdílené úložiště dat mimo repozitáře `D:/workspace/shared-assets` (ADR-018, D-047): CC0 binárky a OSM/DEM jednou, provenance v repu, fáze 1 junctiony do race_game hotová (`WI-063`: `store_paths.py`, `link-store.ps1`, `verify-store.py`, hygiene)

## Entity

- [entity] agent-skills — registr skillů `wi-orchestrator`, `wi-worker`, `wi-knowledge`, `wi-cleanup`, `wi-qa`, runner přílohy (runner volí pipeline podle limitů), orchestrace bez subagentů (PD-008) a jak je `rag-query` nabízí jako karty
- [entity] rag-knowledge-tools — RAG/GraphRAG-lite `tools/knowledge`: dotaz, C# graf, živý stav ticketů z main, auto-rebuild, evaluace, dovednostní karty
- [entity] review-tools — `tools/review` (S1, manual-test, branch-scope): co kontrolují a pasti
- [entity] what-if-planet-anchors — kotvy planety What If (RG-177 spike 1): sídla jako čistá funkce buňky (level 9/10/11), RNG síť po vrstvách, koridory A* 200 m na povrchu bez vody, segmenty <= 5 km s připnutými spoji; proti region světům n1 0 vs 27-193, komponenta 98-99 % vs 6-7 %
- [entity] what-if-planet-far-layer — vzdálená vrstva planety What If (RG-171): CDLOD quadtree na stěnu krychle level 0..13 nad povrchem, díra po sektorech level 15, sukně z naměřené mezery, rozpočet uzlů/trojúhelníků/paměti pro UHD
- [entity] what-if-planet-runtime — streamovací runtime planety What If (RG-172): PlanetStreamer na hlavním vlákně, region světy a sektory na vláknech na pozadí, prefetch podle rychlosti, díra jen pro hotové sektory, LRU cache; jízda 4x bez děr, úzké hrdlo stavba regionu
- [entity] what-if-planet-surface — povrch planety What If (RG-168): čistá funkce (seed, směr) — kontinenty s hladinou moře z kvantilu, oceán/šelf/pláž, jezera v buňkách 8 km bez úniku, les z teploty a vlhkosti; API `PlanetSurface.Height/Sample`, `SurfaceSector`, rozpočet sektoru
- [entity] what-if-planet-viewer — prohlížeč planety What If v0 (RG-179): `--stream-map planet` v KN5 playeru, kotvové sektory + far vrstva + floating origin, run-viewer.ps1, řádky v1-v6 na UHD, jízda OK (placeholder vzhled, chybí silnice a orbit)
- [entity] what-if-project — přehled projektu: kde je výzkum, pool, planetární engine, generátor, wiki a skilly
- [entity] workshop-kart-track — motokárová trať Dílny na patře 5: `KartTrack.cs`, `KartTrackBuilder`, boxy, chodník od výtahu, oracle `kart-track-walk.json` (`WI-078`); model v2 s nadjezdy `KartTrackV2.cs` + `kart-track.v2.json` (`WI-080`)
- [entity] whatif-kart — procedurální motokára z headless Blenderu 5.2 (`kart_model.py`, balíček `assets/original/whatif-kart`, deterministický glb, `WI-077`; ve hře `WorkshopKartBridge`, F, `kart-drive.json`, `WI-079`)
- [entity] what-if-unity-vehicle-base — Unity projekt `engine-unity/WhatIf` a jádro jízdy/fyziky `NightRacer.*` importované z `race_game` (`RG-237` / `WI-027`), 4× `compile-check`, `sync-workshop-dll`, `37` runnerů v `test.ps1`
- [entity] what-if-planet-sector-contract — kontrakt sektoru planety (WI-024, Proposed): identita generátoru, rozpis hashe po bajtech, failed_sources, švy podloží, dvě verze generátoru what_if/race_game
- [entity] whatif-core-rust — Rust jádro `rust/` (WI-011): WorldInstant, časové škály TT/TAI/UTC/UT1/TCG/TCB/TDB s vektory ERFA (WI-026) a validací skoků ±1 s / záporné mezery UT1 (WI-045), SpatialState s K2 `normalize` fast-path (WI-048), EntityId, RevisionVector, C ABI + interop test; A/B test Rust vs C# (WI-022): režie NE, D-032
- [entity] workshop — rozcestník (WI-068: rozdělena na workshop-*); **ovládání dnes (po WI-056): příkazová konzole vlevo dole + popupy a herní `//dash` ([[workshop-console]], [[workshop-dashboard]]), pravé panely zrušeny**; Dílna W1/W2: mrakodrap s holými patry (pásy, haly bez sloupů), výtah-teleport, moduly, venkovní parcely (`PlotKinds.Range300`, `WI-047`), localhost server s konfigurovatelným `ZonioReadObserver`, obousměrnou vrstvou `zonio-unit-bridge` (`ZonioUnitRegistry`, `ZonioControlClient`, `ZonioRequestStore`, `WI-038`, `link_bridge` + `configgate` retry `WI-046`), katalogem desek `ZonioBoardCatalog` (`WI-051`) a `/viewer/` (`WI-030`, `WI-033`), Zonio Lab `link.create`/`link.remove`/`fw.close` + `/ai/v1/families` (`WI-039`), Unity Realita 1 (`WI-032`, `WI-040` `ZonioUnitAssembler` + `ZonioBuildPanel`, panel zrušen `WI-056`), živý E2E kouřový test (`WI-044`, zelený běh `WI-046`, `test-reality1-live.ps1`), `tools/zonio-lab` A/A+A/B runner a živý běh `ab_wi036_live` (`WI-031`, `WI-034`, `WI-036`), kontrakt `ADR-017` (`WI-037`, `D-044`) a odkaz na [[workshop-elektro]] (`WI-041`, `WI-042`); velikost WI-016 160 × 120 m / 108 pater / ≈ 415 m, limity landmark za 760 m a velkoměsto vs 3 ms
- [entity] workshop-client — Dílna: Unity klient (`WI-015`, `WI-032`, `WI-040`), Zonio panel (historie, zrušen `WI-056` → [[workshop-console]]), 3D desky a Dupont vodiče (`WI-050`..`WI-053`), HUD bez alokací (`WI-070`)
- [entity] workshop-console — Dílna: příkazová konzole vlevo dole (`WI-056`: `//help //status //units //spawn //remove //link //unlink //assign //values //log //tp`, popupy, `GET /v0/log/tail`, pravé panely zrušeny, oracle `console-*.json` + kroky `key`/`type`), preflight `-Upstream zonio` (`WI-067`) a past Windows refused ≈ 2 s na loopbacku
- [entity] workshop-dashboard — Dílna: herní dashboard Zonio `//dash` bez prohlížeče (`WI-066`: karty jednotek s kvalitou a hodnotami přes `ZonioTelemetryText`, banner offline, oracle `console-dash.json`, mutant `dash-empty`)
- [entity] workshop-elektro — Dílna Elektro (`WI-041`, `WI-042`, provisional): architektura hratelné a generovatelné elektro vrstvy (`ElectroComponentDef`, `ElectroTerminalDef`, `ElectroCableDef`, `ElectroBackboneGenerator` + `ElectroMutationLog`, trasy/prostupy), rozbor schématu nepřímého měření s `MTP1–3`, `FA01 400A`, `FU01`, `ZS`, `ELM+BS`, `OR`, `HDO K1 -> N 0%` z `L1`, výrobna ≤ `100 kW`; R1 FVE/backup (`WI-058`), R2 upgrade FVE v Zonio sim (`WI-059`), R3 plan_maker (`WI-060`); R4 odpovědi elektrikáře (`WI-095`: UPS, paralelní zdroje bez EPS/ATS, vazební spínač, SolaX Ultra/TriplePower, Cloud sim v7, průřezy po obvodech); plan_maker → portovat znalost, ne kód (`WI-096`), model konstrukce `WI-098`; `WI-043` `blocked` do rozpadu
- [entity] workshop-konstrukce — Dílna Konstrukce (`WI-098`, provisional, návrh v1): L0 generované desky/zdi/otvory/střecha + konstrukční žurnál mutací podle ADR-013, sémantická ID místo pořadových `f{f}-s{n}`, prostup patří konstrukci (R3 → brána WI-043), výkaz materiálu jako projekce z `09-material.js`, rozpad K0–K7, otázky QK2–QK5
- [entity] workshop-qa-lab — Dílna: QA lab `run-lab.ps1`/oracle (`WI-055`), per-unit telemetrie (`WI-057`), preflight Zonio (`WI-067`)
- [entity] workshop-server — Dílna: localhost server `WI-014` (protokol v0, endpointy) a čtecí vrstva Zonio Reality 1 (`WI-028`, `WI-030`, `WI-033`)
- [entity] workshop-site — Dílna: venkovní parcely `SiteLayoutGenerator` (`WI-025`, `WI-047`), střelnice 300 m, trafostanice
- [entity] workshop-units — Dílna: obousměrné jednotky Zonio, most `zonio-unit-bridge`, katalog desek, per-unit telemetrie a control, placement na slotu, požadavky ZONIO-REQ (`WI-037`, `WI-038`, `WI-051`, `WI-064`, `WI-072`), živá MQTT diagnostika a sonda `zonio-mqtt-probe.mjs` (`WI-083`), identita výskytu `spawnId`/revize a stavy připravenosti (`WI-084`), katalog Alt+G a let do slotu (`WI-086`), okna/svítidla/žaluzie a montážní kotvy (`WI-087`)
- [entity] workshop-zonio-lab — Dílna: Zonio Lab A/B runner, rozšíření HTTP rozhraní, živý E2E (`WI-029`..`WI-046`)
- [entity] worldgen-sweep — test deštěm a záplavou `--stream-run sweep` (RG-122): blokový fyzikální sweep, typy vad, injecty, pravidlo před jízdou
- [entity] worldgen — generátor silniční sítě a terénu (headless): fáze, uliční růst W3.1, terén/tunely/viadukty W5a, API dlaždic, determinismus jako brána

## Concept

- [concept] agent-harness-traps — spočítané pasti harnessu: heredoc nad ~7,5k znaků, Read před Write, sleep, Monitor, PIL s -I, robocopy
- [concept] external-tools-zonio — katalog externích Zonio nástrojů: úkon → příkaz → co odmítá, ověřeno nad race_game
- [concept] obsidian-wiki-conventions — typy stránek, frontmatter, wikilinky, index/log; Obsidian jako vault, ne zdroj pravdy
- [concept] memory-layer-hygiene — paměťová vrstva: jeden vlastník na pravidlo, novější pokyn uživatele má přednost, audit rozporů/duplicit/mrtvých cest a starých znění (audit-memory-layer.py, skill wi-cleanup), runner přílohy Claude/agy, orchestrace bez subagentů (PD-008, 2026-12-03)
- [concept] orchestration-workflow — otestovaná pipeline orchestrátor → uživatel → worker (ADR-028), co se neosvědčilo, co zůstává uživateli
- [concept] planetary-engine-research — stav architektonického výzkumu: osm GPT návrhů, čtyři blokátory baseline, PE/INT/C rejstříky, OQ/USER otázky
- [concept] research-evidence — pravidla research ticketů proti AI slopu a AI pastem (třídy V/M/E/O), kapacita slotů ADR-035 (1 slot = 1 implementační / 3 research), externí workery ADR-036 (ChatGPT, intake do .planning/external), první dávka planet research
- [concept] what-if-planet-engine — vstup pro samostatný projekt What If (RG-153): připnuté SHA Exolune/SFSIM, rámce u pólů (paralelní přenos + cube-sphere id), tečný rámec na sektor 256 m, šum bez GPU FP64, rozpočet UHD a IO na km/h; RG-155 návrh WI-ADR-001 (equal-angle cube √2), SFSIM bez hystereze LOD, protokol CPU experimentu; RG-160 obsah planety (procedurální báze vs Copernicus DEM), kontrakt SectorPlanetInput, šev CDLOD + sukně, silnice přes hrany kostky (portály s, angle)
- [concept] workflow-tools — katalog úkon → race_game nástroj (pool, worktree, check, zámek měření, S1, KN5, review)
- [concept] worldgen-materials — materiály WorldGenu z jednobarevných na texturovanou testovací dlaždici: Kn5Multilayer je už 4vrstvý splat, UV silnic po délce, nulové UV křižovatek, limity URP 6000.3 (mip streaming polí, decaly vs SRP Batcher), pořadí Low/Medium/High a GPU měření T1..T8 (RG-145)
- [concept] worldgen-vegetation-buildings — vegetace a budovy pro WorldGen (RG-149): Unity-free fáze Scatter po sektorech, procedurální low-poly stromy/domy, RenderMeshInstanced bez GameObjectů, Low +1,0 ms (odhad), tickety V1..V4 navržené
