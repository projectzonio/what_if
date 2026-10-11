# Builds src/NightRacer.Physics.Sdk (Release, netstandard2.1) and copies the DLL into the game project's Assets/Plugins.
# The .dll is never committed (hygiene rules); only Assets/Plugins/NightRacer.Physics.Sdk.dll.meta with a fixed GUID is. Game code references SDK types, it does not change the SDK.
. "$PSScriptRoot/env.ps1"
$out = Join-Path $script:Art 'sdk'
& dotnet build (Join-Path $script:Root 'src/NightRacer.Physics.Sdk/NightRacer.Physics.Sdk.csproj') -c Release -o $out --nologo -v q
if ($LASTEXITCODE -ne 0) { throw "dotnet build failed ($LASTEXITCODE)" }
$dst = Join-Path $script:Project 'Assets/Plugins'
New-Item -ItemType Directory -Force $dst | Out-Null
Copy-Item (Join-Path $out 'NightRacer.Physics.Sdk.dll') $dst -Force
$h = (Get-FileHash (Join-Path $dst 'NightRacer.Physics.Sdk.dll') -Algorithm SHA256).Hash.ToLower()
"synced NightRacer.Physics.Sdk.dll sha256=$h"
# RG-041: Assets/Scripts/Kn5 (KN5 test player) compiles in the same game assembly and references NightRacer.Kn5, so the game build needs that DLL too.
$kn5Out = Join-Path $script:Art 'kn5'
& dotnet build (Join-Path $script:Root 'src/NightRacer.Kn5/NightRacer.Kn5.csproj') -c Release -o $kn5Out --nologo -v q
if ($LASTEXITCODE -ne 0) { throw "dotnet build failed for NightRacer.Kn5 ($LASTEXITCODE)" }
Copy-Item (Join-Path $kn5Out 'NightRacer.Kn5.dll') $dst -Force
$h = (Get-FileHash (Join-Path $dst 'NightRacer.Kn5.dll') -Algorithm SHA256).Hash.ToLower()
"synced NightRacer.Kn5.dll sha256=$h"
