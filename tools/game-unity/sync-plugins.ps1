# Builds the first-party plugins (Dummy, TestRig, ArcadeU2, SimLite; Release, netstandard2.1) and copies the DLLs into the game project's Assets/Plugins.
# Only their .meta files (fixed GUIDs) are committed; the .dll is forbidden by the hygiene rules and git-ignored.
# TEMPORARY SEAM (RG-023): these compile-time copies exist only until RG-022 loads plugins from plugin.json folders at runtime.
# RG-022 must remove them so that two identities of the same assembly never coexist in the player.
. "$PSScriptRoot/env.ps1"
$dst = Join-Path $script:Project 'Assets/Plugins'
New-Item -ItemType Directory -Force $dst | Out-Null
foreach ($name in 'NightRacer.Physics.Plugins.Dummy', 'NightRacer.Physics.Plugins.TestRig', 'NightRacer.Physics.Plugins.ArcadeU2', 'NightRacer.Physics.Plugins.SimLite') {
    $out = Join-Path $script:Art "plugins/$name"
    & dotnet build (Join-Path $script:Root "src/$name/$name.csproj") -c Release -o $out --nologo -v q
    if ($LASTEXITCODE -ne 0) { throw "dotnet build failed for $name ($LASTEXITCODE)" }
    Copy-Item (Join-Path $out "$name.dll") $dst -Force
    $h = (Get-FileHash (Join-Path $dst "$name.dll") -Algorithm SHA256).Hash.ToLower()
    "synced $name.dll sha256=$h"
}
