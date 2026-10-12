# Validates one physics plugin folder (or a plugins root) with the same loader the game uses (RG-021 manifest + RG-022 load/identity checks, CoreCLR).
# Usage: validate.ps1 <folder>      Exit code: 0 valid, 1 rejected (the codes are printed), 2 usage error.
param([Parameter(Mandatory = $true)][string]$Folder)
$root = (Resolve-Path "$PSScriptRoot/../..").Path
$out = Join-Path $root 'artifacts/plugin-tool'
& dotnet build (Join-Path $root 'src/NightRacer.Physics.PluginTool/NightRacer.Physics.PluginTool.csproj') -c Release -o $out --nologo -v q | Out-Null
if ($LASTEXITCODE -ne 0) { "dotnet build failed for the plugin CLI ($LASTEXITCODE)"; exit 2 }
& dotnet (Join-Path $out 'NightRacer.Physics.PluginTool.dll') validate $Folder
exit $LASTEXITCODE
