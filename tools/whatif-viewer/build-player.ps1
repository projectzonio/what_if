# Builds the What If planet player: sync DLLs + car, WhatIfBuilder.Setup (Assets/Scenes/WhatIf.unity), WhatIfBuilder.Build -> artifacts/whatif/build/WhatIf.exe
# (release Mono player with ONLY that scene), then installs the physics plugins into <BuildOut>/Plugins/Physics (RG-022 packaging step). RG-237 (ADR-042, K8).
# The Unity project folder comes from tools/game-unity/env.ps1 (engine-unity/NightRacer here, engine-unity/WhatIf in the what_if repository).
# Usage: build-player.ps1 [-BuildOut <dir>] [-Force]
# RG-134: Setup + Build in ONE editor launch; skipped when the input key equals <BuildOut>/build-key.json and the exe exists; -Force always builds.
param([string]$BuildOut = '', [switch]$Force)
$gu = "$PSScriptRoot/../game-unity"
. "$gu/env.ps1"
. "$gu/sync-common.ps1"
if (-not $BuildOut) { $BuildOut = Join-Path $script:Root 'artifacts/whatif/build' }
$BuildOut = [IO.Path]::GetFullPath($BuildOut)   # the editor resolves a relative -buildOut against its own working folder
& "$gu/sync-sdk.ps1"; if ($LASTEXITCODE -ne 0) { exit 1 }
& "$gu/sync-car.ps1"; if ($LASTEXITCODE -ne 0) { exit 1 }
$exe = Join-Path $BuildOut 'WhatIf.exe'
$keyArgs = "WhatIfBuilder.SetupAndBuild buildOut=$BuildOut"
$key = Get-BuildInputKey -Project $script:Project -UnityVersion '6000.3.26f1' -Arguments $keyArgs
if (-not $Force -and (Test-BuildSkip -BuildOut $BuildOut -Exe $exe -Key $key)) { }
else {
    & "$gu/unity-batch.ps1" -Method WhatIfBuilder.SetupAndBuild -Log whatif-build -ExtraArgs "-buildOut|$BuildOut"; if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
    # the key is taken AFTER the build: Setup rewrites the scene in Assets, so the next run's pre-build key matches this one when nothing else changed
    Save-BuildKey -BuildOut $BuildOut -Key (Get-BuildInputKey -Project $script:Project -UnityVersion '6000.3.26f1' -Arguments $keyArgs)
}
& "$gu/package-plugins.ps1" -BuildOut $BuildOut -Ids dummy, testrig, arcade-u2, sim-lite, carbon-drift -Clean; exit $LASTEXITCODE
