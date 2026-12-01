# Builds src/NightRacer.Physics.Sdk and the RG-022 plugin host (NightRacer.Physics.PluginManifest + NightRacer.Physics.PluginHost; Release, netstandard2.1)
# and copies the DLLs into the game project's Assets/Plugins. These ship INSIDE the player; physics plugins never do (they are loaded from
# <player>/Plugins/Physics/<id>/, see package-plugins.ps1). The .dll files are never committed (hygiene rules); only their .meta files with fixed GUIDs are.
. "$PSScriptRoot/env.ps1"
. "$PSScriptRoot/sync-common.ps1"   # RG-134: Copy-IfChanged (copy only when the SHA-256 differs; prints synced / unchanged)
$dst = Join-Path $script:Project 'Assets/Plugins'
New-Item -ItemType Directory -Force $dst | Out-Null
# RG-022: remove stale compile-time plugin copies of older builds (git-ignored), so two identities of one plugin assembly never coexist in a player
foreach ($stale in @('NightRacer.Physics.Plugins.*', 'NightRacer.WorldGen.dll')) { Get-ChildItem $dst -Filter $stale -ErrorAction SilentlyContinue | ForEach-Object { Remove-Item $_.FullName -Force; "removed stale $($_.Name)" } }
$out = Join-Path $script:Art 'sdk'
& dotnet build (Join-Path $script:Root 'src/NightRacer.Physics.PluginHost/NightRacer.Physics.PluginHost.csproj') -c Release -o $out --nologo -v q
if ($LASTEXITCODE -ne 0) { throw "dotnet build failed ($LASTEXITCODE)" }
foreach ($name in 'NightRacer.Physics.Sdk', 'NightRacer.Physics.PluginManifest', 'NightRacer.Physics.PluginHost') {
    Copy-IfChanged (Join-Path $out "$name.dll") $dst
}
# WI-061: the NightRacer-only libraries (NightRacer.Kn5, .Mods, .CspConfig; KN5 is NightRacer only, D-045) are not part of What If and are not synced.
# RG-237: a library whose src/<name> is not in this repository is skipped with a line.
# RG-027: Assets/Scripts/Streaming references NightRacer.Streaming.
# RG-034: Assets/Scripts/Input/NitroDrive references NightRacer.Nitro.
# RG-035: Assets/Scripts/Audio references NightRacer.Audio (FSB5 reader, sample mixer, procedural fallback).
# RG-115/237: Assets/Scripts/Streaming/WorldGenSectorSource references WhatIf.WorldGen (road-graph generator, W4 Unity adapter).
# RG-061: Assets/Scripts/Racing (AiDriver, bootstrap) references NightRacer.Racing (route model, RouteDriver).
# RG-179: Assets/Scripts/Planet (What If planet viewer) references WhatIf.Planet + .Surface + .FarLayer + .WorldGen + .Runtime + .Anchors (a clean build failed CS0234 three times when one sync script missed an assembly).
foreach ($name in 'NightRacer.Streaming', 'NightRacer.Nitro', 'NightRacer.Audio', 'WhatIf.WorldGen', 'NightRacer.Racing', 'WhatIf.Planet', 'WhatIf.Planet.Surface', 'WhatIf.Planet.FarLayer', 'WhatIf.Planet.WorldGen', 'WhatIf.Planet.Runtime', 'WhatIf.Planet.Anchors') {
    if (-not (Test-Path (Join-Path $script:Root "src/$name"))) { "skipped $name (not in this repository)"; continue }
    $o = Join-Path $script:Art "plugins/$name"
    & dotnet build (Join-Path $script:Root "src/$name/$name.csproj") -c Release -o $o --nologo -v q
    if ($LASTEXITCODE -ne 0) { throw "dotnet build failed for $name ($LASTEXITCODE)" }
    Copy-IfChanged (Join-Path $o "$name.dll") $dst
}
& "$PSScriptRoot/../whatif-workshop/sync-workshop-dll.ps1"   # WI-015: WhatIf.Workshop.dll from the what_if tag in tools/whatif-workshop/WHATIF_REF (Assets/Scripts/Workshop)
