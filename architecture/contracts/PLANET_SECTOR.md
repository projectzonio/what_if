# Kontrakt sektoru planety (`PLANET_SECTOR`)

- **Stav:** **Proposed** (`WI-024`, 2026-11-25) — čeká na přijetí uživatelem a výsledek `WI-022` (`D-031`)
- **Podklad:** `D-030`, `D-031` (`decisions/DECISION_LOG.md`), `ADR-016` (část 2 Accepted pro 1. etapu), `ADR-015`, `ADR-002`, `B3` (`architecture/blockers/B3-mutation-activation.md`), `Final:522-526`, `gpt07:68, :324, :335, :677, :988-990, :1264-1287`
- **Nezávislost na jazyku jádra:** Kontrakt nesmí předjímat A/B test `WI-022` (`D-031`); každá část uvádí pravidlo pro **Rust** (hranice procesu dle `D-030`) i **C#** (tentýž proces dle `ADR-016:37`). Měřicí pomůcky `WI-022` nejsou zdrojem kontraktu.

## 1. Inventura dnešního kódu (stav před kontraktem)

| Komponenta | Co dnes nese / dělá (`path:line`) | Co v identitě nebo obsahu chybí |
| --- | --- | --- |
| `AdaptedSector` | `65×65` vrcholů (`Verts=65, Count=4225`): `X, Z, PlanetBase, Contribution, Taper, EdgeDistM` (`double[]`), `Surface` (`byte[]`: `0` ground, `1` koridor, `2` ulice, `3` krajnice), `World` (`Vec3[]`, `BodyFixed` m), `Lx, Ly, Lz` (`float[]` v rámci sektoru) (`src/WhatIf.Planet.WorldGen/SectorAdapter.cs:10-22`) | Nenese `SectorKey`, `GeneratorIdentity`, revizi dat ani silniční/kolizní trojúhelníky. |
| `AnchorSector.Build` & `AnchorWorld` | Čistá funkce `(Seed, QuadSector)` nad `PlanetSurface + Ground.Detail`, `SettlementWorld` (`WorldRules.Synthetic()`, `TerrainSpec`), `StreetPass` a `RoutedLink` (`src/WhatIf.Planet.Anchors/AnchorSector.cs:70-184`, `AnchorWorld.cs:81-87, :105-242`). Nuluje `X, Z`, nastavuje `Taper=1, EdgeDistM=1e9` (`AnchorSector.cs:180`). | Vstupy jsou tvrdé konstanty (`CubeSphere.Radius=6378000`, `SurfaceParams`, `AnchorParams`, `WorldRules.Synthetic()`, `CubeSphere.cs:24`, `PlanetSurface.cs:27-41`, `Settlements.cs:27-45`, `Corridor.cs:66`); do identity vstupuje jen `ulong Seed` (`AnchorWorld.cs:107`). |
| `PlanetStreamer` | Regionální vlákna volají `regionFactory(best.Id)` (`TryRegion`), sektorové vlákno `ISectorContent.Build` pod `SectorLock` (`TrySector`), LRU cache (`src/WhatIf.Planet.Runtime/PlanetStreamer.cs:55-365`). | Žádná kontrola verze generátoru, runtime profilu, `data_revision` ani hashe při příjmu; žádná B3 revize. |
| `SectorHash.Of` | SHA-256 přes `Buffer.BlockCopy` nad `X, Z, PlanetBase, Contribution, Taper, EdgeDistM, World, Lx, Ly, Lz` (`src/WhatIf.Planet.Runtime/SectorHash.cs:8-25`). | **Chybí `Surface` (`byte[]`)**, `SectorKey`, `GeneratorIdentity`, explicitní endianness (závisí na hostitelské paměti) a kolizní/silniční geometrie; hashuje i mrtvá pole (`X, Z, Taper, EdgeDistM`). |
| `PlanetRoad` & `PlanetView` (Unity, jen čtení) | `PlanetRoad.Bake` (`D:/workspace/race_game/engine-unity/NightRacer/Assets/Scripts/Planet/PlanetRoad.cs:207-258`) na klientu spouští `LakeFix` (`:319-340`), mění výšky `AdaptedSector` přes `WorldGenMap.BenchPoints` (`:222-242`), staví `RoadSector` (`Road/Tunnel/Lamp/Bridge/Lake`, `:27-33, :245-299`). `Show/Colliders` (`:401-449`) a `PlanetView.UpdateColliders` (`PlanetView.cs:700-718`) vaří PhysX `MeshCollider`y pro terén i silnice. | **Porušení autority (`Final:522-526`):** podloží silnic (`BenchPoints`), úpravu dna jezer a kolizní trojúhelníky silnic počítá Unity klient místo serveru. |

