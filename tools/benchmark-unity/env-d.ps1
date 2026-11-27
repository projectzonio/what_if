# Dot-source before any Unity/dotnet call: keeps caches and temp files off the nearly full C: drive (same rule as tools/benchmark-godot/env-d.ps1).
# Windows PowerShell spawned from pwsh/Codex can inherit pwsh's module search order.
# Prefer this host's built-in modules so Get-FileHash is available to fixture checks.
if ($PSVersionTable.PSEdition -eq 'Desktop') {
    $nrWindowsModules = Join-Path $PSHOME 'Modules'
    $env:PSModulePath = $nrWindowsModules + ';' + (($env:PSModulePath -split ';' | Where-Object { $_ -ne $nrWindowsModules }) -join ';')
}
$env:TEMP = 'D:/workspace/dev-cache/tmp'
$env:TMP = 'D:/workspace/dev-cache/tmp'
$env:UPM_CACHE_PATH = 'D:/workspace/dev-cache/upm'
$env:NUGET_PACKAGES = 'D:/workspace/dev-cache/nuget'
$env:DOTNET_CLI_HOME = 'D:/workspace/dev-cache/dotnet-home'
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
$script:UnityExe = 'D:/Program Files/Unity/Hub/Editor/6000.6.5f1/Editor/Unity.exe'
