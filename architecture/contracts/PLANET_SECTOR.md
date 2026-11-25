# Kontrakt sektoru planety (`PLANET_SECTOR`)

- **Stav:** **Accepted** (`D-033`, uživatel 2026-11-25; text `WI-024`) — hash bázového sektoru = varianta A (bitová shoda, §4); `WI-022` rozhodl Rust (`D-032`), větev „C# autorita“ je bezpředmětná; hodnoty označené `návrh` zůstávají nezměřené
- **Podklad:** `D-030`, `D-031` (`decisions/DECISION_LOG.md`), `ADR-016` (část 2 Accepted pro 1. etapu), `ADR-015`, `ADR-002`, `B3` (`architecture/blockers/B3-mutation-activation.md`), `Final:522-526`, `gpt07:68, :324, :335, :677, :988-990, :1264-1287`
- **Nezávislost na jazyku jádra** (stav před `D-032`, platí jen řádky pro Rust): Kontrakt nesmí předjímat A/B test `WI-022` (`D-031`); každá část uvádí pravidlo pro **Rust** (hranice procesu dle `D-030`) i **C#** (tentýž proces dle `ADR-016:37`). Měřicí pomůcky `WI-022` nejsou zdrojem kontraktu.

## 1. Inventura dnešního kódu (stav před kontraktem)

Kódová citace bez značky je z `what_if` (`src/`), citace se značkou `rg:` je z `race_game` (`58c910a0`).

| Komponenta (repo) | Co dnes nese / dělá (`path:line`) | Co v identitě nebo obsahu chybí |
| --- | --- | --- |
| `AdaptedSector` (`what_if`, shodné v `race_game`) | `65×65` vrcholů (`Verts=65, Count=4225`): `X, Z, PlanetBase, Contribution, Taper, EdgeDistM` (`double[]`), `Surface` (`byte[]`: `0` ground, `1` koridor, `2` ulice, `3` krajnice), `World` (`Vec3[]`, `BodyFixed` m), `Lx, Ly, Lz` (`float[]`) (`src/WhatIf.Planet.WorldGen/SectorAdapter.cs:10-22`) | Nenese `SectorKey`, `GeneratorIdentity`, revizi dat ani silniční/kolizní trojúhelníky. |
| `AnchorSector.Build` & `AnchorWorld` (`what_if`) | Čistá funkce `(Seed, QuadSector)` nad `PlanetSurface + Ground.Detail`, `SettlementWorld` (`WorldRules.Synthetic()`), `StreetPass` a `RoutedLink` (`src/WhatIf.Planet.Anchors/AnchorSector.cs:70-184`, `AnchorWorld.cs:81-87, :105-242`). Nuluje `X, Z`, nastavuje `Taper=1, EdgeDistM=1e9` (`AnchorSector.cs:180`). | Tvrdé konstanty (`CubeSphere.Radius=6378000`, `SurfaceParams`, `AnchorParams`, `CubeSphere.cs:24`); do identity vstupuje jen `ulong Seed` (`AnchorWorld.cs:107`). Spadlé sídlo / `rl == null` se tiše přeskočí (`AnchorWorld.cs:89`, `AnchorSector.cs:103, :134`). |
| `PlanetStreamer` (`what_if`, shodné v `race_game`) | Regionální vlákna volají `regionFactory(best.Id)`, sektorové vlákno `ISectorContent.Build` pod `SectorLock`, LRU cache (`src/WhatIf.Planet.Runtime/PlanetStreamer.cs:55-365`). | Žádná kontrola verze generátoru, `runtime_profile`, `data_revision` ani hashe při příjmu; žádná B3 revize. |
| `SectorHash.Of` (`what_if`, shodné v `race_game`) | SHA-256 přes `Buffer.BlockCopy` nad `X, Z, PlanetBase, Contribution, Taper, EdgeDistM, World, Lx, Ly, Lz` (`src/WhatIf.Planet.Runtime/SectorHash.cs:8-25`). | **Chybí `Surface` (`byte[]`)**, `SectorKey`, `GeneratorIdentity`, explicitní endianness a silniční/kolizní geometrie; hashuje mrtvá pole (`X, Z, Taper, EdgeDistM`). |
| **Dvě kopie generátoru** (`what_if` vs `race_game`) | `what_if/src` = snímek `2b1b6c4` (2026-11-16, + `PlanetPhenology` `8d075d9`); `race_game/src` (`58c910a0`) je novější. Liší se `WhatIf.Planet.Surface/PlanetSurface.cs` (+ `PlanetSurfaceV2.cs`, `Planet2Spawns.cs`, `PlanetNavigation.cs`), `WhatIf.Planet.Anchors/{AnchorSector,AnchorWorld,Corridor}.cs` a `WhatIf.WorldGen`/`NightRacer.WorldGen/{Export,Generator,GeneratorTerrain,Validators}.cs`. 4 rozdíly v `rg:`: (1) `PlanetTerrainProfile` V1/V2 (`rg:PlanetSurface.cs:8`, `rg:AnchorWorld.cs:119-126`), (2) RG-192 `LakeBankWeight` (`rg:AnchorSector.cs:73, :102`), (3) RG-206 mosty bez náspu (`rg:AnchorSector.cs:160-187`, `rg:Corridor.cs:29-38`), (4) `SettlementWorld.Roads/Spec` (`rg:AnchorWorld.cs:79, :104`, čte `rg:PlanetRoad.cs:95, :183`). Navíc `LoadV2Rules` hledá v `artifacts/` od pracovní složky a při chybějícím/rozbitém souboru tiše vrátí `Synthetic()` (`rg:AnchorWorld.cs:131-164`). | **Důsledek:** stejný `SectorKey` + `seed` dává v obou repozitářích jiný terén, `V2` závisí na pracovní složce a `PlanetRoad` se proti `what_if` nepřeloží. |
| `WorldGenMap` (`race_game`, 5 souborů, 3 120 ř.) | `partial class WorldGenMap`: `rg:PlanetRoadMap.cs` (704 ř.), `rg:WorldGenSectorSource.cs` (1 545 ř., `:21`), `rg:WorldGenTerrain.cs` (417 ř., `:18`), `rg:WorldGenTunnel.cs` (294 ř., `:12`), `rg:WorldGenBridge.cs` (160 ř., `:12`). Dělá `BuildSector` (`rg:WorldGenSectorSource.cs:351`) a `BenchPoints` (`rg:PlanetRoadMap.cs:541`) s dosahem `MaxCellEdge` (`rg:PlanetRoadMap.cs:517`) ze vstupů `SettlementWorld.Roads/Spec` a `RoutedLink` (`rg:PlanetRoad.cs:105-143`). | Závislost na `UnityEngine` (`rg:WorldGenSectorSource.cs:8`, `rg:PlanetRoadMap.cs:3`, `rg:WorldGenTerrain.cs:5`, `rg:WorldGenTunnel.cs:3`, `rg:WorldGenBridge.cs:4`); nelze spustit v headless serverovém generátoru. |
| `PlanetRoad`, `SectorMesh`, `PlanetView` (`race_game`, jen čtení) | `PlanetRoad.Bake` (`rg:PlanetRoad.cs:207-258`) spouští `LakeFix` (`:319-340`), mění `AdaptedSector` přes `BenchPoints` (`:220-242`), staví `RoadSector` (`Road/Tunnel/Lamp/Bridge/Lake`, `:43, :245-299`). `Show/Colliders` (`:401-449`) a `PlanetView.UpdateColliders` (`rg:PlanetView.cs:700-718`) vaří PhysX `MeshCollider`y. Terén trianguluje `rg:SectorMesh.cs:32-40` pevně `(a,c,b),(b,c,d)`. `MapFails` tiše přeskočí mapu při libovolné `Exception` (`rg:PlanetRoad.cs:96, :167`). | **Porušení autority (`Final:522-526`):** `LakeFix`, podloží `BenchPoints`, silniční kolize a `reachM` počítá klient místo serveru; `reachM` (`:220`), předčasné ukončení `LakeFix` (`:321-323`) a `bs.Sort` (`rg:PlanetRoadMap.cs:561`) porušují shodu přes šev. |

