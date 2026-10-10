# One-time: creates the empty Unity 6000.3.26f1 project shell with `-createProject`, then installs the committed curated manifest.
# The committed files (Assets/Editor, Packages/manifest.json, ProjectSettings) are the result; this script exists so the creation is reproducible.
. "$PSScriptRoot/env.ps1"
if (Test-Path "$script:Project/ProjectSettings/ProjectVersion.txt") { "project already exists: $script:Project"; exit 0 }
$p = Start-Process $script:UnityExe -ArgumentList @('-batchmode', '-nographics', '-quit', '-createProject', $script:Project, '-logFile', "$script:Art/logs/create-project.log") -PassThru -Wait
"createProject exit=$($p.ExitCode)"
exit $p.ExitCode
