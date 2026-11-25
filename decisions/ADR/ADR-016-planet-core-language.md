# ADR-016: Jazyk autoritativního jádra a osud C# planetárního enginu / WorldGen

- **Stav:** **Část 1 (jazyk jádra): Accepted, podmínka A/B splněna** (`D-018`, `D-031`, `D-032`, `WI-022`) · **Část 2 (osud C# kódu `src/WhatIf.Planet*`, `src/WhatIf.WorldGen`): Accepted pro první etapu** (`D-030`) · `DECISION_LOG` (`decisions/DECISION_LOG.md`): D-017 (nahrazeno), D-018, D-030, D-031, D-032, RZ-01 (uzavřen)
- **Datum:** 2026-11-24 (WI-012), 2026-11-25 (Rework 1: D-030, D-031; výsledek WI-022: D-032)
- **PE:** PE-007, PE-009, PE-010 (`decisions/PE_REGISTER.md`), ADR-005, ADR-015
- **Rozpory:** RZ-01 (`decisions/DECISION_LOG.md`, C++ vs Rust — uzavřen D-018, upřesněn D-031); INT-04 determinismus po doménách (`architecture/MASTER_BASELINE.md:230`)
- **Validace:** V5 Determinismus a obnova, V8 Klient (MB §9); C ABI `WorldInstant` interop (WI-011); A/B test WI-022 (Rust vs C#)
- **Podklad:** `research/gpt/final_for_orchestrator.md:68`, `:522-526`, `:999`, `research/gpt/gpt07.md:677`, `:1283-1287`, MB §3.6, §6 (INT-04), `D:/workspace/race_game/.planning/race-game/docs/decisions.md` (ADR-042 body 6–7)

## Část 1 — Jazyk autoritativního jádra (Accepted, podmínka A/B splněna)

1. **Autoritativní simulační runtime je v Rustu; podmínka A/B testu `WI-022` (Rust vs C#) je vyhodnocená, „režie NE“ (`D-032`, `experiments/core-lang-ab/RESULTS.md`)** (`D-018`, `D-031` v `decisions/DECISION_LOG.md`; shoda s `research/gpt/final_for_orchestrator.md:68`). Při režii by podle `D-031` zůstalo jádro v C#; to nenastalo. Původní zmínka C++ (`D-017`) je nahrazena (`RZ-01` uzavřen; uživatel v `D-031` upřesnil, že „c++“ nemyslel doslova).
2. **Unity zůstává jen prezentační klient**, nikdy autorita (`research/gpt/final_for_orchestrator.md:87`, `:522-526`, `:889`). Napojení Unity Mono na Rust jádro probíhá přes `cdylib` C ABI + P/Invoke (`decisions/USER_DECISIONS.md:9`), ověřeno pro `WorldInstant` (`i128` přes `i64 hi, u64 lo`, WI-011).
3. **ECS je interní implementační strategie uvnitř jádra**, nikoli vnější kontrakt identity ani perzistence (ADR-005:19-21, `:38`).

## Část 2 — Osud existujícího C# kódu (Accepted pro první etapu, D-030)

### Změřený rozsah C# kódu (`git ls-files`, 2026-11-25)

Produkční knihovny jsou `netstandard2.1` bez NuGet balíčků a bez Unity referencí (řetěz `Planet` → `WorldGen` = **7 345 řádků** v 30 `.cs`):

| Projekt / skupina | `.cs` | Řádky | Závislosti (`ProjectReference`) | Volá se za běhu? |
|---|---:|---:|---|---|
| `src/WhatIf.Planet` | 6 | 838 | — | Ano (základ pro `SectorAdapter.cs:74-75`, `AnchorWorld.cs:111`) |
| `src/WhatIf.Planet.Surface` | 5 | 642 | `Planet` | Ano (`AnchorWorld.cs:111`, `SectorAdapter.cs:47`) |
| `src/WhatIf.Planet.WorldGen` | 2 | 187 | `Planet`, `Surface`, `WorldGen` | Ano (`SectorAdapter.cs:47`, `:50` staví `TerrainModel` po sektorech) |
| `src/WhatIf.Planet.Anchors` | 6 | 1 195 | `Planet`, `Surface`, `WorldGen`, `Planet.WorldGen` | Ano (`AnchorWorld.cs:87` `Generator.Run`; `AnchorSector.cs:16`, `:36`) |
| `src/WhatIf.WorldGen` | 11 | 4 483 | — | Ano (volán z `AnchorWorld.cs:87`, `SectorAdapter.cs:47`, `AnchorSector.cs:36`) |
| `src/WhatIf.Planet.FarLayer` | 5 | 479 | `Planet` | Vzdálená vrstva planety (bez `WorldGen`) |
| `src/WhatIf.Planet.Runtime` | 3 | 516 | `Planet`, `WorldGen`, `FarLayer` | Sestavení běhu planety |
| Experimenty (`src/WhatIf.Planet*.Experiment`, 5 sad) | 28 | 4 346 | různé `Planet*`, `WorldGen` | Ne (výzkumné konzolové běžce) |
| Testy (`tests/WhatIf.{Planet*,WorldGen}.Tests`, 6 sad) | 7 | 1 871 | testované knihovny | Ne (ověřovací sady) |

### Rozhodnutí: varianta (a′) C# generátor na straně serveru na vyžádání (`D-030`)

- **Rozhodnuto (`D-030`, `decisions/DECISION_LOG.md`):** V první etapě se C# planeta ani `WhatIf.WorldGen` neportují. Jediný generátor zůstává v C# a běží na straně serveru na vyžádání; Rust jádro přebírá hotové sektory s verzí a hashem. Port do Rustu připadá v úvahu až jako celek při změřeném důvodu (`D-030`).
- **Vazba na `D-031` (`WI-022`):** Jádro zůstává v Rustu (`D-032`), hranice „C# generátor → Rust“ z `D-030` tedy platí. Kdyby zůstalo v C#, odpadla by a generátor by běžel v procesu autority; kontrakt sektoru (verze, hash) platí v obou případech.

### Zvážené a zamítnuté varianty (náklady jsou *návrh, nezměřeno*)

- **(a) C# jen jako offline nástroj:** Zamítnuto — `WhatIf.WorldGen` není čistě offline generátor; `AnchorWorld.cs:87` volá `Generator.Run` při stavbě sídla, `SectorAdapter.cs:47` staví `TerrainModel` po sektorech a `AnchorSector.cs:16`, `:36` tvaruje terén pod silnicemi.
- **Hybrid (jen `Planet` + `Surface` v Rustu, `WorldGen` v C#):** Zamítnuto — pro závislosti `Anchors` → `Planet`, `Surface`, `WorldGen`, `Planet.WorldGen` a `Planet.WorldGen` → `Planet`, `Surface`, `WorldGen` by takový řez dal Rustu povrch bez silnic a sídel a vytvořil by dvě implementace D3 terénu.
- **(b) Okamžitý port do Rustu:** Zamítnuto pro první etapu (`D-030`, nejvyšší vstupní náklady *návrh, nezměřeno* — 38 `.cs` / 8 340 řádků produkčních knihoven, nutnost přepisu 6 testovacích sad / 1 871 řádků a zachování odběru DLL v `race_game` ADR-042 bod 6). Zůstává jako podmíněná budoucnost pro celý řetěz při změřeném důvodu.
- **(c) Obousměrné FFI (Rust ↔ C# přes C ABI):** Zamítnuto — vysoká režie marshalingu (`RoadGraph`, `TerrainModel`, `SectorPlanetInput`) a štěpení autority proti MB §1.2.

### Důsledky

- **Determinismus (ADR-015, D1–D3):** Zůstává jediná implementace procedurálního terénu (žádné dvě implementace D3). D3 profil je vázán na konkrétní .NET runtime a platformu (`research/gpt/gpt07.md:677`); stejný profil musí dávat shodné kanonické hashe geometrie a odlišná verze generátoru musí nést rozlišitelnou identitu verze (`research/gpt/gpt07.md:1283-1287`).
- **Architektonické napětí (Final:999):** Samostatný .NET proces generátoru vedle Rustu vytváří napětí s požadavkem „one Rust process“ (`research/gpt/final_for_orchestrator.md:999`), autorita však zůstává v Rustu (`D-031`, `D-032`).
- **Unity a `race_game` (ADR-042 body 6–7):** Nulový zásah — `race_game` dál odebírá `WhatIf.*.dll` (`netstandard2.1`) a UPM balíček beze změny.

## Otevřené (bez rozhodování v tomto ADR)

1. **Kontrakt sektoru:** Formální specifikace přenosu hotového sektoru (verze generátoru, hash, kolizní geometrie, B3 aktivace).
2. **Přesun silniční logiky z Unity:** V `race_game` (`D:/workspace/race_game/engine-unity/NightRacer/Assets/Scripts/Planet/PlanetRoad.cs:207`, `:420`) počítá podloží silnic (`Bake`) a kolize (`MeshCollider`) Unity klient, což odporuje pravidlu, že Unity není autorita (`research/gpt/final_for_orchestrator.md:522-526`).
3. **Podmínka pro otevření portu `(b)`:** Měřený důvod (výkon, provozní nebo deterministické omezení), který by v budoucnu vyvolal port celého C# řetězu do Rustu (`D-030`).

## Zdroje

- `decisions/DECISION_LOG.md` (`D-017`, `D-018`, `D-030`, `D-031`, `RZ-01`) · `decisions/USER_DECISIONS.md:7`, `:9`
- `research/gpt/final_for_orchestrator.md:68`, `:87`, `:522-526`, `:889`, `:999` · `research/gpt/gpt07.md:677`, `:1283-1287`
- `architecture/MASTER_BASELINE.md:27`, `:123-138`, `:230` (MB §3.6, INT-04) · `decisions/ADR/ADR-005-ecs.md`, `decisions/ADR/ADR-015-cross-platform-determinism.md`
- `src/WhatIf.Planet.Anchors/AnchorWorld.cs:87`, `AnchorSector.cs:16`, `:36` · `src/WhatIf.Planet.WorldGen/SectorAdapter.cs:47`, `:50`, `:74-75`
- `D:/workspace/race_game/.planning/race-game/docs/decisions.md` (ADR-042 body 6–7) · `D:/workspace/race_game/engine-unity/NightRacer/Assets/Scripts/Planet/PlanetRoad.cs:207`, `:420`
