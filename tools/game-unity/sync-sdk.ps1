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