## 2. Identita sektoru a generátoru

- **`SectorKey`** (`gpt07:68, :323`; `QuadSector.cs:9-23`):
  - `body_id: u64` — kanonické ID tělesa (`gpt07:68`, `USER-001`, `návrh`).
  - `sector_id: SectorId = (face: u8, level: u8, row: u32, col: u32)` — pro detailní sektor `level = 15`, buňka `216–306 m` na equal-angle cube-sphere (`QuadSector.cs:11-13`, `wiki/concept/what-if-planet-engine.md:114`; rozměry z měření `RG-162`).
- **`GeneratorIdentity`** (`gpt07:68, :324-326, :677, :988, :1285-1287`; `ADR-015:19`):
  - `generator_version: [u8; 32]` — SHA-256 deterministického sestavení sjednocených knihoven (`WhatIf.Planet`, `WhatIf.Planet.Surface`, `WhatIf.Planet.Anchors`, `WhatIf.Planet.WorldGen`, `WhatIf.WorldGen` + přesunutý headless `WorldGenMap`); každá změna algoritmu mění identitu (`gpt07:1287`, `návrh`).
  - `terrain_profile: u8` — výběr profilu generování (`1 = V1, 2 = V2`; `rg:PlanetSurface.cs:8`, `rg:AnchorWorld.cs:119-126`).
  - `data_revision: [u8; 32]` — SHA-256 ze skutečně načtených bajtů statických datových vstupů (`WorldRules` vč. `world-rules-global-v2.json` z `rg:AnchorWorld.cs:144-154`, `SurfaceParams`, `AnchorParams`, `TerrainSpec`, konstanta `reachM` pro těleso/level, příp. DEM sada; `gpt07:68, :326, :1280`, `OQ-33`, `návrh`). Pro profil `V2` nesmí chybějící/rozbitý soubor tiše spadnout na `Synthetic()` (`rg:AnchorWorld.cs:131-164`), ale končí `Failed`.
  - `seed: u64` — `world_seed` planety (`AnchorWorld.cs:107`, `gpt07:68, :325`).
  - `runtime_profile: String` — délkově prefixovaný (`u32 LE` + UTF-8) profil D3 exekuce `"<os>-<arch>/<dotnet_tfm>/<fp_mode>"` (`gpt07:677, :988`, `ADR-015:19`, `návrh`).
