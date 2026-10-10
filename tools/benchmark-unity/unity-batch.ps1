# Runs one Unity editor batch method on the benchmark project. Usage: unity-batch.ps1 -Method BenchmarkBuilder.Build -Log name [-ExtraArgs ...]
param([Parameter(Mandatory)][string]$Method, [Parameter(Mandatory)][string]$Log, [string[]]$ExtraArgs = @())
. "$PSScriptRoot/env-d.ps1"
$root = (Resolve-Path "$PSScriptRoot/../..").Path
New-Item -ItemType Directory -Force "$root/artifacts/rg011/logs" | Out-Null
$a = @('-batchmode', '-nographics', '-projectPath', "$root/engine-unity/BenchmarkPlayer", '-executeMethod', $Method, '-logFile', "$root/artifacts/rg011/logs/$Log.log") + $ExtraArgs
$p = Start-Process $script:UnityExe -ArgumentList $a -PassThru -Wait
"unity batch $Method exit=$($p.ExitCode)"
exit $p.ExitCode
