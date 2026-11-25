# Kontrakt sektoru planety (`PLANET_SECTOR`)

- **Stav:** **Proposed** (`WI-024`, 2026-11-25) — čeká na přijetí uživatelem a výsledek `WI-022` (`D-031`)
- **Podklad:** `D-030`, `D-031` (`decisions/DECISION_LOG.md`), `ADR-016` (část 2 Accepted pro 1. etapu), `ADR-015`, `ADR-002`, `B3` (`architecture/blockers/B3-mutation-activation.md`), `Final:522-526`, `gpt07:68, :324, :335, :677, :988-990, :1264-1287`
- **Nezávislost na jazyku jádra:** Kontrakt nesmí předjímat A/B test `WI-022` (`D-031`); každá část uvádí pravidlo pro **Rust** (hranice procesu dle `D-030`) i **C#** (tentýž proces dle `ADR-016:37`). Měřicí pomůcky `WI-022` nejsou zdrojem kontraktu.

## 1. Inventura dnešního kódu (stav před kontraktem)

| Komponenta (repo) | Co dnes nese / dělá (`path:line`) | Co v identitě nebo obsahu chybí |
| --- | --- | --- |
| `AdaptedSector` (`what_if`, shodné v `race_game`) | `65×65` vrcholů (`Verts=65, Count=4225`): `X, Z, PlanetBase, Contribution, Taper, EdgeDistM` (`double[]`), `Surface` (`byte[]`: `0` ground, `1` koridor, `2` ulice, `3` krajnice), `World` (`Vec3[]`, `BodyFixed` m), `Lx, Ly, Lz` (`float[]`) (`src/WhatIf.Planet.WorldGen/SectorAdapter.cs:10-22`) | Nenese `SectorKey`, `GeneratorIdentity`, revizi dat ani silniční/kolizní trojúhelníky. |
| `AnchorSector.Build` & `AnchorWorld` (`what_if`) | Čistá funkce `(Seed, QuadSector)` nad `PlanetSurface + Ground.Detail`, `SettlementWorld` (`WorldRules.Synthetic()`), `StreetPass` a `RoutedLink` (`src/WhatIf.Planet.Anchors/AnchorSector.cs:70-184`, `AnchorWorld.cs:81-87, :105-242`). Nuluje `X, Z`, nastavuje `Taper=1, EdgeDistM=1e9` (`AnchorSector.cs:180`). | Tvrdé konstanty (`CubeSphere.Radius=6378000`, `SurfaceParams`, `AnchorParams`, `CubeSphere.cs:24`); do identity vstupuje jen `ulong Seed` (`AnchorWorld.cs:107`). Spadlé sídlo / `rl == null` se tiše přeskočí (`AnchorWorld.cs:89`, `AnchorSector.cs:103, :134`). |
| `PlanetStreamer` (`what_if`, shodné v `race_game`) | Regionální vlákna volají `regionFactory(best.Id)`, sektorové vlákno `ISectorContent.Build` pod `SectorLock`, LRU cache (`src/WhatIf.Planet.Runtime/PlanetStreamer.cs:55-365`). | Žádná kontrola verze generátoru, `runtime_profile`, `data_revision` ani hashe při příjmu; žádná B3 revize. |
| `SectorHash.Of` (`what_if`, shodné v `race_game`) | SHA-256 přes `Buffer.BlockCopy` nad `X, Z, PlanetBase, Contribution, Taper, EdgeDistM, World, Lx, Ly, Lz` (`src/WhatIf.Planet.Runtime/SectorHash.cs:8-25`). | **Chybí `Surface` (`byte[]`)**, `SectorKey`, `GeneratorIdentity`, explicitní endianness a silniční/kolizní geometrie; hashuje mrtvá pole (`X, Z, Taper, EdgeDistM`). |
| **Dvě kopie generátoru** (`what_if` vs `race_game`) | `what_if/src` = snímek `2b1b6c4` (2026-11-16, + `PlanetPhenology` `8d075d9`); `race_game/src` (`58c910a0`) je novější. Liší se `WhatIf.Planet.Surface/PlanetSurface.cs` (+ `PlanetSurfaceV2.cs`, `Planet2Spawns.cs`, `PlanetNavigation.cs`), `WhatIf.Planet.Anchors/{AnchorSector,AnchorWorld,Corridor}.cs` a `WhatIf.WorldGen`/`NightRacer.WorldGen/{Export,Generator,GeneratorTerrain,Validators}.cs`. 4 hlavní rozdíly v `race_game`: (1) `PlanetTerrainProfile` V1/V2 (`Surface/PlanetSurface.cs:8`, `AnchorWorld.cs:119-126`), (2) RG-192 `LakeBankWeight` (`AnchorSector.cs:73, :102`), (3) RG-206 mosty bez náspu (`AnchorSector.cs:160-187`, `Corridor.cs:29-38`), (4) `SettlementWorld.Roads/Spec` (`AnchorWorld.cs:79, :104`, čte `PlanetRoad.cs:95, :183`). | **Důsledek:** stejný `SectorKey` + `seed` dnes dává v obou repozitářích jiný terén a `PlanetRoad` se proti `what_if` nepřeloží. |
| `WorldGenMap` (`race_game`, 5 souborů, 3 120 ř.) | `partial class WorldGenMap`: `PlanetRoadMap.cs` (704 ř.), `WorldGenSectorSource.cs` (1 545 ř., `:21`), `WorldGenTerrain.cs` (417 ř., `:18`), `WorldGenTunnel.cs` (294 ř., `:12`), `WorldGenBridge.cs` (160 ř., `:12`). Dělá `BuildSector` (`WorldGenSectorSource.cs:351`) a `BenchPoints` (`PlanetRoadMap.cs:541`) s dosahem `MaxCellEdge` (`PlanetRoadMap.cs:517`) ze vstupů `SettlementWorld.Roads/Spec` a `RoutedLink` (`PlanetRoad.cs:105-143`). | Závislost na `UnityEngine` (`WorldGenSectorSource.cs:8`, `PlanetRoadMap.cs:3`, `WorldGenTerrain.cs:5`, `WorldGenTunnel.cs:3`, `WorldGenBridge.cs:4`); nelze spustit v headless serverovém generátoru. |
| `PlanetRoad`, `SectorMesh`, `PlanetView` (`race_game`, jen čtení) | `PlanetRoad.Bake` (`PlanetRoad.cs:207-258`) spouští `LakeFix` (`:319-340`), mění `AdaptedSector` přes `BenchPoints` (`:220-242`), staví `RoadSector` (`Road/Tunnel/Lamp/Bridge/Lake`, `:43, :245-299`). `Show/Colliders` (`:401-449`) a `PlanetView.UpdateColliders` (`PlanetView.cs:700-718`) vaří PhysX `MeshCollider`y. Terén trianguluje `SectorMesh.cs:32-40` pevně `(a,c,b),(b,c,d)`. `MapFails` tiše přeskočí mapu (`PlanetRoad.cs:96, :167`). | **Porušení autority (`Final:522-526`):** `LakeFix`, podloží `BenchPoints`, silniční kolize a `reachM` počítá klient místo serveru; `reachM` (`:220`) bere vlastní mřížku sektoru a může se lišit přes šev. |

