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
# RG-041: Assets/Scripts/Kn5 (KN5 test player) compiles in the same game assembly and references NightRacer.Kn5, so the game build needs that DLL too.
# RG-237: a library whose src/<name> is not in this repository (the KN5 ones in what_if, ADR-042) is skipped with a line.
if (Test-Path (Join-Path $script:Root 'src/NightRacer.Kn5')) {
    $kn5Out = Join-Path $script:Art 'kn5'
    & dotnet build (Join-Path $script:Root 'src/NightRacer.Kn5/NightRacer.Kn5.csproj') -c Release -o $kn5Out --nologo -v q
    if ($LASTEXITCODE -ne 0) { throw "dotnet build failed for NightRacer.Kn5 ($LASTEXITCODE)" }
    Copy-IfChanged (Join-Path $kn5Out 'NightRacer.Kn5.dll') $dst
} else { 'skipped NightRacer.Kn5 (not in this repository)' }
# RG-027: since RG-044/RG-045 the same game assembly also compiles Assets/Scripts/Streaming and the Kn5 map tools, which reference NightRacer.Streaming and NightRacer.Mods;
# RG-034: Assets/Scripts/Input/NitroDrive references NightRacer.Nitro (integration fix: the game build relied on a copy left by the KN5 sync).
# RG-035: Assets/Scripts/Audio references NightRacer.Audio (FSB5 reader, sample mixer, procedural fallback).
# RG-081: Assets/Scripts/Kn5/CspLights references NightRacer.CspConfig (a fresh worktree failed with CS0234 until the KN5 sync ran, RG-028 follow-up).
# RG-115/237: Assets/Scripts/Streaming/WorldGenSectorSource references WhatIf.WorldGen (road-graph generator, W4 Unity adapter).
# RG-061: Assets/Scripts/Racing (AiDriver, bootstrap) references NightRacer.Racing (route model, RouteDriver).
# RG-179: Assets/Scripts/Planet (What If planet viewer) references WhatIf.Planet + .Surface + .FarLayer + .WorldGen + .Runtime + .Anchors (a clean build failed CS0234 three times when one sync script missed an assembly).
foreach ($name in 'NightRacer.Streaming', 'NightRacer.Mods', 'NightRacer.Nitro', 'NightRacer.Audio', 'NightRacer.CspConfig', 'WhatIf.WorldGen', 'NightRacer.Racing', 'WhatIf.Planet', 'WhatIf.Planet.Surface', 'WhatIf.Planet.FarLayer', 'WhatIf.Planet.WorldGen', 'WhatIf.Planet.Runtime', 'WhatIf.Planet.Anchors') {
    if (-not (Test-Path (Join-Path $script:Root "src/$name"))) { "skipped $name (not in this repository)"; continue }
    $o = Join-Path $script:Art "plugins/$name"
    & dotnet build (Join-Path $script:Root "src/$name/$name.csproj") -c Release -o $o --nologo -v q
    if ($LASTEXITCODE -ne 0) { throw "dotnet build failed for $name ($LASTEXITCODE)" }
    Copy-IfChanged (Join-Path $o "$name.dll") $dst
}
& "$PSScriptRoot/../whatif-workshop/sync-workshop-dll.ps1"   # WI-015: WhatIf.Workshop.dll from the what_if tag in tools/whatif-workshop/WHATIF_REF (Assets/Scripts/Workshop)