- **Dopad WI-022:** `SectorKey` a `GeneratorIdentity` jsou v obou variantách (`Rust` i `C#`) identické a povinné (`ADR-016:37`).

## 3. Kanonický obsah sektoru (`SectorPayload`, `návrh`)

Rámce: **`BodyFixed`** = planetně pevný pravotočivý kartézský rámec v metrech (`Vec3.cs:5`, `CubeSphere.cs:19-38`); **`SectorLocal`** = lokální tečný rámec sektoru `(Centre, East, Up, North)` v metrech (`QuadSector.cs:88-95`). Napojení `BodyFixed` na `FrameId` určuje epocha a orientace tělesa dle `ADR-002:14, :28-29`.
**Kanonický tvar terénu:** primární geometrií je `vertices_world: [f64; 3] × 4225` v `BodyFixed` (`AdaptedSector.World` po `LakeFix` + `BenchPoints`, `návrh`), protože směr vrcholu používá `Math.Tan` (`QuadSector.cs:37`) a jiný jazyk ho bitově nezopakuje; sdílený vrchol na hraně/rohu krychle má v obou sektorech stejné bity (`QuadSector.cs:27-33`). Cena `24 B` na vrchol (`3 × f64`) je výpočet z typu, ne měření. Odvozené hodnoty: `heights_m[n] = |vertices_world[n]| - R` (`R = 6378000.0`, `CubeSphere.cs:24`, `rg:PlanetView.cs:182`, počítá autorita/generátor) a `lx_ly_lz[n] = (float)Dot(vertices_world[n] - anchor.centre, anchor.{east, up, north})` (`QuadSector.cs:130`, `rg:PlanetRoad.cs:241`, počítá generátor/klient).
**Triangulace terénu (přesně):** `(a, c, b)`, `(b, c, d)`, kde `a = j·65 + i`, `b = a + 1`, `c = a + 65`, `d = c + 1` (`rg:SectorMesh.cs:32-40`, `rg:PlanetView.cs:184`, `rg:PlanetRoad.cs:356-358`). *(Rozpor: `wiki/concept/what-if-planet-engine.md:153` doporučuje kratší diagonálu, kód kreslí pevně `b–c`.)*

