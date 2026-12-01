# Manual test launcher (WI-015, since WI-055 a thin alias of run-lab.ps1). Old parameters stay: -Port = server port, -Floor, -WhatIfRepo = repo
# whose server/data/client are used (default: the what_if main checkout, as before). Everything else (Reality 1 modules, upstream, logs in
# artifacts/workshop-lab/runs/<runId>) comes from run-lab.ps1; extra run-lab parameters pass through, e.g. -Upstream viz or -DryRun.
# Usage: run-manual.ps1 [-Port 5280] [-Floor 0] [-WhatIfRepo D:/workspace/what_if] [-Mode reality1|reality2] [-Upstream zonio|viz|mock|none] [-DryRun]
param(
    [int]$Port = 5280,
    [int]$Floor = 0,
    [string]$WhatIfRepo = 'D:/workspace/what_if',
    [ValidateSet('reality1', 'reality2')][string]$Mode = 'reality1',
    [ValidateSet('zonio', 'viz', 'mock', 'none')][string]$Upstream = 'zonio',
    [switch]$DryRun
)
$lab = Join-Path $PSScriptRoot 'run-lab.ps1'
$repo = (Resolve-Path $WhatIfRepo).Path
$a = @('-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', $lab, '-RepoRoot', $repo, '-ServerPort', "$Port", '-Floor', "$Floor", '-Mode', $Mode, '-Upstream', $Upstream, '-Windowed')
if ($DryRun) { $a += '-DryRun' }
& powershell @a
exit $LASTEXITCODE