## 2. Identita sektoru a generátoru

- **`SectorKey`** (`gpt07:68, :323`; `QuadSector.cs:9-23`):
  - `body_id: u64` — kanonické ID tělesa (`gpt07:68`, `USER-001`, `návrh`).
  - `sector_id: SectorId = (face: u8, level: u8, row: u32, col: u32)` — pro detailní sektor `level = 15`, buňka `216–306 m` na equal-angle cube-sphere (`QuadSector.cs:11-13`, `wiki/concept/what-if-planet-engine.md:114`; rozměry z měření `RG-162`).
- **`GeneratorIdentity`** (`gpt07:68, :324-326, :677, :988, :1285-1287`; `ADR-015:19`):
  - `generator_version: [u8; 32]` — SHA-256 deterministického sestavení sjednocených knihoven (`WhatIf.Planet`, `WhatIf.Planet.Surface`, `WhatIf.Planet.Anchors`, `WhatIf.Planet.WorldGen`, `WhatIf.WorldGen` + přesunutý headless `WorldGenMap`); každá změna algoritmu mění identitu (`gpt07:1287`, `návrh`).
  - `runtime_profile: String` — délkově prefixovaný (`u32 LE` + UTF-8) profil D3 exekuce `"<os>-<arch>/<dotnet_tfm>/<fp_mode>"` (`gpt07:677, :988`, `ADR-015:19`, `návrh`).
  - `terrain_profile: u8` — výběr profilu generování (`1 = V1, 2 = V2`; `D:/workspace/race_game/src/WhatIf.Planet.Surface/PlanetSurface.cs:8`, `AnchorWorld.cs:119-126`).
  - `data_revision: [u8; 32]` — SHA-256 statických datových vstupů (`WorldRules` vč. `world-rules-global-v2.json` z `race_game/AnchorWorld.cs:144-154`, `SurfaceParams`, `AnchorParams`, `TerrainSpec`, konstanta `reachM` pro těleso/level, příp. DEM sada; `gpt07:68, :326, :1280`, `OQ-33`, `návrh`).
  - `seed: u64` — `world_seed` planety (`AnchorWorld.cs:107`, `gpt07:68, :325`).