| Skupina | Pole | Typ | Jednotka / rámec | Zdroj |
| --- | --- | --- | --- | --- |
| **Kotvy** | `anchor.centre` | `[f64; 3]` (`Vec3`) | m, `BodyFixed` | `QuadSector.cs:102`, `Vec3.cs:8`, `Final:442`, `ADR-002:14` |
| **Kotvy** | `anchor.up, anchor.east, anchor.north` | `3 × [f64; 3]` (`Vec3`) | jednotkový vektor, `BodyFixed` | `QuadSector.cs:95, :101-103`, `CubeSphere.cs:120-125` |
| **Kotvy** | `touching_settlements`, `touching_links` | `u64[]`, `u64[]` | ID (sídla prošlá testem dosahu `:102` bez ohledu na selhání; trasované spoje prošlé `:136-140`) | `AnchorSector.cs:99, :102, :132, :136-140`, `návrh` |
| **Povrch** | `vertices_world` | `[f64; 3] × 4225` | m, `BodyFixed` (po `LakeFix` + `BenchPoints`) | `SectorAdapter.cs:19`, `rg:PlanetRoad.cs:240, :309`, `návrh` |
| **Povrch** | `heights_m` (odvozené z `vertices_world`) | `[f64; 4225]` | m nad `R`, `BodyFixed` radiálně | `rg:PlanetView.cs:182`, `AnchorSector.cs:179`, `návrh` |
| **Povrch** | `lx_ly_lz` (odvozené z `vertices_world`) | `3 × [f32; 4225]` | m, `SectorLocal` | `QuadSector.cs:130`, `rg:PlanetRoad.cs:241` |
| **Povrch** | `surface_code` | `[u8; 4225]` | enum `0..3`, mřížka `(j, i)` | `SectorAdapter.cs:18`, `AnchorSector.cs:124, :171` |
| **Povrch** | `surface_kind` | `[u8; 4225]` | enum `0..4` (`Ocean..Lake`), `(j, i)` | `PlanetSurface.cs:6`, `návrh` |
| **Povrch** | `water_level_m` | `[f64; 4225]` | m nad `R` (`-9999.0` = `NoWater`), `BodyFixed` | `PlanetSurface.cs:20, :50`, `rg:PlanetRoad.cs:324-329` |
| **Povrch** | `biome_id`, `forest_density` | `[u8; 4225]`, `[f32; 4225]` | enum `0..8`, `[0, 1]`, `(j, i)` | `PlanetSurface.cs:9-12, :22-23` |
| **Silnice** | `road_parts[]` (`Road=0, Tunnel=1, Lamp=2, Bridge=3, Lake=4`) | `Part[]` | `part_kind: u8`, `SectorLocal` (`2, 4` jen prezentace) | `rg:PlanetRoad.cs:28-33, :43, :245-299` |
| **Silnice** | `surface_material` | `u8` na kolizní část | `0=Asphalt` (`Road=0`), `1=Concrete` (`Tunnel=1, Bridge=3`) | `rg:PlanetRoad.cs:420-422`, `návrh` |
| **Silnice** | `road_vertices` | `[f32; 3][]` | m, `SectorLocal` (trojúhelníková polévka; pořadí `0..N-1`) | `rg:PlanetRoad.cs:20, :294, :428` |
| **Silnice** | `road_normals`, `uv0`, `water_color` (jen prezentace) | `[f32; 3][]`, `[f32; 2][]`, `[u8; 4][]` | jednotkový, bezrozměrný, RGBA (`Lake`) | `rg:PlanetRoad.cs:295-296, :302, :377`, `Final:522-526` |
| **Sídla** | `settlements[]` (`id, cell, class, dir, height_m, radius_m, coast`) | struktura | `u64, RegionId, u8, Vec3, f64, f64, u8` | `Settlements.cs:9-16`, `CubeSphere.cs:6-8`, `návrh` |
| **Selhání** | `failed_sources[]` (`kind, id, segment, reason_code`) | struktura | `u8, u64, u32, u8` (`0xFFFFFFFF` mimo `kind=3`) | `AnchorWorld.cs:89, :147-152`, `rg:PlanetRoad.cs:96, :167`, `návrh` |
| **Kolize** | `terrain_collision`, `road_collision_parts` | odvozeno | m, `BodyFixed` / `SectorLocal` (`0, 1, 3`) | `rg:SectorMesh.cs:32-40`, `rg:PlanetRoad.cs:418-423`, `návrh` |

- **Výkonové/paměťové meze:** Přenosové rozpočty a velikost zkomprimovaného payloadu jsou **návrh, nezměřeno** (`SectorBytes` z `PlanetStreamer.cs:263` nezahrnuje silnice).
- **Dopad WI-022:** *Rust autorita (`D-030`):* C# generátor serializuje `SectorPayload` přes hranici procesu; Rust staví interní kolize (`ADR-004`) z `vertices_world` + kolizních `road_parts[]` bez PhysX. *C# autorita (`D-031`):* čte neměnný `SectorPayload` v témže procesu bez IPC (`ADR-016:37`).

## 4. Kanonické kódování a hash (`gpt07:990`, `ADR-015`, `návrh`)

Kanonický formát je little-endian IEEE-754 s normalizací `-0.0 → +0.0`; `NaN` a `±∞` jsou v payloadu zakázány (`návrh`). Zdroje trojúhelníků silnic se skládají v pořadí: napřed sídla podle `id`, potom kusy koridorů podle `(link_key, segment)`, uvnitř zdroje buňka `(cz, cx)` a index smyčky `Collect` (`rg:PlanetRoad.cs:260-298`); indexy vrcholů jsou identita (`rg:PlanetRoad.cs:428`), proto se neukládají. Mrtvá pole (`X, Z, Taper, EdgeDistM`, `AnchorSector.cs:180`), text výjimek (`e.Message`, `AnchorWorld.cs:89`) a časová razítka cache do kontraktu ani hashe nepatří. Pevná část vstupu hashe měří `143 837 B` (s `6 × u32` hlavičkami délek `143 861 B` + UTF-8 `runtime_profile`; **výpočet z typu**, ne měření).