## 2. Identita sektoru a generátoru

- **`SectorKey`** (`gpt07:68, :323`; `QuadSector.cs:9-23`):
  - `body_id: BodyId` — kanonické ID tělesa (`gpt07:68`, `USER-001`, `návrh`).
  - `sector_id: SectorId = (face: u8, level: u8, row: u32, col: u32)` — pro detailní sektor `level = 15`, buňka `216–306 m` na equal-angle cube-sphere (`QuadSector.cs:11-13`, `wiki/concept/what-if-planet-engine.md:114`; rozměry jsou ze zdrojového kódu/měření `RG-162`).
- **`GeneratorIdentity`** (`gpt07:68, :324-326, :677, :988, :1285-1287`; `ADR-015:19`):
  - `generator_version: String / u32` — explicitní verze C# generátoru (`WhatIf.Planet* + WhatIf.WorldGen`); změna algoritmu musí změnit identitu (`gpt07:1287`, `návrh`).
  - `runtime_profile: String` — deklarovaný profil D3 exekuce `(os, cpu_arch, dotnet_tfm, fp_mode)` nutný pro bitovou reprodukovatelnost plovoucí čáry (`gpt07:677, :988`, `ADR-015:19`, `návrh`).
  - `data_revision: [u8; 32]` — kryptografický otisk statických datových vstupů (`WorldRules`, `SurfaceParams`, `AnchorParams`, `TerrainSpec`, příp. DEM sada; `gpt07:68, :326, :1280`, `OQ-33`, `návrh`).
  - `seed: u64` — `world_seed` planety (`AnchorWorld.cs:107`, `gpt07:68, :325`).
- **Dopad WI-022:** `SectorKey` a `GeneratorIdentity` jsou v obou variantách (`Rust` i `C#`) identické a povinné (`ADR-016:37`).

## 3. Kanonický obsah sektoru (`SectorPayload`, `návrh`)

Souřadné rámce: **`BodyFixed`** = planetně pevný pravotočivý kartézský rámec v metrech (`Vec3.cs:5`, `CubeSphere.cs:19-38`); **`SectorLocal`** = lokální tečný rámec sektoru `(Centre, East, Up, North)` v metrech (`QuadSector.cs:88-95`). Napojení `BodyFixed` na světový/inerciální `FrameId` (`SpatialState`, `Final:432-442`) určuje orientace tělesa a epocha vyhodnocení podle `ADR-002:14, :28-29`.