- **Dopad WI-022:** `SectorKey` a `GeneratorIdentity` jsou v obou variantách (`Rust` i `C#`) identické a povinné (`ADR-016:37`).

## 3. Kanonický obsah sektoru (`SectorPayload`, `návrh`)

Rámce: **`BodyFixed`** = planetně pevný pravotočivý kartézský rámec v metrech (`Vec3.cs:5`, `CubeSphere.cs:19-38`); **`SectorLocal`** = lokální tečný rámec sektoru `(Centre, East, Up, North)` v metrech (`QuadSector.cs:88-95`). Napojení `BodyFixed` na `FrameId` určuje epocha a orientace tělesa dle `ADR-002:14, :28-29`.
**Kanonický tvar terénu:** primární geometrií je `vertices_world: [f64; 3] × 4225` v `BodyFixed` (`AdaptedSector.World` po `LakeFix` + `BenchPoints`, `návrh`), protože směr vrcholu používá `Math.Tan` (`QuadSector.cs:37`) a jiný jazyk ho bitově nezopakuje; sdílený vrchol na hraně/rohu krychle má v obou sektorech stejné bity (`QuadSector.cs:27-33`). Cena `24 B` na vrchol (`3 × f64`) je výpočet z typu, ne měření. Odvozené hodnoty: `heights_m[n] = |vertices_world[n]| - R` (`R = 6378000.0`, `CubeSphere.cs:24`, `PlanetView.cs:182`, počítá autorita/generátor) a `lx_ly_lz[n] = (float)Dot(vertices_world[n] - anchor.centre, anchor.{east, up, north})` (`QuadSector.cs:130`, `PlanetRoad.cs:241`, počítá generátor/klient).
**Triangulace terénu (přesně):** `(a, c, b)`, `(b, c, d)`, kde `a = j·65 + i`, `b = a + 1`, `c = a + 65`, `d = c + 1` (`D:/workspace/race_game/engine-unity/NightRacer/Assets/Scripts/Planet/SectorMesh.cs:32-40`, `PlanetView.cs:184`, `PlanetRoad.cs:356-358`). *(Rozpor: `wiki/concept/what-if-planet-engine.md:153` doporučuje kratší diagonálu, kód kreslí pevně `b–c`.)*