| Pořadí | Pole (skalár nebo pole skalárů) | Typ a počet | Nepřítomná hodnota | Zdroj |
| --- | --- | --- | --- | --- |
| 1 | `sector_key.body_id` | `u64` | — | `gpt07:68`, `USER-001` |
| 2 | `sector_key.sector_id.face` | `u8` (`0..5`) | — | `QuadSector.cs:12`, `CubeSphere.cs:20` |
| 3 | `sector_key.sector_id.level` | `u8` (`15`) | — | `QuadSector.cs:11-12` |
| 4 | `sector_key.sector_id.row` | `u32` | — | `QuadSector.cs:12` |
| 5 | `sector_key.sector_id.col` | `u32` | — | `QuadSector.cs:12` |
| 6 | `generator_identity.generator_version` | `[u8; 32]` | — | `gpt07:1285-1287`, `návrh` |
| 7 | `generator_identity.terrain_profile` | `u8` (`1=V1, 2=V2`) | — | `rg:PlanetSurface.cs:8` |
| 8 | `generator_identity.data_revision` | `[u8; 32]` | — | `gpt07:68, :326`, `návrh` |
| 9 | `generator_identity.seed` | `u64` | — | `AnchorWorld.cs:107`, `gpt07:325` |
| 10 | `generator_identity.runtime_profile_len` | `u32` (`N_rp`) | — | `gpt07:677, :988`, `návrh` |
| 11 | `generator_identity.runtime_profile_utf8` | `[u8; N_rp]` | — | `ADR-015:19`, `návrh` |
| 12 | `anchor.centre` | `[f64; 3]` (`Vec3`) | — | `QuadSector.cs:102`, `Vec3.cs:8` |
| 13 | `anchor.up` | `[f64; 3]` (`Vec3`) | — | `QuadSector.cs:95, :101` |
| 14 | `anchor.east` | `[f64; 3]` (`Vec3`) | — | `QuadSector.cs:95, :103` |
| 15 | `anchor.north` | `[f64; 3]` (`Vec3`) | — | `QuadSector.cs:95, :103` |
| 16 | `vertices_world` | `[f64; 12675]` (`4225 × [f64; 3]`, `(j, i)`) | — | `SectorAdapter.cs:19`, `rg:PlanetRoad.cs:240, :309` |
| 17 | `surface_code` | `[u8; 4225]` (`(j, i)`, `0..3`) | — | `SectorAdapter.cs:18`, `AnchorSector.cs:124, :171` |
| 18 | `surface_kind` | `[u8; 4225]` (`(j, i)`, `0..4`) | — | `PlanetSurface.cs:6` |
| 19 | `water_level_m` | `[f64; 4225]` (`(j, i)`) | `-9999.0` (`PlanetSurface.NoWater`) | `PlanetSurface.cs:20, :50`, `rg:PlanetRoad.cs:324-329` |
| 20 | `touching_settlements_count` | `u32` (`N_ts`) | `0` | `AnchorSector.cs:99, :102`, `návrh` |
| 21 | `touching_settlements` | `[u64; N_ts]` (vzestupně) | prázdné (`N_ts = 0`) | `AnchorSector.cs:102`, `návrh` |
| 22 | `touching_links_count` | `u32` (`N_tl`) | `0` | `AnchorSector.cs:132, :136-140`, `návrh` |
| 23 | `touching_links` | `[u64; N_tl]` (vzestupně) | prázdné (`N_tl = 0`) | `AnchorSector.cs:136-140`, `návrh` |
| 24 | `settlements_count` | `u32` (`N_s`, vzestupně dle `id`) | `0` | `AnchorSet.cs:70`, `Settlements.cs:12-16` |
| 25 | `settlements[k].id` | `u64` | — | `Settlements.cs:14` |
| 26 | `settlements[k].cell.face` | `u8` | — | `Settlements.cs:14`, `CubeSphere.cs:8` |
| 27 | `settlements[k].cell.level` | `u8` | — | `Settlements.cs:14`, `CubeSphere.cs:8` |
| 28 | `settlements[k].cell.row` | `u32` | — | `Settlements.cs:14`, `CubeSphere.cs:8` |
| 29 | `settlements[k].cell.col` | `u32` | — | `Settlements.cs:14`, `CubeSphere.cs:8` |
| 30 | `settlements[k].class` | `u8` (`0..2`) | — | `Settlements.cs:9, :14` |
| 31 | `settlements[k].dir` | `[f64; 3]` (`Vec3`) | — | `Settlements.cs:14`, `Vec3.cs:8` |
| 32 | `settlements[k].height_m` | `f64` | — | `Settlements.cs:14` |
| 33 | `settlements[k].radius_m` | `f64` | — | `Settlements.cs:14` |
| 34 | `settlements[k].coast` | `u8` (`0` / `1`) | — | `Settlements.cs:14` |
| 35 | `road_parts_count` | `u32` (`N_rp`, dle `part_kind ∈ {0, 1, 3}`) | `0` | `rg:PlanetRoad.cs:43, :418`, `návrh` |
| 36 | `road_parts[k].part_kind` | `u8` (`0=Road, 1=Tunnel, 3=Bridge`) | — | `rg:PlanetRoad.cs:43, :418` |
| 37 | `road_parts[k].surface_material` | `u8` (`0=Asphalt` pro `0`; `1=Concrete` pro `1, 3`) | — | `rg:PlanetRoad.cs:420-422` |
| 38 | `road_parts[k].vertices_count` | `u32` (`N_rv`, násobek `3`) | `0` | `rg:PlanetRoad.cs:20, :285-298` |
| 39 | `road_parts[k].road_vertices` | `[f32; 3 × N_rv]` (`Collect` pořadí) | prázdné (`N_rv = 0`) | `rg:PlanetRoad.cs:260-298` |
| 40 | `failed_sources_count` | `u32` (`N_fs`, vzestupně `(kind, id, segment)`) | `0` | `návrh` |
| 41 | `failed_sources[k].kind` | `u8` (`0` sídlo, `1` mapa sídla, `2` spoj, `3` mapa koridoru) | — | `AnchorWorld.cs:89, :147-152`, `rg:PlanetRoad.cs:96, :167` |
| 42 | `failed_sources[k].id` | `u64` (`settlement.id` / `link.key`) | — | `Settlements.cs:14, :23`, `návrh` |
| 43 | `failed_sources[k].segment` | `u32` (index kusu `k`) | `0xFFFFFFFF` (`kind ≠ 3`) | `rg:PlanetRoad.cs:105, :167`, `návrh` |
| 44 | `failed_sources[k].reason_code` | `u8` (`1=InvalidOp, 2=Unrouted, 3=RoadMapInvalidOp`) | — | `AnchorWorld.cs:89, :150`, `návrh` |

