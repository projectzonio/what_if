---
type: entity
sources:
  - src/WhatIf.Workshop/KartTrack.cs
  - src/WhatIf.Workshop/KartTrackV2.cs
  - data/workshop/kart-track.v2.json
  - tools/whatif-workshop/kart-track-preview.py
  - agent_pool/shared/reviews/WI-080.md
  - agent_pool/shared/reviews/WI-081.md
  - engine-unity/WhatIf/Assets/Scripts/Workshop/WorkshopBootstrap.cs
  - engine-unity/WhatIf/Assets/Editor/WorkshopBuilder.cs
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
  - trať v2
  - svodidla
  - sloupce pneumatik
  - GenerateV2
  - kart-track.v2
  - nadjezd
  - svodidla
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

## Model v2 (WI-080, pokyn uživatele 2026-12-02 ~19:55)
- `KartTrackGenerator.GenerateV2(BuildingDef, FloorDef, KartTrackLayoutDef)` (`src/WhatIf.Workshop/KartTrackV2.cs`) z datové osy `data/workshop/kart-track.v2.json` (29 řídicích bodů `{x, z, y, r, leftBarrier, rightBarrier}`): oblouky podle `r`, převzorkování ≤ 1,9 m, parabolické svislé oblouky (R_v ≥ 75 m), sklon ≤ 12 %.
- `KartTrackDef` rozšířen zpětně kompatibilně: `centerlineY`, `leftBarriers/rightBarriers` (`tyres` ~0,70 m / `guardrail` ~0,75 m; y > 1 m vždy guardrail), `bridges[]` s pilíři, `levels[]`. v1 (`Generate`, 799,46 m) beze změny.
- Výsledek: 817,96 m, úrovně 0 / 4,5 / 9 m v 12m patře (strop 11,7 m, rezerva 2,7 m), 3 mimoúrovňová křížení (X1 9,0/0,0, X2 9,0/4,5, X3 8,1/2,1), max sklon 10,84 %, box na místě v1, chodník pod bridge-2 (volno 3,9 m). Všechny konstanty „návrh, nezměřeno“ do jízdy v Unity.
- Testy `TestKartTrackV2`, dump `--dump-kart-track-v2 <out.json>`, mutant `--mutant-lower-bridge` (FAIL), náhled PNG `tools/whatif-workshop/kart-track-preview.py --input <dump> --out-dir <dir>` (půdorys s výškou + profil y(s) se stropem). Review: `agent_pool/shared/reviews/WI-080.md`.
- Unity stavba v2: sekce níže (WI-081). Oracle celého kola s autopilotem na v2: WI-082 (po WI-081). Motokára: [[whatif-kart]].

## Unity v2 (WI-081, review `agent_pool/shared/reviews/WI-081.md`)
- Ve hře je **jen v2**: `WorkshopBuilder.EnsureTrackStreamingAssets()` kopíruje `data/workshop/kart-track.v2.json` do `Assets/StreamingAssets/Track/kart-track.v2.json` (git-ignored, při `Setup`/`SetupAndBuild`/`BuildPlayer`); `WorkshopBootstrap.LoadAndGenerateTrackV2` volá `GenerateV2`, chybějící/neplatný soubor = `Debug.LogError`, žádný návrat k v1. `SuppressKartTrack` (mutant `kart-track-none`) funguje dál.
- `KartTrackBuilder`: 3D asfalt podle `centerlineX/Y/Z` s `MeshCollider`; mostovky 0,6 m + přesah 0,55 m pro svodidlo, 12hranné pilíře; sloupce pneumatik (jeden mesh 4 pneumatik, pásky červená/bílá, `StaticBatchingUtility.Combine`), W-svodidla se sloupky po 2 m; spojitý neviditelný collider bariér 0,75 m, na vyvýšených úsecích (y > 1 m) 1,20 m. Materiály `Assets/Materials/Track/` (`guardrail_metal`, `tyre_stripe_red/white`, `bridge_deck`); `Materials/Car/tire.mat` jen klonován. Rozměry „návrh, nezměřeno“.
- `player.log`: `WORKSHOP KART v2 built: length=817.96m bridges=2 pillars=54 tyreStacks=611 guardrailPosts=602 barrierObjects=613 estimatedDrawCalls=10` (drawcally odhad z kódu, ne profiler).
- Oracle `kart-track-walk.json` na v2: e1 → pod `bridge-2` → box `(80, 18)`, 5 screenshotů (`01-walkway-under-bridge`, `02-pitbox`, `03-straight-barriers`, `04-overpass-ground`, `05-bridge-guardrails`); `kart-drive.json` beze změny PASS. Reviewer sám PASS v `reality2`.

## Mezery
- Propojení s 6. patrem (prostup stropem) — follow-up, na pokyn.
- Jízda po rampách a přes mosty (kolo, `kartMaxY`) nezměřená do WI-082.
