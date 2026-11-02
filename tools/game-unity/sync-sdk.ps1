# Builds src/NightRacer.Physics.Sdk and the RG-022 plugin host (NightRacer.Physics.PluginManifest + NightRacer.Physics.PluginHost; Release, netstandard2.1)
# and copies the DLLs into the game project's Assets/Plugins. These ship INSIDE the player; physics plugins never do (they are loaded from
# <player>/Plugins/Physics/<id>/, see package-plugins.ps1). The .dll files are never committed (hygiene rules); only their .meta files with fixed GUIDs are.
. "$PSScriptRoot/env.ps1"
$dst = Join-Path $script:Project 'Assets/Plugins'
New-Item -ItemType Directory -Force $dst | Out-Null
# RG-022: remove stale compile-time plugin copies of older builds (git-ignored), so two identities of one plugin assembly never coexist in a player
Get-ChildItem $dst -Filter 'NightRacer.Physics.Plugins.*' -ErrorAction SilentlyContinue | ForEach-Object { Remove-Item $_.FullName -Force; "removed stale $($_.Name)" }
$out = Join-Path $script:Art 'sdk'
& dotnet build (Join-Path $script:Root 'src/NightRacer.Physics.PluginHost/NightRacer.Physics.PluginHost.csproj') -c Release -o $out --nologo -v q
if ($LASTEXITCODE -ne 0) { throw "dotnet build failed ($LASTEXITCODE)" }
foreach ($name in 'NightRacer.Physics.Sdk', 'NightRacer.Physics.PluginManifest', 'NightRacer.Physics.PluginHost') {
    Copy-Item (Join-Path $out "$name.dll") $dst -Force
    $h = (Get-FileHash (Join-Path $dst "$name.dll") -Algorithm SHA256).Hash.ToLower()
    "synced $name.dll sha256=$h"
}
# RG-041: Assets/Scripts/Kn5 (KN5 test player) compiles in the same game assembly and references NightRacer.Kn5, so the game build needs that DLL too.
$kn5Out = Join-Path $script:Art 'kn5'
& dotnet build (Join-Path $script:Root 'src/NightRacer.Kn5/NightRacer.Kn5.csproj') -c Release -o $kn5Out --nologo -v q
if ($LASTEXITCODE -ne 0) { throw "dotnet build failed for NightRacer.Kn5 ($LASTEXITCODE)" }
Copy-Item (Join-Path $kn5Out 'NightRacer.Kn5.dll') $dst -Force
$h = (Get-FileHash (Join-Path $dst 'NightRacer.Kn5.dll') -Algorithm SHA256).Hash.ToLower()
"synced NightRacer.Kn5.dll sha256=$h"
# RG-027: since RG-044/RG-045 the same game assembly also compiles Assets/Scripts/Streaming and the Kn5 map tools, which reference NightRacer.Streaming and NightRacer.Mods;
# RG-034: Assets/Scripts/Input/NitroDrive references NightRacer.Nitro (integration fix: the game build relied on a copy left by the KN5 sync).
# RG-035: Assets/Scripts/Audio references NightRacer.Audio (FSB5 reader, sample mixer, procedural fallback).
# RG-081: Assets/Scripts/Kn5/CspLights references NightRacer.CspConfig (a fresh worktree failed with CS0234 until the KN5 sync ran, RG-028 follow-up).
# RG-115: Assets/Scripts/Streaming/WorldGenSectorSource references NightRacer.WorldGen (road-graph generator, W4 Unity adapter).
foreach ($name in 'NightRacer.Streaming', 'NightRacer.Mods', 'NightRacer.Nitro', 'NightRacer.Audio', 'NightRacer.CspConfig', 'NightRacer.WorldGen') {
    $o = Join-Path $script:Art "plugins/$name"
    & dotnet build (Join-Path $script:Root "src/$name/$name.csproj") -c Release -o $o --nologo -v q
    if ($LASTEXITCODE -ne 0) { throw "dotnet build failed for $name ($LASTEXITCODE)" }
    Copy-Item (Join-Path $o "$name.dll") $dst -Force
    $h = (Get-FileHash (Join-Path $dst "$name.dll") -Algorithm SHA256).Hash.ToLower()
    "synced $name.dll sha256=$h"
}
