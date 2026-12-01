---
type: entity
sources:
  - src/WhatIf.Workshop/SiteModel.cs
  - src/WhatIf.Workshop/SiteLayout.cs
  - data/workshop/site.v0.json
  - agent_pool/shared/reviews/WI-025.md
  - agent_pool/shared/briefs/WI-025.md
  - agent_pool/shared/reviews/WI-047.md
updated: 2026-12-01
status: provisional
aliases:
  - venkovní parcela
  - střelnice
  - trafostanice
  - SiteLayoutGenerator
  - PlotKinds.Range300
---

# Dílna: venkovní parcely (střelnice, trafostanice, generátory)

Součást [[workshop]] (rozcestník); rozdělení `WI-068`.

## Obsah venkovních parcel (WI-025, `src/WhatIf.Workshop/SiteLayout.cs`)
- `SiteLayoutGenerator.Generate(SiteDef)` vrací `SiteElementDef[]` (kvádry `x, y, z, width, height, depth`, lokálně v parcele, jen z jejího obdélníku). Neznámý druh parcely nevrací nic. Server ani Unity ho zatím nevolají, vykreslení je pozdější ticket.
- `site.v0.json` dává 45 prvků: střelnice (palebná a terčová čára přesně 300 m od sebe, zadní val, 2 boční), trafostanice (4 transformátory, domek, 4 díly plotu), generátory (27 kontejnerů, 4 díly plotu). Počty a 300 m jsou z WI-016 ř. 1.4, 1.14 a 1.15, rozměry prvků jsou „návrh, nezměřeno“.
- Příliš malá parcela hodí `ArgumentException`. Minimum se počítá z týchž konstant jako umístění (trafostanice 30 × 46 m).
- Past: kolo 1 mělo minimum psané zvlášť a 214 rozměrů trafostanice vrátilo překrývající se transformátory; test jedné velikosti to neviděl. Generátor nad libovolným obdélníkem proto testuj přes rozsah rozměrů.
- Druh `range-300` je `PlotKinds.Range300` (`SiteModel.cs:15`), přičemž `SiteLayoutGenerator.Range300PlotKind` (`SiteLayout.cs:45`) zůstává jako zpětně kompatibilní alias (`WI-047`).