| Pole mimo hash (§3) | Typ a počet | Důvod vyřazení z hashe |
| --- | --- | --- |
| `heights_m` | `[f64; 4225]` | Odvozené z `vertices_world` (`|v| - R`), redundantní (`rg:PlanetView.cs:182`) |
| `lx_ly_lz` | `3 × [f32; 4225]` | Odvozené z `vertices_world` + `anchor`, redundantní (`QuadSector.cs:130`) |
| `biome_id`, `forest_density` | `[u8; 4225]`, `[f32; 4225]` | Vizuální klasifikace a scatter (`rg:PlanetView.cs:54-56`), mimo kolize |
| `road_parts[]` (`2=Lamp, 4=Lake`, vč. jejich `road_vertices`) | `u8`, `[f32; 3][]` | Čistá prezentace (`Lamp`, vizuální plocha `Lake`; hladinu kryje `water_level_m`, `rg:PlanetRoad.cs:418`) |
| `road_normals`, `uv0`, `water_color` | `[f32; 3][]`, `[f32; 2][]`, `[u8; 4][]` | Normály stínování, `uv0` a `WaterCol` (`Lake`) jen pro prezentaci (`rg:PlanetRoad.cs:295-296, :302`) |
| `terrain_collision`, `road_collision_parts` | odvozeno | Interní BVH/cooking nad `vertices_world` a kolizními `road_parts[]` (`gpt07:92`) |

- **Rozhodnuto uživatelem `D-033`: varianta A** (`gpt07:990` / `ADR-015` / `OQ-32`). *Varianta A — Bitová shoda (D3 pod `runtime_profile`):* SHA-256 přes přesné IEEE-754 bajty (`SectorHash.cs:7`, `gpt07:675-677, :1285`); náklad = nutnost fixovat `runtime_profile` a měnit verzi při změně .NET/OS/CPU (`ADR-015:39`, `gpt07:1423-1437`). *Varianta B — Geometrická ekvivalence v toleranci:* hash po kvantizaci (např. `2^-10 m`, `wiki/concept/what-if-planet-engine.md:154`) nebo geometrické porovnání; náklad = dražší kanonizace a **riziko** rozdílného zaokrouhlení na hranicích (`V2`, `V4`). *Doporučení:* **Varianta A** pro bázové sektory a cache (`D-030`, `gpt07:1285`), tolerance ponechat až v D2 fyzice (`ADR-015:18`).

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
   - *Částečný obsah:* Deterministické je jen `InvalidOperationException` generátoru (`AnchorWorld.cs:89`) a `Routed == false` (`AnchorWorld.cs:150`). Zapíše se do `failed_sources[]` v payloadu i v hashi; text výjimky je diagnostika mimo payload i hash. Dnešní `catch (Exception)` (`rg:PlanetRoad.cs:96, :167`) kontrakt nesplňuje.
   - *Neočekávaná výjimka, chybějící pravidla V2 nebo timeout:* Sektor přechází do `Failed` a **nedodá se**; timeout sám neznamená úspěch ani trvalou chybu (`B2:24`, `B4:54`), autorita dělá idempotentní retry pod `(SectorKey, GeneratorIdentity)`.
   - *Neshoda verze/hashe:* `VersionMismatch` → `Rejected`; `HashMismatch`, `NaN`/`±∞` nebo zkrácení → zahození, `Unavailable`, dotčený krok čeká (`B3:29, :37`). Far vrstva slouží jen k vykreslení (`PlanetStreamer.cs:52`).
- **Dopad WI-022:** *Rust:* IPC/RPC doručení, deserializace a verifikace na hranici procesu (`D-030`). *C#:* v paměti bez IPC, kontrola `GeneratorIdentity`, `sector_hash` (cache/replay) a bariéra `Prepared -> Active` zůstávají povinné (`ADR-016:37`).

## 6. Vztah k mutacím B3 a rozpory ve zdrojích

