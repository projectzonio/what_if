# Runs the harness test runner (also part of scripts/check.ps1 once scripts/test.ps1 lists it). Exit 0 = all passed.
. "$PSScriptRoot/../benchmark-godot/env-d.ps1"
$root = (Resolve-Path (Join-Path $PSScriptRoot '../..')).Path
dotnet run --project (Join-Path $root 'tests/NightRacer.Physics.Harness.Tests') -c Release --nologo
exit $LASTEXITCODE
