# What If — task index

99 ticketů. Stavy a dependencies: `task_pool.json`; tento index i tickety generuje `python agent_pool/scripts/pool.py render`.

| Ticket | Stav | P | Fáze | Agent/model | Dependencies | Název |
|---|---|---|---|---|---|---|
| [WI-001](tasks/WI-001.md) | done | P0 | M0 | claude/sonnet | — | Stopa zdrojů odzadu: final_for_orchestrator -> GPT-01..08 -> W01–W09 -> W10 (tabulka PE/INT/C/NC) |
| [WI-002](tasks/WI-002.md) | done | P0 | M1 | claude/sonnet | WI-001 | Blokátor 1: autorita interakce mezi fyzikálními ostrovy (PE-017, INT-08, INT-11, C-05, C-06) |
| [WI-003](tasks/WI-003.md) | done | P0 | M1 | claude/sonnet | WI-001 | Blokátor 3: aktivace mutací a závislé fyzikální reprezentace (PE-011, INT-03, INT-12, C-04) |
| [WI-004](tasks/WI-004.md) | done | P0 | M1 | claude/sonnet | WI-001 | Blokátor 2: kauzálně konzistentní obnova více regionů (PE-013, INT-07, C-09, NC-37, NC-46) |
| [WI-005](tasks/WI-005.md) | done | P0 | M1 | claude/sonnet | WI-001 | Blokátor 4: přechody mezi doménami a úrovněmi věrnosti, transakce, větvení (PE-014, PE-018, PE-019, INT-05, INT-06) |
| [WI-006](tasks/WI-006.md) | done | P0 | M1 | claude/opus | WI-004, WI-005, WI-009, WI-018, WI-019, WI-020 | Master Architecture Baseline (integrace blokátorů B1–B4 do jednoho dokumentu) |
| [WI-007](tasks/WI-007.md) | done | P0 | M0 | claude/sonnet | WI-001 | Balík rozhodnutí pro uživatele: USER-001..010 a OQ-01..33 s doporučeními |
| [WI-008](tasks/WI-008.md) | blocked | P1 | M2 | claude/sonnet | WI-006 | Doplnit W01–W09 odkazy na integrované kontrakty (bez přepisu originálů) |
| [WI-009](tasks/WI-009.md) | done | P1 | M0 | claude/sonnet | WI-001 | Analýza mezer: C# What If kód (src/WhatIf.*) proti kontraktům z baseline |
| [WI-010](tasks/WI-010.md) | done | P1 | M2 | claude/opus | WI-006 | Dokončení ADR-001..015 a registru PE-001..020 ve složce decisions/ |
| [WI-011](tasks/WI-011.md) | done | P2 | M3 | claude/sonnet | WI-006, WI-009, WI-021 | Rust jádro: kontraktní crates (čas, prostor, identita, revize) pro Stage 1 (jeden proces) + C ABI pro Unity |
| [WI-012](tasks/WI-012.md) | done | P2 | M3 | claude/sonnet | WI-006, WI-009, WI-021 | Osud C# kódu planety a WorldGen (zůstane, port, nebo obojí); jazyk jádra Rust je už rozhodnut (D-018) |
| [WI-013](tasks/WI-013.md) | done | P0 | W1 | claude/sonnet | — | Dílna: knihovna WhatIf.Workshop (holá patra, moduly, výtah-teleport, hodiny PC) |
| [WI-014](tasks/WI-014.md) | done | P0 | W1 | claude/sonnet | WI-013 | Dílna: localhost server WhatIf.Workshop.Server (HTTP + WebSocket, protokol v0) |
| [WI-015](tasks/WI-015.md) | done | P1 | W1 | claude/sonnet | WI-013, WI-014 | Dílna: Unity scéna v race_game (holá patra z modelu, výtah-teleport přes server) |
| [WI-016](tasks/WI-016.md) | done | P1 | W1 | claude/sonnet | — | Dílna: obří mrakodrap ve velkoměstě Planety 2.0 — dimenze, hratelnost a limity enginu (research) |
| [WI-017](tasks/WI-017.md) | blocked | P1 | W1 | claude/sonnet | WI-013, WI-014, WI-015 | Dílna: motokárová hala v Unity (trať 800 m v hale bez sloupů, auto, měření m5) |
| [WI-018](tasks/WI-018.md) | done | P0 | M1 | claude/sonnet | WI-001 | Rework blokátoru 1 (B1) jen z research/gpt: autorita interakce mezi fyzikálními ostrovy |
| [WI-019](tasks/WI-019.md) | done | P0 | M1 | claude/sonnet | WI-001 | Rework blokátoru 3 (B3) jen z research/gpt: aktivace mutací a závislé fyzikální reprezentace |
| [WI-020](tasks/WI-020.md) | done | P0 | M0 | claude/sonnet | WI-001 | Rework balíku rozhodnutí uživatele (USER_DECISIONS) jen z research/gpt |
| [WI-021](tasks/WI-021.md) | done | P1 | M1 | claude/opus | WI-010 | Cleanup rozhodnutí: sjednotit rozhodnutí rozházená v research/gpt a research/claude do jednoho rejstříku |
| [WI-022](tasks/WI-022.md) | done | P1 | M3 | claude/sonnet | WI-011 | A/B test jazyka jádra: Rust vs C# — režie celé cesty (generátor -> autorita -> Unity) a kernely |
| [WI-023](tasks/WI-023.md) | done | P1 | M1 | claude/sonnet | WI-021, WI-012 | Úklid architektury: MASTER_BASELINE §5/§8/§10 a blokátory B1–B4 podle DECISION_LOG |
| [WI-024](tasks/WI-024.md) | done | P1 | M3 | claude/opus | WI-012 | Kontrakt sektoru planety: verze generátoru, hash, kolizní obsah (C# generátor na serveru -> autorita) |
| [WI-025](tasks/WI-025.md) | done | P2 | W1 | claude/sonnet | WI-014 | Dílna: obsah venkovních parcel jako data (střelnice 300 m, trafostanice, generátory) |
| [WI-026](tasks/WI-026.md) | done | P1 | M3 | claude/sonnet | WI-011 | Časové škály TT/TAI/UTC/TCG/TCB/TDB/UT1 a testovací vektory V1 (ERFA + přestupné sekundy) |
| [WI-027](tasks/WI-027.md) | done | P0 | M4 | claude/sonnet | — | Import výstupu RG-237 z race_game do what_if (Unity WhatIf, WhatIf.WorldGen, NightRacer.Vehicle*, nástroje) |
| [WI-028](tasks/WI-028.md) | done | P0 | W2 | claude/sonnet | — | Zonio Lab (Realita 1): lokální baseline, zdroje pravdy a čtecí kontrakt ZonioReadObserver (/v0/zonio/*) |
| [WI-029](tasks/WI-029.md) | done | P0 | W2 | claude/sonnet | — | Zonio Lab (Realita 1): protokol opakovatelného A/B experimentu (Grow LED + weather) a evidence pro pool |
| [WI-030](tasks/WI-030.md) | done | P0 | W2 | claude/sonnet | WI-028 | WhatIf.Workshop.Server: read-only ZonioReadObserver, /v0/zonio/* a lehký .js zobrazovač /viewer/ |
| [WI-031](tasks/WI-031.md) | done | P0 | W2 | claude/sonnet | WI-029 | Zonio Lab: opakovatelný A/B runner nad run-grow-led-soak.mjs (A/A, negativní kontrola, evidence pro pool) |
| [WI-032](tasks/WI-032.md) | done | P0 | W2 | claude/sonnet | WI-027, WI-030 | Unity Dílna (Realita 1): nativní uGUI čtecí panel, 3D pracovní stůl a 5stavový NPC automat |
| [WI-033](tasks/WI-033.md) | done | P0 | W2 | claude/sonnet | WI-030 | WhatIf.Workshop.Server (Realita 1): konfigurovatelný upstream, HTTPS dashboardUrl a interaktivní /viewer/ |
| [WI-034](tasks/WI-034.md) | done | P0 | W2 | claude/sonnet | WI-031 | Zonio Lab: CLI/env přepínače v run-grow-led-soak.mjs a plné A/B s *_candidate.exe |
| [WI-035](tasks/WI-035.md) | done | P2 | W2 | claude/sonnet | WI-032 | Úklid: přidat Unity Library/ a UserSettings/ do engine-unity/WhatIf/.gitignore |
| [WI-036](tasks/WI-036.md) | done | P0 | W2 | claude/sonnet | WI-034 | Zonio Lab: rebuild *_candidate.exe v zonio_app a živé A/B měření |
| [WI-037](tasks/WI-037.md) | done | P0 | W2 | claude/opus | WI-033 | Dílna Realita 1: kontrakt obousměrného sestavování jednotek (D-044) |
| [WI-038](tasks/WI-038.md) | done | P0 | W2 | claude/sonnet | WI-037 | WhatIf.Workshop.Server (Realita 1): zápisový a synchronizační klient pro sestavování jednotek (D-044) |
| [WI-039](tasks/WI-039.md) | done | P1 | W2 | claude/sonnet | WI-037 | Zonio Lab (zonio_app): HTTP link.create/link.remove/fw.close a /ai/v1/families pro plné vazby |
| [WI-040](tasks/WI-040.md) | done | P0 | W2 | claude/sonnet | WI-038 | Unity Dílna (Realita 1): ZonioUnitAssembler, UI stavby jednotek a 1080p integrační měření |
| [WI-041](tasks/WI-041.md) | done | P1 | W2 | claude/sonnet | WI-040 | Dílna Elektro (research): architektura hratelné a generovatelné elektro vrstvy (komponenty s ID, svorky, trasy, úpravy budov) |
| [WI-042](tasks/WI-042.md) | done | P1 | W2 | claude/sonnet | WI-040 | Dílna Elektro (research): přímé/nepřímé měření s MTP, HDO K1 / N 0 %, oddělovací relé a výrobny do 100 kW |
| [WI-043](tasks/WI-043.md) | blocked | P1 | W2 | claude/sonnet | WI-041, WI-042 | Dílna Elektro (implementační brána): jádro komponent, svorek, tras a měření v WhatIf.Workshop (čeká na validaci uživatele) |
| [WI-044](tasks/WI-044.md) | done | P0 | W2 | claude/sonnet | WI-039, WI-040 | Zonio Lab (Realita 1): živý E2E kouřový test Unity Dílna -> WhatIf.Workshop.Server -> viz/server.mjs |
| [WI-045](tasks/WI-045.md) | done | P2 | M3 | claude/sonnet | WI-026 | whatif-time: validace skoků DTAI v LeapTable::parse a chování Ut1::to_utc u záporného/ne-+1 skoku |
| [WI-046](tasks/WI-046.md) | done | P0 | W2 | claude/sonnet | WI-044 | Zonio Lab (Realita 1): oprava živého E2E (configgate retry, link_bridge HTTP a WorkshopAutomation) |
| [WI-047](tasks/WI-047.md) | done | P2 | W1 | claude/sonnet | WI-025 | Dílna: přesun PlotKinds.Range300 do SiteModel.cs a rozšíření testů SiteLayout v WhatIf.Workshop.Server.Tests |
| [WI-048](tasks/WI-048.md) | done | P2 | M3 | claude/sonnet | WI-022 | whatif-spatial: diagnostika a optimalizace Kernel K2 (normalize) proti C# |
| [WI-049](tasks/WI-049.md) | done | P1 | W2 | claude/sonnet | WI-046 | Zonio Lab (Realita 1): link.remove a matchPlain/outputPlain v WhatIf.Workshop.Server a Unity klientu |
| [WI-050](tasks/WI-050.md) | done | P1 | W2 | claude/sonnet | WI-040 | Zonio Lab (Realita 1): inventář ESP desek a periferií ze zrfw + Zonio wiki a návrh parametrické 3D knihovny (research) |
| [WI-051](tasks/WI-051.md) | done | P1 | W2 | claude/sonnet | WI-050 | Zonio Lab (Realita 1): katalog desek/periferií a DTO (ZonioBoardCatalog) |
| [WI-052](tasks/WI-052.md) | done | P1 | W2 | claude/sonnet | WI-051 | Zonio Lab (Realita 1): procedurální 3D generátor desek, modulů a protoboardů v Unity |
| [WI-053](tasks/WI-053.md) | done | P1 | W2 | claude/sonnet | WI-052 | Zonio Lab (Realita 1): Dupont vodiče a napojení na lokální zapojení a ZonioUnitLinkDef |
| [WI-054](tasks/WI-054.md) | done | P0 | W3 | claude/sonnet | — | Paměťová vrstva: úklid rozporů a duplicit, neutrální jádro + runner přílohy, skill wi-cleanup a pojmenovaní subagenti |
| [WI-055](tasks/WI-055.md) | done | P0 | W3 | claude/sonnet | — | QA prostředí Dílny: kanonický spouštěč labu, logy serveru a klienta, výsledkový oracle cestou hráče, skill wi-qa |
| [WI-056](tasks/WI-056.md) | done | P0 | W3 | claude/sonnet | WI-055 | Dílna: příkazová konzole vlevo dole (L2J styl), vyskakovací okna, log view; pravé panely zrušeny |
| [WI-057](tasks/WI-057.md) | done | P1 | W3 | claude/sonnet | — | Dílna (research): per-unit telemetrie a ovládání ze Zonio (Home Sim, fw-lab, MQTT) a zařízení v místnosti (světla, žaluzie, meteostanice, stůl) |
| [WI-058](tasks/WI-058.md) | done | P1 | W2 | claude/sonnet | — | Elektro R1 (research): FVE, backup/EPS SolaX master/slave bez paralel boxu, nn generátory a kontrakt elektro služby ↔ solax_project |
| [WI-059](tasks/WI-059.md) | done | P2 | W2 | claude/sonnet | WI-058 | Elektro R2 (research): upgrade FVE v Zonio sim — více měničů, paralelní režim, stringy/MPPT (plán pro zonio lane) |
| [WI-060](tasks/WI-060.md) | done | P2 | W2 | claude/sonnet | — | Elektro R3 (research): plan_maker ↔ elektro DTO, 3D trasy, výpočet délek ve službě a rozhraní pro AI agenty |
| [WI-061](tasks/WI-061.md) | done | P1 | W3 | claude/sonnet | — | Odebrat KN5 (NightRacer only) z what_if bez dopadu na race_game |
| [WI-062](tasks/WI-062.md) | done | P0 | W3 | claude/sonnet | — | Review brány: approve jen s verdiktem ke každému acceptance kritériu, kontrola necommitnutého stavu poolu, tests/knowledge v test.ps1 |
| [WI-063](tasks/WI-063.md) | done | P1 | W3 | claude/sonnet | — | Sdílené úložiště dat (ADR-018, fáze 1): D:/workspace/shared-assets přes junctiony, resolver store_paths.py, konec cest do race_game |
| [WI-064](tasks/WI-064.md) | done | P1 | W3 | claude/sonnet | WI-055 | Dílna server: per-unit telemetrie z fw-lab + POST /v0/zonio/units/{id}/control (WI-057 A) |
| [WI-065](tasks/WI-065.md) | done | P1 | W3 | claude/sonnet | WI-056 | Dílna klient: příjem per-unit telemetrie, štítek jednotky a //values (WI-057 B) |
| [WI-066](tasks/WI-066.md) | done | P1 | W3 | claude/sonnet | WI-065 | Dílna: dashboard jako herní obrazovka (bez prohlížeče) |
| [WI-067](tasks/WI-067.md) | done | P1 | W3 | claude/sonnet | WI-055 | run-lab preflight pro -Upstream zonio: IP v .env, readiness app, diagnóza „odmítá připojení“ |
| [WI-068](tasks/WI-068.md) | done | P2 | W3 | claude/sonnet | — | Znalostní vrstva: oprava indexace (Unity cesta, rust/.mjs/research), isStale code-graphu, eval Code graph, rozdělení workshop.md |
| [WI-069](tasks/WI-069.md) | done | P1 | W3 | claude/sonnet | — | Push místo pull: brief-graph-check.py / make-prompt.py vypíšou dopad vlastněných cest (code-graph, reviews, follow-ups) |
| [WI-070](tasks/WI-070.md) | done | P2 | W3 | claude/sonnet | — | Dílna HUD: bez per-frame alokací v OnGUI a nápověda nepřekrývá konzoli |
| [WI-071](tasks/WI-071.md) | done | P2 | W3 | claude/sonnet | — | Znalostní vrstva: holý název C# symbolu vrátí zdrojový .cs v top 5; test-zonio-preflight v test.ps1 |
| [WI-072](tasks/WI-072.md) | done | P2 | W3 | claude/sonnet | WI-065 | Dílna: jednotka Zonio se staví na slot, ne na (0,0,0); screenshot štítku v oraclu |
| [WI-073](tasks/WI-073.md) | done | P2 | W3 | claude/sonnet | — | Dílna QA: měření a lab odmítnou build starší než zdroj (otisk zdrojů z build-client.ps1) |
| [WI-074](tasks/WI-074.md) | done | P2 | W3 | claude/sonnet | — | check.ps1: časový test RG-207 SurfaceSector.Sample bez falešných pádů pod souběžnou zátěží (rozpočet 1,5 ms beze změny) |
| [WI-075](tasks/WI-075.md) | done | P2 | W3 | claude/sonnet | — | Nástroje orchestrátora: orch-check.py (pre-review) + wiki-rag-gate.py (post-approve), oprava šablony review promptu a rag-query exportu |
| [WI-076](tasks/WI-076.md) | done | P2 | W3 | claude/sonnet | — | QA nástroje Dílny: -OracleMutant sjednocen, selftest bez artifacts/wi015/build, zámek slotu až po build stampu, oracle console-dash-offline, flaky ZonioObserverTests, skill wi-qa/wi-worker |
| [WI-077](tasks/WI-077.md) | done | P1 | W1 | claude/opus | — | Motokára v Blenderu: deterministický headless skript, balíček assets/original/whatif-kart (glb + vehicle.json + handling), rendery |
| [WI-078](tasks/WI-078.md) | done | P1 | W1 | claude/sonnet | — | Motokárová trať v what_if Unity: KartTrack z WI-017 do main, KartTrackBuilder na patře 5, cesta od výtahu k boxům |
| [WI-079](tasks/WI-079.md) | done | P1 | W1 | claude/sonnet | WI-077, WI-078 | Motokára ve hře: import whatif-kart, lak body_paint z race_game, spawn v boxech, nasednutí od výtahu, jízda po trati |
| [WI-080](tasks/WI-080.md) | done | P1 | W1 | claude/opus | — | Trať v2 (model): 3D osa s nadjezdy a podjezdy přes celou výšku patra 5, typy bariér, data kart-track.v2.json, testy, náhled PNG |
| [WI-082](tasks/WI-082.md) | done | P1 | W1 | claude/sonnet | WI-081 | Oracle celé kolo motokárou (autopilot po ose trati), kamera u bariéry, lab reality1 s výtahem |
| [WI-081](tasks/WI-081.md) | done | P1 | W1 | claude/sonnet | WI-080 | Trať v2 v Unity: rampy, mosty s pilíři, podjezdy, sloupce pneumatik a svodidla místo zdí (viditelná v launcheru) |
| [WI-083](tasks/WI-083.md) | done | P0 | W3 | claude/sonnet | WI-055, WI-056, WI-057, WI-064, WI-065, WI-072 | Dílna Zonio P0: živá reprodukce MQTT od herního spawnu po externí příkaz |
| [WI-084](tasks/WI-084.md) | done | P0 | W3 | claude/sonnet | WI-083 | Dílna Zonio: trvalá identita výskytu, revize a readiness (strana What If) |
| [WI-085](tasks/WI-085.md) | blocked | P0 | W3 | claude/sonnet | WI-084 | Dílna Zonio P0: nezávislý MQTT dashboard a Zonio web na telefonu |
| [WI-086](tasks/WI-086.md) | done | P1 | W3 | claude/sonnet | WI-084 | Dílna: Alt+G, spawn podle definice, držení a vystřelení předmětu |
| [WI-087](tasks/WI-087.md) | done | P1 | W3 | claude/sonnet | WI-086 | Dílna: spawnovatelná okna, svítidla, žaluzie a montáž twinu |
| [WI-088](tasks/WI-088.md) | blocked | P1 | W3 | claude/sonnet | WI-085, WI-087 | Dílna Zonio: dotykový twin a klikací inspektor MQTT kanálů |
| [WI-089](tasks/WI-089.md) | blocked | P1 | W3 | claude/sonnet | WI-088 | Dílna Zonio: nativní ESP-NOW vazby pro světlo a žaluzii |
| [WI-090](tasks/WI-090.md) | blocked | P1 | W3 | claude/sonnet | WI-043, WI-053, WI-060, WI-087 | Dílna Elektro: trvalý kabel a autoritativní graf spínaného okruhu |
| [WI-091](tasks/WI-091.md) | todo | P1 | W3 | claude/sonnet | WI-090 | Dílna Elektro: herní spawn kabelů, konce a trasování |
| [WI-092](tasks/WI-092.md) | todo | P1 | W3 | claude/sonnet | WI-088, WI-091 | Dílna Elektro: účinek živého relé a kabelů na osvětlení prostoru |
| [WI-093](tasks/WI-093.md) | todo | P1 | W3 | claude/sonnet | WI-066, WI-085 | Dílna: hologram ve scéně s více dashboardy a správnou session |
| [WI-094](tasks/WI-094.md) | todo | P1 | W3 | claude/sonnet | WI-089, WI-092, WI-093 | Dílna Zonio: výsledková akceptace od Alt+G po telefon a MQTT |
| [WI-095](tasks/WI-095.md) | done | P1 | W2 | claude/opus | WI-058, WI-059, WI-060 | Elektro R4 (research): zapracovat odpovědi elektrikáře 2026-12-05 (UPS, provoz zdrojů, Solax Ultra, TriplePower, autorita sim, Solax Cloud sim, průřezy) do návrhu R1–R3 |
| [WI-096](tasks/WI-096.md) | done | P2 | W2 | claude/sonnet | WI-060 | Konstrukce (research): plan_maker — použít, portovat, nebo vyřadit pro stavební část What If |
| [WI-097](tasks/WI-097.md) | blocked | P0 | W3 | claude/sonnet | WI-084 | Dílna Zonio: pojmenovaná session, generace a korelace Gate (po ZONIO-REQ-004) |
| [WI-098](tasks/WI-098.md) | done | P2 | W2 | claude/opus | WI-096 | Konstrukce (research): model stavby domů, sítí a rozvodů nad BuildingSpec a ADR-013 (T3 z WI-096) |
| [WI-099](tasks/WI-099.md) | review | P2 | W3 | claude/sonnet | WI-087 | Testy Workshop serveru: retry portu u mock upstreamů (HttpListenerException) |