- **Bázový sektor × vrstva mutací (`návrh` nad `B3` a `gpt05`):** Procedurální sektor `(SectorKey, GeneratorIdentity, base_sector_hash)` je neměnný (`D-030`, `gpt07:68, :662`). `B3:13-18` a `gpt05:574-724` definují mutace přes `MutationCommitted` (`effective_instant = T > W`, `RegionStamp`, `structure_revision`), `RevisionVector` a `ProjectionStatus` (`Pending -> Prepared -> Active`, `built_from`), ale nezmiňují procedurální `AdaptedSector` — model „neměnný bázový sektor + vrstva mutací“ je proto **návrh**.
- **Aktivace na hranici `T` (`B3:27-29, :36`):** Pro `t < T` platí starý pohled, od `t = T` nová projekce (při výpadku krok čeká, `W < T`). Mutace jedné větve nemění `base_sector_hash` jiné větve.
- **Rozpory v `research/gpt`:**
  - `R4` (`MB §8:263`): `WorldRevision` (`gpt04:992-1030`, `gpt05:744-758`) vs `RevisionVector` (`Final:494-505`, `gpt05:630-702`) → kontrakt používá `RevisionVector` (`B3:22`).
  - Bitová shoda D3 (`gpt07:675-677, :1285`) vs geometrická tolerance (`gpt07:990`) → bázový sektor: bitová shoda (`D-033`); ostatní domény `ADR-015` / `OQ-32` otevřené.
  - „One Rust process“ (`Final:999`) vs samostatný C# generátor (`D-030`) → řešení 1. etapy (`ADR-016:49`); autorita je Rust (`D-032`), generátor zůstává samostatný C# proces (`D-030`).

## 7. Co dostane Unity (`Final:522-526`)

Unity je čistě prezentační klient (`Final:522-526`, `ADR-016:13`): dostává vizuální obsah sektoru (`lx_ly_lz`, `biome_id`, `forest_density`, `water_level_m`, `road_parts[]` vč. `Road/Tunnel/Lamp/Bridge/Lake`, `road_vertices`, `road_normals`, `uv0`, `water_color`, `anchor`) v replikační obálce s časem, rámcem, `RevisionVector` a stavem aktivní serverové kolize (`B3:18, :45`, `gpt05:744-758`); indexy trojúhelníků silnic si klient vygeneruje lokálně (`0..N-1`, `rg:PlanetRoad.cs:428`). Klientské `MeshCollider`y smí sloužit jen místní predikci/raycastům, nikdy autoritě; při `Rebase` a B3 mutaci klient smíří predikci se serverem (`Final:530`, `B3:45`). `PlanetRoad.Bake` se z Unity odstraní.

## 8. Testovací plán

| Test | Scénář | Očekávaný výsledek (brána) | Zdroj |
| --- | --- | --- | --- |
| **T1 Determinismus (2× hash)** | Stejný sektor ve dvou procesech, v opačném pořadí a na jiném vlákně se stejným `GeneratorIdentity` | Identický `sector_hash` (0 rozdílných bitů) | `gpt07:1274-1285`, `AnchorRun.cs:140`, `V5` |
| **T2 Změna verze** | Změnit `generator_version`, `runtime_profile` nebo `data_revision` (vč. souboru pravidel V2); podsunout jiný sektor | Jiný `GeneratorIdentity`; `VersionMismatch` → `Rejected` | `gpt07:1281, :1287`, `rg:AnchorWorld.cs:144-155` |
| **T3 Poškozený bajt** | Převrátit 1 bit v `vertices_world`, `surface_material` nebo `road_vertices`, nebo vložit `NaN` | `HashMismatch` / neplatný payload, zahozeno, `Unavailable` | `B3:29, :37`, `návrh` |
| **T4 B3 mutace** | Aplikovat mutaci s `effective_instant = T` | `base_sector_hash` beze změny; `t < T` starý, `t >= T` nový collider | `B3:28, :87`, `V4` |
| **T5a Švy `AnchorSector`** | Sousední sektory přes hranu/roh krychle bez podloží silnic | `0` rozdílných bitů (`0 mm`) na sdílených okrajových vrcholech | `QuadSector.cs:27-33` |
| **T5b Švy po podloží a `LakeFix`** | Sousední sektory se silnicí (`BenchPoints`) a jezerem (`LakeFix`) přes hranici | Shodný `reachM`, sken jezer a pořadí pásů na obou stranách, `0 mm` šev terénu | `rg:PlanetRoad.cs:220, :288, :321-323`, `rg:PlanetRoadMap.cs:517-541, :561` |
| **T6 Částečný obsah** | Deterministické selhání sídla/spoje/mapy (`InvalidOperationException` / `Routed == false`) vs jiná výjimka / timeout | Zápis do `failed_sources[]` i `sector_hash`; jiná chyba / timeout = `Failed`, nedodá se | `AnchorWorld.cs:89, :150`, `rg:PlanetRoad.cs:96, :167`, `návrh` |
| **T7 Změna `terrain_profile`** | Stejný `SectorKey` + `seed` pro `V1` a `V2` | Rozdílný `GeneratorIdentity` i `sector_hash` | `rg:PlanetSurface.cs:8`, `gpt07:1287`, `návrh` |
| **T8 Chybějící pravidla V2** | Profil `V2` s chybějícím nebo poškozeným `world-rules-global-v2.json` | Nesmí spadnout na `Synthetic()`, skončí `Failed` | `rg:AnchorWorld.cs:131-164`, `návrh` |