| Skupina | Pole | Typ | Jednotka | Rámec (`ADR-002` / kód) | Zdroj |
| --- | --- | --- | --- | --- | --- |
| **Kotvy** | `anchor.centre` | `[f64; 3]` | m | `BodyFixed` (`SpatialState` kotva) | `QuadSector.cs:102`, `Final:442`, `ADR-002:14` |
| **Kotvy** | `anchor.up, east, north` | `3 × [f64; 3]` | jednotkový vektor | `BodyFixed` (ortonormální báze) | `QuadSector.cs:95, :101-103`, `CubeSphere.cs:120-125` |
| **Kotvy** | `touching_settlements`, `touching_links` | `u64[]`, `u64[]` | ID | — (seřazeno vzestupně) | `AnchorSector.cs:99, :132`, `návrh` |
| **Povrch** | `heights_m` | `[f64; 4225]` | m nad `CubeSphere.Radius` | `BodyFixed` radiálně (po `LakeFix` + `BenchPoints`) | `AnchorSector.cs:179`, `PlanetRoad.cs:239, :336` |
| **Povrch** | `surface_code` | `[u8; 4225]` | enum (`0..3`) | mřížka `(j, i)` sektoru | `SectorAdapter.cs:18`, `AnchorSector.cs:124, :171` |
| **Povrch** | `surface_kind` | `[u8; 4225]` | enum `Ocean..Lake` | mřížka `(j, i)` sektoru | `PlanetSurface.cs:6`, `návrh` |
| **Povrch** | `water_level_m` | `[f64; 4225]` (nebo řídká mapa) | m nad `R` (`NaN` mimo vodu) | `BodyFixed` radiálně | `PlanetSurface.cs:20`, `PlanetRoad.cs:324-329` |
| **Povrch** | `biome_id`, `forest_density` | `[u8; 4225]`, `[f32; 4225]` | enum, `[0, 1]` | mřížka `(j, i)` sektoru | `PlanetSurface.cs:9-12, :22-23` |
| **Silnice** | `road_parts[]` (`Road=0, Tunnel=1, Bridge=3, Lake=4`) | `Part[]` | — | `SectorLocal` | `PlanetRoad.cs:43, :245-299` |
| **Silnice** | `vertices`, `normals`, `indices` | `[f32; 3][]`, `[f32; 3][]`, `u32[]` | m, jednotkový, index | `SectorLocal` | `PlanetRoad.cs:20, :294-295, :428` |
| **Silnice** | `surface_material` | `u8[]` (`Asphalt/Concrete`) | enum | po části / trojúhelníku | `PlanetRoad.cs:420-422`, `návrh` |
| **Silnice** | `uv0` (jen prezentace) | `[f32; 2][]` | bezrozměrný | — | `PlanetRoad.cs:296`, `Final:522-526` |
| **Sídla** | `settlements[]` (`id, cell, class, dir, height_m, radius_m`) | struktura | m / jednotkový dir | `BodyFixed` | `Settlements.cs:12-16`, `návrh` |
| **Kolize** | `terrain_collision` | odvozeno z `heights_m` | m | `BodyFixed` / `SectorLocal` (dělení quadu pevnou diagonálou) | `PlanetView.cs:184`, `wiki/concept/what-if-planet-engine.md:153` |
| **Kolize** | `road_collision_parts` (`Road/Tunnel/Bridge`) | `vertices + indices + surface_material` | m | `SectorLocal` | `PlanetRoad.cs:418-423`, `návrh` |

- **Výkonové/paměťové meze:** Přenosové rozpočty a velikost zkomprimovaného payloadu jsou **návrh, nezměřeno** (odhad `SectorBytes` v paměti `4225 × (6×8 + 24 + 12)` B z `PlanetStreamer.cs:263` nezahrnuje silnice).
- **Dopad WI-022:**
  - *Rust autorita (`D-030`):* C# generátor serializuje `SectorPayload` přes hranici procesu (IPC/RPC/sdílený buffer); Rust staví vlastní interní kolizní struktury (`ADR-004`) z kanonických polí bez PhysX závislosti.
  - *C# autorita (`D-031`):* Autorita čte neměnný `SectorPayload` v témže procesu bez IPC serializace (`ADR-016:37`); `PlanetRoad.Bake` se stejně přesouvá z Unity do headless serverové knihovny.

## 4. Kanonické kódování a hash (`gpt07:990`, `ADR-015`)