| Skupina | Pole | Typ | Jednotka / rámec | Zdroj |
| --- | --- | --- | --- | --- |
| **Kotvy** | `anchor.centre` | `[f64; 3]` | m, `BodyFixed` | `QuadSector.cs:102`, `Final:442`, `ADR-002:14` |
| **Kotvy** | `anchor.up, anchor.east, anchor.north` | `3 × [f64; 3]` | jednotkový vektor, `BodyFixed` | `QuadSector.cs:95, :101-103`, `CubeSphere.cs:120-125` |
| **Kotvy** | `touching_settlements`, `touching_links` | `u64[]`, `u64[]` | ID | `AnchorSector.cs:99, :132`, `návrh` |
| **Povrch** | `vertices_world` | `[f64; 3] × 4225` | m, `BodyFixed` (po `LakeFix` + `BenchPoints`) | `SectorAdapter.cs:19`, `PlanetRoad.cs:240, :309`, `návrh` |
| **Povrch** | `heights_m` (odvozené z `vertices_world`) | `[f64; 4225]` | m nad `R`, `BodyFixed` radiálně | `PlanetView.cs:182`, `AnchorSector.cs:179`, `návrh` |
| **Povrch** | `lx_ly_lz` (odvozené z `vertices_world`) | `3 × [f32; 4225]` | m, `SectorLocal` | `QuadSector.cs:130`, `PlanetRoad.cs:241` |
| **Povrch** | `surface_code` | `[u8; 4225]` | enum `0..3`, mřížka `(j, i)` | `SectorAdapter.cs:18`, `AnchorSector.cs:124, :171` |
| **Povrch** | `surface_kind` | `[u8; 4225]` | enum `0..4` (`Ocean..Lake`), `(j, i)` | `PlanetSurface.cs:6`, `návrh` |
| **Povrch** | `water_level_m` | `[f64; 4225]` | m nad `R` (`NaN` = `NoWater`), `BodyFixed` | `PlanetSurface.cs:20-22`, `PlanetRoad.cs:324-329` |
| **Povrch** | `biome_id`, `forest_density` | `[u8; 4225]`, `[f32; 4225]` | enum `0..8`, `[0, 1]`, `(j, i)` | `PlanetSurface.cs:11-14, :24-25` |
| **Silnice** | `road_parts[]` (`Road=0, Tunnel=1, Lamp=2, Bridge=3, Lake=4`) | `Part[]` | —, `SectorLocal` (`Lamp/Lake` jen prezentace) | `PlanetRoad.cs:28-33, :43, :245-299` |
| **Silnice** | `road_vertices`, `road_normals`, `road_indices` | `[f32; 3][]`, `[f32; 3][]`, `u32[]` | m, jednotkový, index, `SectorLocal` | `PlanetRoad.cs:20, :294-295, :428` |
| **Silnice** | `surface_material` | `u8[]` (`0=Asphalt, 1=Concrete`) | enum (po části `0,1,3` / trojúhelníku) | `PlanetRoad.cs:420-422`, `návrh` |
| **Silnice** | `uv0`, `water_color` (jen prezentace) | `[f32; 2][]`, `[u8; 4][]` | bezrozměrný, RGBA (`Lake`) | `PlanetRoad.cs:296, :302, :377`, `Final:522-526` |
| **Sídla** | `settlements[]` (`id, cell, class, dir, height_m, radius_m`) | struktura | ID, `RegionId`, `u8`, `BodyFixed`, m | `Settlements.cs:12-16`, `návrh` |
| **Selhání** | `failed_sources[]` (`kind, id, reason`) | struktura | enum `u8`, `u64`, UTF-8 `String` | `AnchorWorld.cs:89`, `PlanetRoad.cs:96, :167`, `návrh` |
| **Kolize** | `terrain_collision`, `road_collision_parts` | odvozeno | m, `BodyFixed` / `SectorLocal` (`0,1,3`) | `SectorMesh.cs:32-40`, `PlanetRoad.cs:418-423`, `návrh` |

- **Výkonové/paměťové meze:** Přenosové rozpočty a velikost zkomprimovaného payloadu jsou **návrh, nezměřeno** (`SectorBytes` z `PlanetStreamer.cs:263` nezahrnuje silnice).
- **Dopad WI-022:** *Rust autorita (`D-030`):* C# generátor serializuje `SectorPayload` přes hranici procesu; Rust staví interní kolize (`ADR-004`) z `vertices_world` + `road_collision_parts` bez PhysX. *C# autorita (`D-031`):* čte neměnný `SectorPayload` v témže procesu bez IPC (`ADR-016:37`).

## 4. Kanonické kódování a hash (`gpt07:990`, `ADR-015`, `návrh`)

