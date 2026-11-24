# ADR-016: Jazyk autoritativního jádra a osud C# planetárního enginu / WorldGen

- **Stav:** **Část 1 (jazyk jádra = Rust): Accepted** (`decisions/USER_DECISIONS.md:9`, D-018) · **Část 2 (osud C# kódu `src/WhatIf.Planet*`, `src/WhatIf.WorldGen`): Proposed** — čeká na uživatele · `DECISION_LOG` (`decisions/DECISION_LOG.md`): D-018 (platí), D-017 (nahrazeno), RZ-01
- **Datum:** 2026-11-24 (WI-012)
- **PE:** PE-007, PE-009, PE-010 (`decisions/PE_REGISTER.md`), ADR-005, ADR-015
- **Rozpory:** RZ-01 (`decisions/DECISION_LOG.md:66`, C++ vs Rust — vyřešeno D-018); INT-04 determinismus po doménách (`architecture/MASTER_BASELINE.md:230`)
- **Validace:** V5 Determinismus a obnova, V8 Klient (MB §9); C ABI `WorldInstant` interop (WI-011)
- **Podklad:** `research/gpt/final_for_orchestrator.md:68`, MB §3.6, §6 (INT-04), `D:/workspace/race_game/.planning/race-game/docs/decisions.md` (ADR-042 body 6–7)

## Část 1 — Jazyk autoritativního jádra (Accepted)

1. **Autoritativní simulační runtime je v Rustu** (`decisions/USER_DECISIONS.md:9`, D-018; shoda s `research/gpt/final_for_orchestrator.md:68`). Původní úvaha o C++ (D-017, `decisions/USER_DECISIONS.md:7`) je nahrazena D-018 (`decisions/DECISION_LOG.md:47-48`, RZ-01).
2. **Unity zůstává jen prezentační klient**, nikdy autorita (`research/gpt/final_for_orchestrator.md:87`, `:521-522`, `:889`). Napojení Unity Mono na Rust jádro probíhá přes `cdylib` C ABI + P/Invoke (`decisions/USER_DECISIONS.md:9`), ověřeno pro `WorldInstant` (`i128` přes `i64 hi, u64 lo`, WI-011).
3. **ECS je interní implementační strategie uvnitř Rustu**, nikoli vnější kontrakt identity ani perzistence (ADR-005:19-21, `:38`).

## Část 2 — Osud existujícího C# kódu (Proposed)

### Změřený rozsah C# kódu (`git ls-files`, 2026-11-24)

Všechny produkční knihovny jsou `netstandard2.1` bez NuGet balíčků a bez Unity referencí (vlastní `SplitMix64`):

| Skupina | Projekty | `.cs` soubory | Řádky `.cs` | Poznámka |
|---|---|---:|---:|---|
| Knihovny `src/WhatIf.Planet*` | 6 (`Planet`, `Surface`, `WorldGen`, `FarLayer`, `Anchors`, `Runtime`) | 27 | 3 857 | jádro planety `WhatIf.Planet` = 838, `Surface` = 642 |
| Experimenty `src/WhatIf.Planet*.Experiment` | 5 konzolových aplikací | 28 | 4 346 | výzkumné/ověřovací běžce, nejsou runtime |
| Knihovna `src/WhatIf.WorldGen` | 1 (`WhatIf.WorldGen`) | 11 | 4 483 | generátor silnic, terénu, `VerticalCurves`, export v1 |
| Testy `tests/WhatIf.{Planet*,WorldGen}.Tests` | 6 testovacích sad | 7 | 1 871 | Planet = 1 136 (6 sad), WorldGen = 735 (1 sada) |
| **Celkem** | **18 projektů (91 sledovaných souborů)** | **73** | **14 557** | produkční knihovny celkem: **38 `.cs`, 8 340 řádků** |

### Porovnání variant (náklady jsou *návrh, nezměřeno*)

#### Varianta (a): C# zůstane jako offline nástroj / generátor dat
- **Kontrakty MB:** `WhatIf.WorldGen` generuje dataset v1; Rust jádro čte výstup jako neměnná data/snapshot. Živé dotazy terénu a kotev v autoritativní fyzice/mutacích (B3, B4) ale vyžadují buď předgenerované dlaždice, nebo vlastní dotazovací vrstvu v Rustu.
- **Determinismus (D1–D3, ADR-015):** Oba světy používají `SplitMix64`, ale navrhované D3 pro procedurální terén (ADR-015:18) napříč .NET a Rustem není zaručeno bez sdílených testovacích vektorů (`tan`/`atan` v `QuadSector.cs`, `double` zaokrouhlení).
- **Testy:** Stávajících 6 C# testovacích sad (1 871 řádků) zůstává platných; přibudou cross-language kontraktní testy datového formátu.
- **Náklady:** Nejnižší vstupní náklady (*návrh, nezměřeno*, 0 řádků přepisu); trvalá údržba dvou toolchainů (.NET + Rust).
- **Co se zablokuje:** Přímé volání `PlanetSurface`/`SectorBuild` z Rust regionální smyčky při dynamické mutaci terénu (B3) bez duplikace nebo předpečení.
- **Unity a `race_game` (ADR-042 body 6–7):** Nulový zásah — `race_game` dál odebírá `WhatIf.*.dll` (`netstandard2.1`) a UPM `com.whatif.planet` připnuté na tag.

#### Varianta (b): Port do Rustu
- **Kontrakty MB:** Jednotný autoritativní runtime v Rustu (MB §1.2, §3.6); přímá vazba na `WorldInstant`, `SpatialState`, `EntityId`, B3 bariéry připravenosti a B4 přechody bez FFI.
- **Determinismus (D1–D3, ADR-015):** Jeden kompilátor a runtime profil pro D2/D3 (ADR-015:19, `:38`), žádný rozptyl mezi .NET JIT a Rustem; nutné přenést golden hashe `WhatIf.WorldGen.Tests` (`D221EBA2351460E0` aj.).
- **Testy:** Přepis 6 testovacích sad (1 871 řádků) do `cargo test` + C ABI P/Invoke interop testy (vzor WI-011).
- **Náklady:** Nejvyšší jednorázové náklady (*návrh, nezměřeno*) — port až 38 `.cs` / 8 340 řádků produkčních knihoven (`WhatIf.WorldGen` samotný má 4 483 řádků). Experimenty (4 346 řádků) se neportují.
- **Co se zablokuje:** Dokud port neskončí, nelze v Rustu spouštět planetární terén/silnice; prosté smazání C# knihoven by rozbilo odběr DLL v `race_game` (ADR-042 bod 6).
- **Unity a `race_game` (ADR-042 body 6–7):** Vyžaduje Rust `cdylib` + tenký C# P/Invoke wrapper se zachovaným API, aby `race_game` (DLL + jízdní jádro `WhatIf.Vehicle*`) a Unity balíček `com.whatif.planet` nepřestaly fungovat.

#### Varianta (c): C# běží vedle Rustu přes C ABI (obousměrné FFI)
- **Kontrakty MB:** Rust volá C# (.NET host / NativeAOT) pro planetu/WorldGen a zároveň vystavuje C ABI pro Unity. Složitý marshaling (`RoadGraph`, `TerrainModel`, `SectorPlanetInput`) komplikuje B3 aktivaci kolizní geometrie a štěpí autoritu proti MB §1.2.
- **Determinismus (D1–D3, ADR-015):** Nejvyšší riziko pro D3 (dva runtime profily, dvě `libm` / JIT FP implementace), nutná duální V5 validace.
- **Testy:** C# testy (1 871 řádků) zůstávají + nové FFI/ABI testy na obou stranách hranice (vzor WI-011).
- **Náklady:** Střední vstupní náklady (*návrh, nezměřeno*) na návrh C ABI pro bohaté struktury, vysoká dlouhodobá režie údržby obousměrného FFI.
- **Co se zablokuje:** Čistě jednoprocesová Stage 1 v Rustu bez .NET runtime závislosti (WI-011).
- **Unity a `race_game` (ADR-042 body 6–7):** `race_game` odebírá C# DLL beze změny; Unity klient ve `what_if` kombinuje Rust `cdylib` (WI-011) a C# DLL.

## Doporučení (Proposed)

1. **V Stage 1 zvolit variantu (a) pro `WhatIf.WorldGen` (4 483 řádků) a experimenty (4 346 řádků)** — zůstávají v C# jako generátor datasetů/nástroj; `race_game` (ADR-042 body 6–7) tím neutrpí žádný breaking change.
2. **Pro autoritativní dotazy povrchu a geometrie planety cíleně portovat do Rustu (varianta (b) v malém rozsahu)** nejmenší nutné jádro: `WhatIf.Planet` (838 řádků) a `WhatIf.Planet.Surface` (642 řádků), případně podle potřeby B3 `FarLayer` (479 řádků), s přenosem golden-hash testovacích vektorů z C#.
3. **Variantu (c) (Rust → C# FFI) zamítnout**, aby Stage 1 Rust runtime zůstal bez závislosti na .NET hostu.

## Rozhodnutí pro uživatele

- **OQ-WI012:** Kterou variantu pro `src/WhatIf.Planet*` a `src/WhatIf.WorldGen` schvalujete: **(a)** C# jako generátor/nástroj, **(b)** plný port do Rustu, **(c)** C# vedle Rustu přes C ABI, nebo **doporučený hybrid (a) pro `WorldGen` + cílený port (b) pro autoritativní `Planet`/`Surface` jádro**?

## Zdroje

- `decisions/USER_DECISIONS.md:7`, `:9` · `decisions/DECISION_LOG.md:47-48`, `:66` (D-017, D-018, RZ-01)
- `research/gpt/final_for_orchestrator.md:68`, `:87`, `:521-522`, `:889`
- `architecture/MASTER_BASELINE.md:27`, `:123-138`, `:230` (MB §3.6, INT-04)
- `decisions/ADR/ADR-005-ecs.md`, `decisions/ADR/ADR-015-cross-platform-determinism.md`
- `D:/workspace/race_game/.planning/race-game/docs/decisions.md` (ADR-042 body 6–7)
- `.planning/what-if/tasks/WI-011.md`, `agent_pool/shared/briefs/WI-011.md`