- **Co vstupuje do `sector_hash` (SHA-256, little-endian IEEE-754, `návrh`):**
  1. Hlavička: `SectorKey`, `GeneratorIdentity`, `anchor.{centre, up, east, north}`.
  2. Kanonický povrch: `heights_m`, `surface_code`, `surface_kind`, `water_level_m` (normalizované `-0.0 → +0.0`, `NaN` jen jednotný kanonický vzor pro `NoWater`) v řádkovém pořadí `(j, i)` (`SectorAdapter.cs:21`).
  3. Kolizní silniční geometrie (`Road, Tunnel, Bridge`): seřazené dle druhu části a kanonického klíče zdroje (`settlement_id` / `link_key`, `PlanetRoad.cs:74-79, :180-199`), bez deduplikační náhodnosti vláken.
  4. Metadata `settlements[]` seřazená podle `Settlement.Id` (`AnchorSet.cs:70`).
- **Co do `sector_hash` NEVSTUPUJE:** `uv0`, barvy vody (`WaterCol`, `PlanetRoad.cs:302`), část `Lamp` (`:43`), vegetace/scatter/tráva (`PlanetView.cs:54-56`), backend-interní kolizní stromy (`PhysX` cooking, `Rapier` BVH — `gpt07:92`), časová razítka cache a mrtvá pole (`X, Z, Taper, EdgeDistM`, `AnchorSector.cs:180`).
- **Otevřená otázka pro uživatele (`gpt07:990` přes `ADR-015` / `OQ-32`):**
  - *Varianta A — Bitová shoda (D3 pod `runtime_profile`):* SHA-256 nad přesnými IEEE-754 bajty (`SectorHash.cs:7`, `gpt07:675-677, :1285`). *Náklad:* rychlý hash, nulová nejednoznačnost, ale vyžaduje fixovat `runtime_profile` a zvedat verzi při změně .NET/OS/CPU (`ADR-015:39`, `gpt07:1423-1437`).
  - *Varianta B — Geometrická ekvivalence v toleranci:* hash po kvantizaci (např. mřížka `2^-10 m`, `wiki/concept/what-if-planet-engine.md:154`) nebo geometrické porovnání (`gpt07:990`). *Náklad:* dražší kanonizace, dovoluje různé CPU/runtime, **riziko** rozdílného zaokrouhlení na hranicích (`SectorId.At`, voda/silnice) a kolizních skoků (`V2`, `V4`).
  - *Doporučení pro uživatele:* Zvolit **Variantu A (bitová shoda pod `runtime_profile`)** pro bázové sektory a cache (`D-030`, `gpt07:1285`), s tolerancí až na úrovni fyzikální D2 validace (`ADR-015:18`).

## 5. Životní cyklus, chyby a hranice procesu

```text
Requested ──▶ Generated ──▶ Verified (Identity + SHA-256) ──▶ Prepared (kolize) ──▶ Active (bariéra kroku) ──▶ Released
                 │               │                                 │
                 ▼ (timeout)     ▼ (VersionMismatch / HashMismatch) ▼ (fail-closed)
               Failed          Rejected                          Unavailable
```

1. **Vyžádání a dodání:** Autorita požádá o `(SectorKey, expected_generator_identity)` pod monotónním `WallClock` lease (`ADR-001:5`, `ADR-002:5`).
2. **Ověření:** Před použitím autorita ověří shodu `GeneratorIdentity` (`generator_version`, `runtime_profile`, `data_revision`, `seed`) a přepočítá `sector_hash`.
3. **Příprava a aktivace:** Physics postaví interní kolizi (`Prepared`) a nainstaluje ji atomicky na hranici kroku solveru (`B3:36`, `gpt05:712`). Uvolnění probíhá po vyřazení z LRU (`PlanetStreamer.cs:277-300`), pokud v sektoru neleží aktivní fyzikální ostrov.
4. **Chybové stavy (vždy `fail-closed`, `MB §3.12`):**
   - *Neshoda verze/profilu:* Okamžité `Rejected(VersionMismatch)`, sektor se neaktivuje (`gpt07:1287`).
   - *Poškozený sektor (`HashMismatch`, NaN, zkrácený buffer):* Zahození dat, omezený retry; do opravy je sektor `Unavailable` a dotčené fyzikální kroky čekají (`B3:29, :37`). Far vrstva slouží jen k vykreslení, nikdy ke kolizím (`PlanetStreamer.cs:52`).
   - *Timeout generátoru:* Timeout sám neznamená selhání ani úspěch (`B2:24`, `B4:54`); autorita provede idempotentní retry podle `(SectorKey, GeneratorIdentity)` a drží `fail-closed` (`B3:29`).
