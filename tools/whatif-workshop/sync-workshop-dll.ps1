# WI-015 / WI-027: builds WhatIf.Workshop.dll from local src/WhatIf.Workshop and copies it into Assets/Plugins.
# The .dll is git-ignored; only Assets/Plugins/WhatIf.Workshop.dll.meta (fixed GUID) is committed. Called by tools/game-unity/sync-sdk.ps1.
. "$PSScriptRoot/../game-unity/env.ps1"
. "$PSScriptRoot/../game-unity/sync-common.ps1"
$csproj = Join-Path $script:Root 'src/WhatIf.Workshop/WhatIf.Workshop.csproj'
$out = Join-Path $script:Art 'plugins/WhatIf.Workshop'
& dotnet build $csproj -c Release -o $out --nologo -v q
if ($LASTEXITCODE -ne 0) { throw "dotnet build failed for WhatIf.Workshop ($LASTEXITCODE)" }
$dst = Join-Path $script:Project 'Assets/Plugins'
New-Item -ItemType Directory -Force $dst | Out-Null
"WhatIf.Workshop local build from $csproj"
Copy-IfChanged (Join-Path $out 'WhatIf.Workshop.dll') $dst