Kanonický formát je little-endian IEEE-754 s normalizací `-0.0 → +0.0` a jednotným `NaN` (`0x7FF8000000000000` pro `NoWater`). Pořadí trojúhelníků silnic: klíč zdroje (`settlement_id` / `(link_key, segment_idx)`), buňka `(cz, cx)`, index (smyčka `Collect`, `PlanetRoad.cs:260-279`); pozice `f32`. Mrtvá pole (`X, Z, Taper, EdgeDistM`, `AnchorSector.cs:180`) a časová razítka cache do kontraktu ani hashe nepatří.

| Pole (hlavička + §3) | V hashi | Důvod | Pořadí a kódování |
| --- | --- | --- | --- |
| `SectorKey`, `GeneratorIdentity` | **Ano** | Identita buňky, verze, `runtime_profile`, `terrain_profile`, dat a seedu (`gpt07:1285`) | Pevná pole LE; `runtime_profile` `u32` délka + UTF-8 |
| `anchor.centre, up, east, north` | **Ano** | Určují lokální rámec `SectorLocal` | 12 × `f64` LE (`-0.0 → +0.0`) |
| `touching_settlements`, `touching_links` | **Ano** | Pokrytí vstupních zdrojů (`AnchorSector.cs:99, :132`) | Vzestupně `u64` LE s délkou `u32` |
| `vertices_world` | **Ano** | Primární geometrie terénu po `LakeFix` + `BenchPoints` | Řádkově `(j, i)` `0..4224`, `3 × f64` LE |
| `heights_m`, `lx_ly_lz` | **Ne** | Odvozené z `vertices_world` (`+ anchor`), redundantní | — (počítá autorita / klient) |
| `surface_code`, `surface_kind` | **Ano** | Fyzika povrchu a rozlišení voda/jezero/pevnina (chybělo v `SectorHash.cs`) | Řádkově `(j, i)`, `u8` |
| `water_level_m` | **Ano** | Hladina vody pro hydrologii a `LakeFix` (`PlanetRoad.cs:324-329`) | Řádkově `(j, i)`, `f64` LE (kanonické `NaN` mimo vodu) |
| `biome_id`, `forest_density` | **Ne** | Vizuální klasifikace a scatter (`PlanetView.cs:54-56`), mimo kolize | — |
| `road_parts[]` (`0, 1, 3`) + `road_vertices`, `road_indices` | **Ano** | Kolizní geometrie `Road/Tunnel/Bridge` (`PlanetRoad.cs:418`) | Dle druhu `(0,1,3)`, klíče zdroje, `(cz, cx)`, indexu `Collect`; pozice `f32` LE, indexy `u32` LE |
| `surface_material` | **Ano** | Určuje tření a valivý odpor kolize (`PlanetRoad.cs:420-422`) | Po části `(0,1,3)` / trojúhelníku v pořadí `Collect`, `u8` |
| `road_parts[]` (`2=Lamp, 4=Lake`), `road_normals`, `uv0`, `water_color` | **Ne** | Čistá prezentace (`Lamp`, vizuální vodní plocha `Lake`, normály stínování, `uv0`, `WaterCol`) | — (`Lake` hladinu kryje `water_level_m`) |
| `settlements[]` | **Ano** | Kanonická metadata kotev (`Settlements.cs:12-16`) | Vzestupně dle `Settlement.Id` (`AnchorSet.cs:70`), LE |
| `failed_sources[]` | **Ano** | Deterministické selhání zdroje odlišuje částečný sektor od úplného (`návrh`) | Vzestupně dle `(kind, id)`, `u8`, `u64`, UTF-8 `reason` |
| `terrain_collision`, `road_collision_parts` | **Ne** | Odvozený pohled nad `vertices_world` a `road_parts[0,1,3]`; BVH/cooking je interní (`gpt07:92`) | — |

