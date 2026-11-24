# WI-015: builds WhatIf.Workshop.dll from the what_if repo at the pinned ref (tools/whatif-workshop/WHATIF_REF) and copies it into Assets/Plugins.
# ADR-042 point 6: the dependency goes what_if -> race_game only; the source is read with `git archive` (no checkout, nothing in what_if is touched).
# The .dll is git-ignored; only Assets/Plugins/WhatIf.Workshop.dll.meta (fixed GUID) is committed. Called by tools/game-unity/sync-sdk.ps1.
# Env WHATIF_REPO overrides the what_if main checkout (default D:/workspace/what_if).
. "$PSScriptRoot/../game-unity/env.ps1"
. "$PSScriptRoot/../game-unity/sync-common.ps1"
$ref = (Get-Content (Join-Path $PSScriptRoot 'WHATIF_REF') -Raw).Trim()
$repo = if ($env:WHATIF_REPO) { $env:WHATIF_REPO } else { 'D:/workspace/what_if' }
# outside the repo on purpose: race_game's Directory.Build.props (ArtifactsPath = artifacts/, net8, warnings as errors) would exclude the sources from the default globs (first build produced a 3.5 kB empty DLL)
$work = Join-Path 'D:/workspace/dev-cache/whatif-workshop-src' (Split-Path $script:Root -Leaf)
if (Test-Path $work) { Remove-Item $work -Recurse -Force }
New-Item -ItemType Directory -Force $work | Out-Null
$zip = Join-Path $work 'src.zip'
& git -C $repo archive --format=zip -o $zip $ref 'src/WhatIf.Workshop'
if ($LASTEXITCODE -ne 0) { throw "git archive $ref failed ($LASTEXITCODE); is the tag in $repo ?" }
Expand-Archive $zip -DestinationPath $work -Force
$out = Join-Path $script:Art 'plugins/WhatIf.Workshop'
& dotnet build (Join-Path $work 'src/WhatIf.Workshop/WhatIf.Workshop.csproj') -c Release -o $out --nologo -v q
if ($LASTEXITCODE -ne 0) { throw "dotnet build failed for WhatIf.Workshop@$ref ($LASTEXITCODE)" }
$dst = Join-Path $script:Project 'Assets/Plugins'
New-Item -ItemType Directory -Force $dst | Out-Null
"WhatIf.Workshop ref=$ref commit=$(& git -C $repo rev-parse "$ref^{commit}")"
Copy-IfChanged (Join-Path $out 'WhatIf.Workshop.dll') $dst