- **Dopad WI-022:**
  - *Rust autorita:* Plné IPC/RPC doručení, deserializace a povinná verifikace hashe na hranici procesu (`D-030`).
  - *C# autorita:* Žádná IPC deserializace při předání v paměti; kontrola `GeneratorIdentity`, `sector_hash` (pro disk/síťovou cache a replay) a bariéra `Prepared -> Active` zůstávají povinné (`ADR-016:37`).

## 6. Vztah k mutacím B3 a rozpory ve zdrojích

- **Bázový sektor × vrstva mutací (`návrh` nad `B3` a `gpt05`):** Procedurální sektor `(SectorKey, GeneratorIdentity, base_sector_hash)` je neměnný (`D-030`, `gpt07:68, :662`). `B3:13-18` a `gpt05:574-724` definují mutace terénu/staveb přes `MutationCommitted` (`effective_instant = T > W`, `RegionStamp`, `structure_revision`), `RevisionVector` a `ProjectionStatus` (`Pending -> Prepared -> Active`, `built_from`), ale výslovně nezmiňují procedurální `AdaptedSector` — model „neměnný bázový sektor + regionální/větvová vrstva mutací s vlastní revizí“ je proto **návrh** spojující `D-030` a `B3`.
- **Aktivace na hranici `T` (`B3:27-29, :36`):** Pro `t < T` platí starý pohled (báze nebo předchozí revize projekce), od `t = T` nová kolizní projekce sektoru; chybějící validní projekce od `T` zastaví dotčený krok (`W < T`). Mutace jednoho regionu nesmí zpětně měnit `base_sector_hash` jiného větvení.
- **Rozpory v `research/gpt` (ponechány k evidenci):**
  - `R4` (`MB §8:263`): `WorldRevision` v rozsahu světa/větve (`gpt04:992-1030`, `gpt05:744-758`) vs odmítnutí globálního skaláru ve prospěch `RevisionVector` (`Final:494-505`, `gpt05:630-702`) → kontrakt používá `RevisionVector` (`B3:22`).
  - Bitová shoda D3 (`gpt07:675-677, :1285`) vs geometrická tolerance (`gpt07:990`) → čeká na uživatele (`ADR-015` / `OQ-32`).
  - „One Rust process“ (`Final:68, :999`) vs samostatný C# generátor (`D-030`) → dočasné řešení 1. etapy (`ADR-016:49`), rozhodne `WI-022` (`D-031`).

## 7. Co dostane Unity (`Final:522-526`)

Unity je čistě prezentační klient (`Final:522-526`, `ADR-016:13`): dostává replikovaný vizuální obsah sektoru (`Lx, Ly, Lz`, `biome_id`, `forest_density`, renderovací části `RoadSector` vč. `uv0`, `Lamp`, `Lake`) spolu s `WorldInstant`, `FrameId`, `anchor`, `RevisionVector` a stavem aktivní serverové kolize (`B3:18, :45`, `gpt05:744-758`). Klientské `MeshCollider`y smí Unity stavět jen pro místní predikci/vizuální raycasty, nikdy jako autoritu; při `Rebase` plovoucího počátku i při B3 mutaci musí smířit predikci se serverovým snapshotem (`Final:530`, `B3:45`). Výpočet `PlanetRoad.Bake` se z Unity odstraní.

## 8. Testovací plán