- **Otevřená otázka pro uživatele (`gpt07:990` / `ADR-015` / `OQ-32`):** *Varianta A — Bitová shoda (D3 pod `runtime_profile`):* SHA-256 přes přesné IEEE-754 bajty (`SectorHash.cs:7`, `gpt07:675-677, :1285`); náklad = nutnost fixovat `runtime_profile` a měnit verzi při změně .NET/OS/CPU (`ADR-015:39`, `gpt07:1423-1437`). *Varianta B — Geometrická ekvivalence v toleranci:* hash po kvantizaci (např. `2^-10 m`, `wiki/concept/what-if-planet-engine.md:154`) nebo geometrické porovnání; náklad = dražší kanonizace a **riziko** rozdílného zaokrouhlení na hranicích (`V2`, `V4`). *Doporučení:* **Varianta A** pro bázové sektory a cache (`D-030`, `gpt07:1285`), tolerance ponechat až v D2 fyzice (`ADR-015:18`).

## 5. Životní cyklus, chyby a hranice procesu

```text
Requested ──▶ Generated ──▶ Verified (Identity + SHA-256) ──▶ Prepared (kolize) ──▶ Active (bariéra kroku) ──▶ Released
                 │               │                                 │
                 ▼ (timeout/err) ▼ (VersionMismatch / HashMismatch) ▼ (fail-closed)
               Failed          Rejected                          Unavailable
```

1. **Vyžádání a dodání:** Autorita požádá o `(SectorKey, expected_generator_identity)` pod monotónním `WallClock` lease (`ADR-001:24`, `ADR-002:23` bod 5).
2. **Ověření, příprava a uvolnění:** Autorita ověří shodu `GeneratorIdentity` a `sector_hash`, postaví interní kolizi (`Prepared`) a nainstaluje ji atomicky na hranici kroku solveru (`B3:36`, `gpt05:712`). Uvolnění po vyřazení z LRU (`PlanetStreamer.cs:277-300`), jen bez aktivního ostrova.
3. **Chyby (`fail-closed`, `MB §3.12`) a částečný obsah (`návrh`):**
   - *Částečný obsah:* Deterministické selhání zdroje (`SettlementWorld.Failed` `AnchorWorld.cs:89` → `AnchorSector.cs:103`, `rl == null` `AnchorSector.cs:134`, `MapFails` `PlanetRoad.cs:96, :167`) je součást obsahu: zapíše se do `failed_sources[]` v payloadu i v hashi.
   - *Neočekávaná výjimka nebo timeout:* Sektor přechází do `Failed` a **nedodá se**; timeout sám neznamená úspěch ani trvalou chybu (`B2:24`, `B4:54`), autorita dělá idempotentní retry pod `(SectorKey, GeneratorIdentity)`.
   - *Neshoda verze/hashe:* `VersionMismatch` → `Rejected`; `HashMismatch`/NaN/zkrácení → zahození, `Unavailable`, dotčený krok čeká (`B3:29, :37`). Far vrstva slouží jen k vykreslení (`PlanetStreamer.cs:52`).
- **Dopad WI-022:** *Rust:* IPC/RPC doručení, deserializace a verifikace na hranici procesu (`D-030`). *C#:* v paměti bez IPC, kontrola `GeneratorIdentity`, `sector_hash` (cache/replay) a bariéra `Prepared -> Active` zůstávají povinné (`ADR-016:37`).

## 6. Vztah k mutacím B3 a rozpory ve zdrojích

- **Bázový sektor × vrstva mutací (`návrh` nad `B3` a `gpt05`):** Procedurální sektor `(SectorKey, GeneratorIdentity, base_sector_hash)` je neměnný (`D-030`, `gpt07:68, :662`). `B3:13-18` a `gpt05:574-724` definují mutace přes `MutationCommitted` (`effective_instant = T > W`, `RegionStamp`, `structure_revision`), `RevisionVector` a `ProjectionStatus` (`Pending -> Prepared -> Active`, `built_from`), ale nezmiňují procedurální `AdaptedSector` — model „neměnný bázový sektor + vrstva mutací“ je proto **návrh**.
- **Aktivace na hranici `T` (`B3:27-29, :36`):** Pro `t < T` platí starý pohled, od `t = T` nová projekce (při výpadku krok čeká, `W < T`). Mutace jedné větve nemění `base_sector_hash` jiné větve.
- **Rozpory v `research/gpt`:**
  - `R4` (`MB §8:263`): `WorldRevision` (`gpt04:992-1030`, `gpt05:744-758`) vs `RevisionVector` (`Final:494-505`, `gpt05:630-702`) → kontrakt používá `RevisionVector` (`B3:22`).
  - Bitová shoda D3 (`gpt07:675-677, :1285`) vs geometrická tolerance (`gpt07:990`) → čeká na uživatele (`ADR-015` / `OQ-32`).
  - „One Rust process“ (`Final:999`) vs samostatný C# generátor (`D-030`) → dočasné řešení 1. etapy (`ADR-016:49`), rozhodne `WI-022` (`D-031`).