- **Podmínky T5b (3 příčiny švu, `návrh`):** (1) *Dosah `reachM`:* `rg:PlanetRoad.cs:220` bere `MaxCellEdge` vlastního sektoru; *Varianta 1* (konstanta pro těleso a `level` v `data_revision`, např. nad `6,7–7,8 + 0,3 m`, `rg:PlanetRoad.cs:219`) vs *Varianta 2* (maximum ze sousedních mřížek kolem vrcholu) — doporučení **Varianta 1**. (2) *`LakeFix`:* `rg:PlanetRoad.cs:321-323` skončí po skenu po 4 vrcholech; podmínka: rozhoduje se po vrcholu, nebo sken zahrne všechny okrajové vrcholy. (3) *Pořadí pásů `BenchPoints`:* `bs.Sort` podle `Grp` (`rg:PlanetRoadMap.cs:561`) závisí na výřezu; podmínka: úplné deterministické pořadí nezávislé na výřezu sektoru.

## 9. Navazující implementační tickety a otázky pro uživatele

| Navrhovaný ticket | Velikost | Vlastněné cesty (návrh) | Závislosti | Cíl |
| --- | --- | --- | --- | --- |
| **1a. Sjednocení generátoru `what_if` s `race_game`** | M | `src/WhatIf.Planet.Surface/`, `src/WhatIf.Planet.Anchors/`, `src/WhatIf.WorldGen/`, `tests/` | `RG-237` (`ADR-042` b. 6–7, `D-025`) | Převzít novější knihovny z `race_game` a odstranit tichý pád pravidel V2 na `Synthetic()` (`T8`). |
| **1b. `WorldGenMap` bez `UnityEngine` do headless knihovny** | L | `src/WhatIf.WorldGen.Roads/` (nové), `tests/WhatIf.WorldGen.Tests/` | `1a` | Oddělit 5 souborů `WorldGenMap` (3 120 ř.) od `UnityEngine`, ověřit shodu výstupu. |
| **1c. `LakeFix`, podloží a kolize silnic se společným dosahem** | M | `src/WhatIf.Planet.Anchors/`, `src/WhatIf.Planet.WorldGen/`, `tests/` | `1b` | Přesunout `LakeFix`, `BenchPoints` se všemi podmínkami `T5b`, kolize `0/1/3` z `rg:PlanetRoad.cs` a zúžit `catch (Exception)`. |
| **2. Kanonický `SectorPayload` & `SectorHash` v2** | M | `src/WhatIf.Planet.Runtime/`, `tests/WhatIf.Planet.Runtime.Tests/` | `1c` | Rozpis po bajtech (`SectorKey`, `GeneratorIdentity`, `vertices_world`, `Surface`, `failed_sources[]`, trojúhelníková polévka silnic; `T1–T3, T5–T8`). |
| **3. Serverový generátor na vyžádání a příjem autoritou** | L | `src/WhatIf.Planet.Server/` (nové) nebo `rust/crates/` | `WI-022`, `2` | Větev dle `WI-022` (IPC pro Rust nebo in-process pro C#) s `WallClock` timeoutem a verifikací. |
| **4. Napojení vrstvy mutací B3 na sektory** | M | `rust/crates/` / `src/WhatIf.Planet.Runtime/` | `B3`, `3` | Vrstva `RevisionVector` nad `base_sector_hash`, atomická aktivace v `T` (`T4`, `V4`). |
| **5. Unity prezentační odběratel sektorů** | M | `rg:engine-unity/.../PlanetRoad.cs`, `PlanetView.cs` | `1c`, `3` | Odstranit `PlanetRoad.Bake` z klienta, přijímat hotová/replikovaná data ze serveru (`V8`). |

- **Otázky pro uživatele** (1 a 3 rozhodnuty `D-033`, 2 otevřená; `RG-237` zůstává `blocked`, uživatel 2026-11-25):
  1. **Rozhodnuto `D-033`: bitová shoda.** `gpt07:990` / `ADR-015` / `OQ-32`: Vyžadovat pro bázové sektory **bitovou shodu** pod `runtime_profile`, nebo **geometrickou ekvivalenci v toleranci**? *Doporučení:* bitová shoda pro bázový sektor a cache (`Varianta A`), tolerance pro D2 fyziku.
  2. `OQ-33` + `USER-001` (`USER-001` rozhodl `D-037`: obojí; sada `BodyId` a data dál otevřené): Schválení případných externích datových/DEM revizí a sady těles (`BodyId`) pro `data_revision`. *Doporučení:* začít procedurální bází (`D-030`) a `BodyId` evidovat v identitě od prvního kontraktu (`UD:99`).
  3. **Přijato `D-033`.** Přijetí `PLANET_SECTOR` a navazujících změn v `ADR-015` / `ADR-016` po skončení `WI-022`.
