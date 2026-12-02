---
type: entity
sources:
  - src/WhatIf.Workshop/KartTrack.cs
  - engine-unity/WhatIf/Assets/Scripts/Workshop/KartTrackBuilder.cs
  - engine-unity/WhatIf/Assets/Scripts/Workshop/FloorBuilder.cs
  - tools/whatif-workshop/oracle/kart-track-walk.json
  - agent_pool/shared/reviews/WI-078.md
  - agent_pool/shared/briefs/WI-079.md
updated: 2026-12-02
status: implemented
aliases:
  - motokárová trať
  - kart track
  - KartTrack
  - KartTrackBuilder
  - boxy
  - pit box
  - kart-track-walk
---

# Motokárová trať v Dílně (WI-078)

Trať na patře 5 (pás `karting`, `data/workshop/building.skyscraper.v0.json`) v what_if Unity, port WI-017 (what_if `d962464` model, race_game `4c63ba2b` builder). Součást [[workshop]]; klient [[workshop-client]]; motokára [[whatif-kart]] (WI-077), jízda WI-079 (`WorkshopKartBridge`, oracle `kart-drive.json`).

## Model (`src/WhatIf.Workshop/KartTrack.cs`)
- `KartTrackGenerator.Generate(BuildingDef, FloorDef)` → `KartTrackDef`: středová čára vzorkovaná ≤ 2 m, šířka 6 m, délka 799,46 m, `pitBox` (x 68..92, z 13,5..19,5, spawn (80, 16,5)), `pitEntryWidth` 3 m, `walkwayX/Z` od podesty výtahu `e1` (66, 49,5) k boxu.
- Jádro i box leží uvnitř smyčky → chodník vede infieldem a asfalt nekříží; testy v `tests/WhatIf.Workshop.Tests/Program.cs` (`TestKartTrack`: determinismus, uzavřenost, odstupy od stěn/jádra, samopřekřížení, chodník nekříží trať ani bariéry).

## Unity (`KartTrackBuilder.cs`)
- `WorkshopBootstrap.ShowFloor` staví trať jen na patře se slotem `kart_track`; `FloorBuilder.Build(..., track)` → asfalt, bariéry (40 cm), box se 3m dveřmi na sever, žlutý chodník; kolize.
- `player.log`: `WORKSHOP KART barriers left=773.46m right=799.46m gap=26.00m` (mezera vnitřní bariéry = šířka boxu + rezerva).

## Oracle
- `tools/whatif-workshop/oracle/kart-track-walk.json`: patro 0 → `walk` k e1 → `elevator` 5 → `expect floor=5, kartTrack=true` → chůze do boxu → `posInRect(...)` → 3 screenshoty. Mutant `kart-track-none` = FAIL. Nové kroky v `WorkshopAutomation.cs` (popis v [[workshop-qa-lab]]): `walk` (`WorkshopWalker.AutoWalkTarget`, přímo k cíli, s kolizí), `elevator` (`ElevatorPanel.Go`, panel je IMGUI), expect `floor`, `kartTrack`, `posInRect(x0,z0,x1,z1)`.
- Spouštět `run-lab.ps1 -Mode reality2 -Upstream none -Oracle <scénář>`: v `reality1` počítá `lab-oracle.ps1` POST výtahu jako upstream a hlásí INVALID RUN (follow-up).

## Mezery
- Verze 2 trati podle verdiktu 2026-11-28 (širší zatáčky, členitější, přesah do patra, nadjezdy) — ticket až na pokyn.