## 7. Co dostane Unity (`Final:522-526`)

Unity je čistě prezentační klient (`Final:522-526`, `ADR-016:13`): dostává vizuální obsah sektoru (`lx_ly_lz`, `biome_id`, `forest_density`, `water_level_m`, `road_parts[]` vč. `Road/Tunnel/Lamp/Bridge/Lake`, `road_vertices`, `road_normals`, `road_indices`, `uv0`, `water_color`, `anchor`) v replikační obálce s časem, rámcem, `RevisionVector` a stavem aktivní serverové kolize (`B3:18, :45`, `gpt05:744-758`). Klientské `MeshCollider`y smí sloužit jen místní predikci/raycastům, nikdy autoritě; při `Rebase` a B3 mutaci klient smíří predikci se serverem (`Final:530`, `B3:45`). `PlanetRoad.Bake` se z Unity odstraní.

## 8. Testovací plán

| Test | Scénář | Očekávaný výsledek (brána) | Zdroj |
| --- | --- | --- | --- |
| **T1 Determinismus (2× hash)** | Stejný sektor ve dvou procesech, v opačném pořadí a na jiném vlákně se stejným `GeneratorIdentity` | Identický `sector_hash` (0 rozdílných bitů) | `gpt07:1274-1285`, `AnchorRun.cs:140`, `V5` |
| **T2 Změna verze** | Změnit `generator_version`, `runtime_profile` nebo `data_revision`; podsunout jiný sektor | Jiný `GeneratorIdentity`; `VersionMismatch` → `Rejected` | `gpt07:1281, :1287` |
| **T3 Poškozený bajt** | Převrátit 1 bit v `vertices_world`, `surface_material` nebo `road_indices` | `HashMismatch`, zahozeno, `Unavailable` | `B3:29, :37`, `návrh` |
| **T4 B3 mutace** | Aplikovat mutaci s `effective_instant = T` | `base_sector_hash` beze změny; `t < T` starý, `t >= T` nový collider | `B3:28, :87`, `V4` |
| **T5a Švy `AnchorSector`** | Sousední sektory přes hranu/roh krychle bez podloží silnic | `0` rozdílných bitů (`0 mm`) na sdílených okrajových vrcholech | `QuadSector.cs:27-33` |
| **T5b Švy po podloží** | Sousední sektory se silnicí přes hranici (`BenchPoints`) | Shodný `reachM` na obou stranách, `0 mm` šev terénu; trojúhelník silnice jen v jednom sektoru | `PlanetRoad.cs:220, :288`, `PlanetRoadMap.cs:517-541` |
| **T6 Částečný obsah** | Deterministické selhání sídla/spoje/mapy vs neočekávaná výjimka nebo timeout | Selhání zdroje v `failed_sources[]` i v `sector_hash`; jiná chyba/timeout = `Failed`, nedodá se | `AnchorWorld.cs:89`, `PlanetRoad.cs:96, :167`, `návrh` |
| **T7 Změna `terrain_profile`** | Stejný `SectorKey` + `seed` pro `V1` a `V2` | Rozdílný `GeneratorIdentity` i `sector_hash` | `PlanetSurface.cs:8`, `gpt07:1287`, `návrh` |

