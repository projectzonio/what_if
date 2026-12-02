---
type: entity
sources:
  - tools/assets/blender/kart_model.py
  - tools/assets/blender/test_kart_model.py
  - assets/original/whatif-kart/vehicle.json
  - assets/original/whatif-kart/handling.default.json
  - assets/original/whatif-kart/PROVENANCE.json
  - assets/original/whatif-kart/model-stats.json
  - tools/car-asset/validate_variant.py
  - tools/car-asset/build_car.py
  - agent_pool/shared/reviews/WI-077.md
  - engine-unity/WhatIf/Assets/Scripts/WorkshopKart/WorkshopKartBridge.cs
  - engine-unity/WhatIf/Assets/Scripts/WorkshopKart/WorkshopKartVisuals.cs
  - engine-unity/WhatIf/Assets/Scripts/Workshop/IKartHost.cs
  - engine-unity/WhatIf/Assets/Prefabs/WhatIfKart.prefab
  - tools/whatif-workshop/oracle/kart-drive.json
  - agent_pool/shared/reviews/WI-079.md
  - agent_pool/shared/reviews/WI-082.md
  - tools/whatif-workshop/oracle/kart-lap.json
updated: 2026-12-02
status: implemented
aliases:
  - motokára
  - kart model
  - whatif-kart
  - kart_model.py
  - Blender motokára
---

# whatif-kart — procedurální motokára (WI-077, ve hře WI-079)

Původní model závodní motokáry z headless Blenderu 5.2 (`tools/assets/blender/kart_model.py`), balíček `assets/original/whatif-kart` ve stejném kontraktu jako `nr-placeholder-car` (uzly `body_LOD0..2`, `wheel_FL/FR/RL/RR`, `steering_wheel`, `COL_body`; glTF +Y nahoru, předek +Z, metry). Pokyn uživatele 2026-12-02 ~17:00 (motokára v Blenderu, lak z race_game, spawn na dráze, přístup výtahem); trať je [[workshop-kart-track]] (WI-078), hra WI-079.

## Jak postavit a ověřit
- Build: `"D:\Program Files\Blender Foundation\Blender 5.2\blender.exe" --factory-startup -b --python tools/assets/blender/kart_model.py -- --out <dir> [--render <dir>] [--verify]` (TEMP na D:, PD-007; cesty skript `.resolve()`-uje — relativní cesta v Blenderu jednou zapsala na C:).
- Determinismus: exportér glTF není bajtově stabilní (pořadí indexů); `normalize_glb_bytes()` zaokrouhlí na 1e-6, setřídí trojúhelníky a přebalí JSON se `sort_keys`. Review WI-077: 2 běhy + commit = stejný SHA-256 `97b22345…`.
- Kontrola: `python -X utf8 tools/car-asset/validate_variant.py --car whatif-kart` (registrace v `build_car.py` `BLENDER_CARS`); parametrický test `tools/assets/blender/test_kart_model.py` (bez `bpy`; zatím mimo `scripts/test.ps1`, follow-up).

## Parametry (orientační, nezměřené)
- Délka 1,833 m, šířka 1,280 m, rozvor 1,050 m, rozchod 1,040 m, kola r 0,135 m (přední šíře 0,125, zadní 0,195). LOD0 11 608 / LOD1 4 900 / LOD2 2 364 tris; rozpočet na UHD nezměřen.
- `vehicle.json`: 160 kg s jezdcem, `suspensionRestLengthM 0.14` (aby pružina ArcadeU2 nesla, `attachmentBody.y = r + rest`), zadní náhon, řízená přední, `maxSteerAngleRad 0.45`. `handling.default.json` = 1 převod, brzdy jen vzadu, vše „placeholder, nezměřeno“; WI-079 smí ladit jen tento soubor.
- Materiálové sloty podle jmen race_game: `body_paint` (lak, Unity smoothness 0,55 z `GameBuilder.cs:132`), `trim_dark`, `tire`, `rim`, `seat`, `chrome`, `number_plate` (bez loga).
- `steering_wheel`: pivot na ose sloupku, lokální +Z = osa sloupku → točit kolem lokální Z.

## Ve hře (WI-079)
- Import `engine-unity/WhatIf/Assets/Models/whatif-kart/` přes `WorkshopBuilder.cs` (stejně jako `nr-placeholder-car`), prefab `Assets/Prefabs/WhatIfKart.prefab`; slot `body_paint` → `Assets/Materials/Car/body_paint.mat` (URP Lit, lak z race_game), nic z KN5 (D-045).
- Most `Assets/Scripts/WorkshopKart/WorkshopKartBridge.cs` (Assembly-CSharp; rozhraní `Workshop/IKartHost.cs`): spawn v `pitBox` trati [[workshop-kart-track]] přes `VehicleData` + stávající plugin `arcade-u2`, kontrola rozvoru/rozchodu do 1 mm (log `WORKSHOP KART geoCheck`). `WorkshopKartVisuals.cs` točí kola a volant.
- Ovládání: **F** nasednout/vystoupit do ~2 m (E = řazení `shiftUp` v `input.default.json`), WASD/šipky, R reset, C kamera; HUD podle režimu.
- Kamera: vlastní `CameraSettings` motokáry (chase/freeLook offset y 1,3 / z −3,2, `lookAtHeight` 0,45 — návrh, nezměřeno); `camera.default.json` je pro auto 4,5 m (Rework 1).
- Výsledkový test: `run-lab.ps1 -Mode reality2 -Upstream none -Oracle tools/whatif-workshop/oracle/kart-drive.json` (výtah → box → F → `hold W` → `kartDistance>=50` po ose trati → `kartOnScreen=true`), mutant `kart-enter-ignored` FAIL; lab [[workshop-qa-lab]]. Review `agent_pool/shared/reviews/WI-079.md`.
- **Autopilot a kamera (WI-082):** `WorkshopKartBridge.SetAutopilot` — pure-pursuit po `centerlineX/Z` trati [[workshop-kart-track]], bod 6–8 m před motokárou (`AutopilotLookaheadMinM/MaxM`, návrh, nezměřeno), nejbližší index osy hledá jen v okně ±20 m kolem posledního (trať se kříží sama se sebou X1–X3). Zapíná ho jen oracle krok `kartAutopilot`, hráč ne. Kamera motokáry: kolizní sféra 0,05 m místo 0,35 m (`CameraRig` je jen ke čtení a castuje proti všemu kromě vrstvy Car — výchozí sféra se u nízké bariéry vedle motokáry dotkla a vytáhla kameru nad ni); `camera.default.json` se čte jednou (`_kartCam`). Kolo celé trati v2: `oracle/kart-lap.json`, review `agent_pool/shared/reviews/WI-082.md`.

## Souvislosti
- Unity základ jízdy: [[what-if-unity-vehicle-base]]. Původ a licence: `PROVENANCE.json` (`origin original`, `third_party_inputs: []`, žádný KN5 — D-045).
- Vzhled: rendery v `agent_pool/agents/claude/outbox/wi077/`; konečný verdikt dá uživatel při jízdě (po WI-079).