| Test | Scénář | Očekávaný výsledek (brána) | Zdroj |
| --- | --- | --- | --- |
| **T1 Determinismus (2× hash)** | Vygenerovat tentýž sektor ve dvou procesech, v opačném pořadí a na jiném vlákně se stejným `GeneratorIdentity` | Identický `sector_hash` (0 rozdílných bitů) | `gpt07:1274-1285`, `AnchorRun.cs:140`, `V5` |
| **T2 Změna verze** | Změnit `generator_version`, `runtime_profile` nebo `data_revision`; podsunout nesouhlasný sektor | Jiný `GeneratorIdentity`; autorita sektor odmítne (`VersionMismatch`), `fail-closed` | `gpt07:1281, :1287` |
| **T3 Poškozený bajt** | Převrátit 1 bit v `heights_m` nebo kolizním `road_indices` při přenosu | `HashMismatch`, buffer zahozen, kolize neaktivována | `B3:29, :37`, `návrh` |
| **T4 Sektor s B3 mutací** | Aplikovat terénní/mostní mutaci s `effective_instant = T` | `base_sector_hash` beze změny; `t < T` starý collider, `t >= T` nový collider (nebo čekání při výpadku) | `B3:28, :87`, `V4` |
| **T5 Hranice dvou sektorů** | Sousední sektory přes hranu/roh krychle a se silnicí přes hranici | `0 mm` rozdíl sdílených okrajových vrcholů; trojúhelníky silnice jednoznačně v jediném sektoru | `QuadSector.cs:29-30`, `PlanetRoad.cs:288` |

## 9. Navazující implementační tickety a otázky pro uživatele

| Navrhovaný ticket | Velikost | Vlastněné cesty (návrh) | Závislosti | Cíl |
| --- | --- | --- | --- | --- |
| **Headless podloží a kolize silnic (`PlanetRoad` → `WhatIf.Planet`)** | L | `src/WhatIf.Planet.Anchors/`, `src/WhatIf.Planet.WorldGen/`, `tests/` | `WI-024` | Přesunout `LakeFix`, `BenchPoints` a tvorbu silničních kolizí z `PlanetRoad.cs` do headless C# knihovny. |
| **Kanonický `SectorPayload` & `SectorHash` v2** | M | `src/WhatIf.Planet.Runtime/`, `tests/WhatIf.Planet.Runtime.Tests/` | předchozí ticket | Doplnit `SectorKey`, `GeneratorIdentity`, `Surface`, kolizní části a canonical LE hash (`T1–T3, T5`). |
| **Serverový generátor na vyžádání a příjem autoritou** | L | `src/WhatIf.Planet.Server/` (nové) nebo `rust/crates/` | `WI-022`, předchozí ticket | Implementovat větev dle výsledku `WI-022` (IPC pro Rust nebo in-process pro C#) s timeoutem a verifikací. |
| **Napojení vrstvy mutací B3 na sektory** | M | `rust/crates/` / `src/WhatIf.Planet.Runtime/` | `B3`, předchozí ticket | Vrstva `RevisionVector` nad `base_sector_hash`, atomická aktivace v `T` (`T4`, `V4`). |
| **Unity prezentační odběratel sektorů** | M | `D:/workspace/race_game/engine-unity/.../PlanetRoad.cs`, `PlanetView.cs` | 1. a 3. ticket | Odstranit `PlanetRoad.Bake` z klienta, přijímat hotová/replikovaná data ze serveru (`V8`). |

- **Otázky pro uživatele (nerozhodováno zde):**
  1. `gpt07:990` / `ADR-015` / `OQ-32`: Vyžadovat pro bázové sektory **bitovou shodu** pod `runtime_profile`, nebo **geometrickou ekvivalenci v toleranci**? *Doporučení:* bitová shoda pro bázový sektor a cache (`Varianta A`), tolerance pro D2 fyziku.
  2. `OQ-33` + `USER-001`: Schválení případných externích datových/DEM revizí a sady těles (`BodyId`) pro `data_revision`. *Doporučení:* začít procedurální bází (`D-030`) a `BodyId` evidovat v identitě od prvního kontraktu (`UD:99`).
  3. Přijetí `PLANET_SECTOR` a navazujících změn v `ADR-015` / `ADR-016` po skončení `WI-022`.