- **Podmínka T5b (dosah podloží `reachM` přes šev, `návrh`):** Dnes `PlanetRoad.cs:220` počítá `reach` z `MaxCellEdge` vlastního sektoru, takže okrajový vrchol mezi dvěma dosahy dostane podloží jen v jednom sektoru. Kontrakt vyžaduje stejný `reachM` pro oba sektory: *Varianta 1 (konstanta pro těleso a `level` v `data_revision`, např. horní mez nad `6,7–7,8 + 0,3 m`, `PlanetRoad.cs:219`):* nulová závislost na sousedovi, drobná práce na okraji navíc. *Varianta 2 (maximum z buněk obou/tří sektorů kolem vrcholu):* přesný lokální dosah, ale vyžaduje sousední mřížky a speciální logiku na rozích krychle. *Doporučení:* **Varianta 1**.

## 9. Navazující implementační tickety a otázky pro uživatele

| Navrhovaný ticket | Velikost | Vlastněné cesty (návrh) | Závislosti | Cíl |
| --- | --- | --- | --- | --- |
| **1a. Sjednocení generátoru `what_if` s `race_game`** | M | `src/WhatIf.Planet.Surface/`, `src/WhatIf.Planet.Anchors/`, `src/WhatIf.WorldGen/`, `tests/` | `RG-237` (`ADR-042` b. 6–7, `D-025`) | Převzít novější knihovny z `race_game` (nic nekopírovat ručně mimo `RG-237`). |
| **1b. `WorldGenMap` bez `UnityEngine` do headless knihovny** | L | `src/WhatIf.WorldGen.Roads/` (nové), `tests/WhatIf.WorldGen.Tests/` | `1a` | Oddělit 5 souborů `WorldGenMap` (3 120 ř.) od `UnityEngine`, ověřit shodu výstupu. |
| **1c. `LakeFix`, podloží a kolize silnic se společným dosahem** | M | `src/WhatIf.Planet.Anchors/`, `src/WhatIf.Planet.WorldGen/`, `tests/` | `1b` | Přesunout `LakeFix`, `BenchPoints` se společným `reachM` (`T5b`) a kolize `Road/Tunnel/Bridge` z `PlanetRoad.cs`. |
| **2. Kanonický `SectorPayload` & `SectorHash` v2** | M | `src/WhatIf.Planet.Runtime/`, `tests/WhatIf.Planet.Runtime.Tests/` | `1c` | Doplnit `SectorKey`, `GeneratorIdentity`, `vertices_world`, `Surface`, `failed_sources[]` a LE hash (`T1–T3, T5–T7`). |
| **3. Serverový generátor na vyžádání a příjem autoritou** | L | `src/WhatIf.Planet.Server/` (nové) nebo `rust/crates/` | `WI-022`, `2` | Větev dle `WI-022` (IPC pro Rust nebo in-process pro C#) s `WallClock` timeoutem a verifikací. |
| **4. Napojení vrstvy mutací B3 na sektory** | M | `rust/crates/` / `src/WhatIf.Planet.Runtime/` | `B3`, `3` | Vrstva `RevisionVector` nad `base_sector_hash`, atomická aktivace v `T` (`T4`, `V4`). |
| **5. Unity prezentační odběratel sektorů** | M | `D:/workspace/race_game/engine-unity/.../PlanetRoad.cs`, `PlanetView.cs` | `1c`, `3` | Odstranit `PlanetRoad.Bake` z klienta, přijímat hotová/replikovaná data ze serveru (`V8`). |

- **Otázky pro uživatele (nerozhodováno zde):**
  1. `gpt07:990` / `ADR-015` / `OQ-32`: Vyžadovat pro bázové sektory **bitovou shodu** pod `runtime_profile`, nebo **geometrickou ekvivalenci v toleranci**? *Doporučení:* bitová shoda pro bázový sektor a cache (`Varianta A`), tolerance pro D2 fyziku.
  2. `OQ-33` + `USER-001`: Schválení případných externích datových/DEM revizí a sady těles (`BodyId`) pro `data_revision`. *Doporučení:* začít procedurální bází (`D-030`) a `BodyId` evidovat v identitě od prvního kontraktu (`UD:99`).
  3. Přijetí `PLANET_SECTOR` a navazujících změn v `ADR-015` / `ADR-016` po skončení `WI-022`.
