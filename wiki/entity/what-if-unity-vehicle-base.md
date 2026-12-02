---
type: entity
sources:
  - WhatIf.sln
  - scripts/test.ps1
  - scripts/verify-hygiene.ps1
  - tools/game-unity/compile-check.ps1
  - tools/whatif-workshop/sync-workshop-dll.ps1
  - tools/whatif-workshop/env.ps1
  - tools/camera-unity/env.ps1
  - src/NightRacer.Physics.Sdk/NightRacer.Physics.Sdk.csproj
  - src/NightRacer.Racing/NightRacer.Racing.csproj
  - src/NightRacer.Streaming/NightRacer.Streaming.csproj
  - src/NightRacer.Audio/NightRacer.Audio.csproj
  - src/NightRacer.Nitro/NightRacer.Nitro.csproj
  - src/NightRacer.Smoke/NightRacer.Smoke.csproj
  - engine-unity/WhatIf/Packages/manifest.json
  - engine-unity/WhatIf/.gitignore
  - agent_pool/shared/reviews/WI-027.md
  - agent_pool/shared/reviews/WI-035.md
updated: 2026-11-27
status: implemented
aliases:
  - unity základ
  - WhatIf unity
  - NightRacer knihovny
  - RG-237 import
  - vehicle základ
  - compile-check
---

# Unity a vozidlový základ What If (import RG-237 / WI-027)

Importováno z `race_game` (`RG-237`) v `WI-027` (`agent_pool/shared/reviews/WI-027.md`) s čistou historií bez `kn5|Kn5|ac_|car-profile`. Spolu s [[what-if-planet-engine]] a [[workshop]] tvoří základ klienta v `engine-unity/WhatIf` a sdílených knihoven. Viz [[what-if-project]].

## Složky a projekty
- **Unity projekt (`engine-unity/WhatIf/`):** `Assets/Scripts/{Audio,Camera,Flight,GraphicsLab,Hud,Input,Physics,Planet,Player,Racing,Runtime,Streaming,Workshop,World}`, `Packages/manifest.json` (URP `17.3.0`, `gltfast`). Bez `Assets/Resources/scene.meta` (odstraněno v WI-027). `engine-unity/WhatIf/.gitignore` (`WI-035`) ignoruje Unity editorem/buildem generované složky (`[Ll]ibrary/`, `[Uu]ser[Ss]ettings/`, `[Tt]emp/`, `[Oo]bj/`, `[Bb]uild/`, `[Bb]uilds/`, `[Ll]ogs/`, `.utmp/`) při zachování výjimky `!Assets/StreamingAssets/Settings/`.
- **Knihovny a testy (`src/NightRacer.*/`, `tests/NightRacer.*/`, `WhatIf.sln`):** `Audio`, `Nitro`, `Racing`, `Smoke`, `Streaming` a `Physics.{Harness,PluginHost,PluginManifest,Plugins.*,PluginTool,Sdk,StepTiming}` + `tools/racing/cli/NightRacer.Racing.Cli.csproj` a `tools/graphics-lab/tests`.
- **Fixture a assety:** 4 vstupní fixture fyziky v `tools/physics-harness/fixtures/`, schémata `schemas/{physics,plugin}/`, audio banka `assets/original/sound/nrv6/nrv6.bank` (5,49 MB, výjimka v `scripts/verify-hygiene.ps1` pro `assets/original/<id>/*` s `PROVENANCE.json` do 10 MB).

- **Motokára:** původní balíček `assets/original/whatif-kart` (WI-077) ve stejném kontraktu jako `nr-placeholder-car`: [[whatif-kart]].

## Nástroje a brány
- **Kompilace Unity C# bez Unity editoru:** `tools/game-unity/compile-check.ps1` (výchozí projekt `engine-unity/WhatIf`, vyžaduje `-ScriptAssemblies`, např. z `race_game-worktrees/claude-RG-237/engine-unity/NightRacer/Library/ScriptAssemblies`). Ověřeno 4× (`0 error(s)`): plná, `-Retail`, `-Exclude 'Kn5/**,...'` a `-Exclude -Retail`.
- **Lokální DLL Dílny:** `tools/whatif-workshop/sync-workshop-dll.ps1` sestavuje přímo `src/WhatIf.Workshop/WhatIf.Workshop.csproj` do `Assets/Plugins`.
- **Testy a hygiena:** `scripts/test.ps1` spouští `37` runnerů (`WhatIf.*`, `NightRacer.*`, `GraphicsLab.Tests`, `tools/assets/test_*.py` bez `-I`, `tools/worldgen`, `tools/knowledge`, `agent_pool/scripts`, `cargo-test`), `NightRacer.Physics.PluginHost.Tests` a `GraphicsLab.Tests` mají `Outside = $true`.
