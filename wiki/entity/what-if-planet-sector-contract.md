---
type: entity
sources:
  - architecture/contracts/PLANET_SECTOR.md
  - agent_pool/shared/reviews/WI-024.md
  - agent_pool/shared/briefs/WI-024.md
  - decisions/ADR/ADR-015-cross-platform-determinism.md
  - decisions/ADR/ADR-016-planet-core-language.md
  - src/WhatIf.Planet.Runtime/SectorHash.cs
  - src/WhatIf.Planet.WorldGen/SectorAdapter.cs
  - src/WhatIf.Planet.Anchors/AnchorSector.cs
updated: 2026-11-25
status: provisional
aliases:
  - kontrakt sektoru planety
  - PLANET_SECTOR
  - SectorPayload
  - SectorKey
  - GeneratorIdentity
  - sector_hash
  - failed_sources
---

# Kontrakt sektoru planety (WI-024)

`architecture/contracts/PLANET_SECTOR.md`, stav **Accepted** (D-033, uživatel 2026-11-25). Popisuje, co C# generátor (D-030) předá autoritě, jak se sektor pozná a kdy ho autorita odmítne. Psaný pro Rust i C# autoritu před výsledkem WI-022; platí větev Rust (D-032, [[whatif-core-rust]]).

## Co kontrakt určuje
- Identita: `SectorKey` + `GeneratorIdentity` (verze knihoven, `terrain_profile` V1/V2, `data_revision` ze skutečně načtených bajtů, seed, `runtime_profile`).
- Kanonický terén jsou `vertices_world` (`f64`, `BodyFixed`), ne výšky: směr vrcholu je `Math.Tan` (`QuadSector.cs:37`) a jiný jazyk ho bitově nezopakuje.
- §4 = rozpis vstupu hashe po bajtech a druhá tabulka s poli mimo hash. NaN a nekonečno jsou zakázané, voda chybí jako `-9999.0`.
- Deterministické selhání zdroje je obsah (`failed_sources[]` v payloadu i hashi), jiná výjimka nebo timeout = `Failed`, sektor se nedodá.
- Mutace B3 jsou vrstva nad neměnným sektorem (návrh). Unity dostává jen prezentaci.

## Pasti
- **Generátor existuje ve dvou verzích.** what_if `src` je snímek `2b1b6c4`, race_game `src` je novější; stejný seed dává jiný terén. Sjednocení patří k RG-237 (`blocked` pokynem uživatele). V kontraktu je citace race_game označená `rg:`, protože čísla řádků se mezi kopiemi liší.
- Dnešní `SectorHash.Of` nehashuje `Surface` ani silnice a hashuje mrtvá pole.
- Podloží, `LakeFix` a kolize silnic dnes počítá Unity (`PlanetRoad.Bake` v race_game). Tři příčiny švu mezi sektory (dosah, `LakeFix`, řazení pásů) jsou z kódu, neměřené.
- `LoadV2Rules` v race_game při chybějícím souboru tiše vrátí `Synthetic()`; kontrakt to zakazuje (T8).

## Otevřené
- Rozhodnuto D-033: hash bázového sektoru = bitová shoda pod `runtime_profile`. Ostatní domény OQ-32 a externí data (`data_revision`, OQ-33) a sada těles otevřené; USER-001 rozhodl D-037 (reálná i fiktivní).
- Implementace (tickety 1a–5 z §9) stojí tranzitivně celá na RG-237, který je `blocked` (uživatel 2026-11-25: „2. Ne“).
- Drobnosti pro ticket 2: `reviews/WI-024.md`, kolo 3.

## Historie
Dvě kola reworku: slovní popis kódování nechal hash nejednoznačný, pomohl až rozpis po skalárech v pořadí zápisu.

Souvisí: [[what-if-planet-anchors]], [[what-if-planet-runtime]], [[whatif-core-rust]], [[planetary-engine-research]], [[worldgen]].
