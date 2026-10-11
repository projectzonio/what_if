# Runs one Unity editor batch method on the game project (Unity 6000.3.26f1).
# Usage: unity-batch.ps1 -Method CameraBuilder.Setup -Log camera-setup [-ExtraArgs 'a|b']   (extra args pipe-separated)
param([Parameter(Mandatory)][string]$Method, [Parameter(Mandatory)][string]$Log, [string]$ExtraArgs = '')
. "$PSScriptRoot/env.ps1"
& "$PSScriptRoot/../game-unity/sync-models.ps1"   # Unity deletes the committed .glb.meta of a model that is not synced
$a = @('-batchmode', '-nographics', '-projectPath', $script:Project, '-executeMethod', $Method, '-logFile', "$script:Art/logs/$Log.log") + @($ExtraArgs -split '\|' | Where-Object { $_ })
$p = Start-Process $script:UnityExe -ArgumentList $a -PassThru -Wait
"unity batch $Method exit=$($p.ExitCode)"
exit $p.ExitCode
