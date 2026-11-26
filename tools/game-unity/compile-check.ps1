# Compile-checks engine-unity/NightRacer/Assets/Scripts with plain dotnet, WITHOUT a Unity process (no notebook slot, no Library import).
# Catches C# errors in ~10 s before a Unity build; it does not check runtime behaviour, Assets/Editor scripts, shaders or serialization.
# Usage (from any worktree):  powershell -NoProfile -ExecutionPolicy Bypass -File tools/game-unity/compile-check.ps1 [-Retail] [-ScriptAssemblies <dir>] [-Exclude <glob>...]
# Output: only the distinct "error CS" lines + a summary; exit 0 = no errors. Scratch project + DLLs live in D:/workspace/dev-cache/compile-check/<worktree>.
# Origin: RG-105 worker remark (2026-10-29) - every agent rebuilt a scratch csproj by hand (memory recipe, RG-032/044/071/081), RG-105's copy landed in C: TEMP.
param(
    [switch]$Retail,              # also define NIGHTRACER_RETAIL (the shipped-player branch of #if !NIGHTRACER_RETAIL)
    [string]$ScriptAssemblies,    # Unity Library/ScriptAssemblies with URP/glTFast/TextMeshPro DLLs; default: own Library, else newest sibling worktree
    [string[]]$Exclude = @()      # globs relative to Assets/Scripts to exclude (RG-237: verify compilation without KN5); uses a separate work suffix
)
$ErrorActionPreference = 'Stop'
# Only the D: cache/TEMP settings; deliberately NOT env.ps1, which takes the notebook slot (this runs no Unity).
. "$PSScriptRoot/../benchmark-unity/env-d.ps1"
$root = (Resolve-Path "$PSScriptRoot/../..").Path
$project = Join-Path $root 'engine-unity/NightRacer'
$unityManaged = 'D:/Program Files/Unity/Hub/Editor/6000.3.26f1/Editor/Data/Managed'   # ADR-020 pinned editor
$workLeaf = (Split-Path $root -Leaf) + $(if ($Exclude.Count -gt 0) { '-excluded' } else { '' })
$work = Join-Path 'D:/workspace/dev-cache/compile-check' $workLeaf
$plug = Join-Path $work 'plug'
New-Item -ItemType Directory -Force $plug | Out-Null

# Package assemblies (URP, glTFast, TextMeshPro, ...) exist only after a Unity import; any worktree on the same manifest serves.
if (-not $ScriptAssemblies) {
    $marker = 'Unity.RenderPipelines.Universal.Runtime.dll'
    $own = Join-Path $project 'Library/ScriptAssemblies'
    if (Test-Path (Join-Path $own $marker)) { $ScriptAssemblies = $own }
    else {
        $trees = & git -C $root worktree list --porcelain | Where-Object { $_ -like 'worktree *' } | ForEach-Object { $_.Substring(9) }
        $hit = $trees | ForEach-Object { Join-Path $_ 'engine-unity/NightRacer/Library/ScriptAssemblies' } |
            Where-Object { Test-Path (Join-Path $_ $marker) } | Sort-Object { (Get-Item (Join-Path $_ $marker)).LastWriteTime } -Descending | Select-Object -First 1
        if (-not $hit) { throw "no Library/ScriptAssemblies with $marker found; pass -ScriptAssemblies <dir>" }
        $ScriptAssemblies = $hit
    }
}

# First-party DLLs: exactly the set compiled into the game (Assets/Plugins/*.dll.meta), so a new assembly is never missed.
$names = Get-ChildItem (Join-Path $project 'Assets/Plugins') -Filter '*.dll.meta' | ForEach-Object { $_.Name -replace '\.dll\.meta$', '' }
Get-ChildItem $plug -Filter '*.dll' -ErrorAction SilentlyContinue | Where-Object { $names -notcontains $_.BaseName } | ForEach-Object { Remove-Item $_.FullName -Force }
foreach ($name in $names) {
    $csproj = Join-Path $root "src/$name/$name.csproj"
    if (-not (Test-Path $csproj)) {
        # External dependency (WhatIf.Workshop from the what_if tag, WI-015): no source here, use the synced DLL.
        $synced = Join-Path $project "Assets/Plugins/$name.dll"
        if (Test-Path $synced) { Copy-Item $synced $plug -Force; continue }
        throw "Assets/Plugins/$name.dll.meta has no src/$name/$name.csproj and no synced $name.dll (run tools/game-unity/sync-sdk.ps1)"
    }
    $log = & dotnet build $csproj -c Release -o $plug --nologo -v q 2>&1
    if ($LASTEXITCODE -ne 0) { $log | Select-String 'error' | Select-Object -Unique | ForEach-Object { $_.Line }; throw "dotnet build failed for $name" }
}

$runtimeRefs = Get-ChildItem $ScriptAssemblies -Filter '*.dll' | Where-Object { $_.Name -notmatch 'Editor|CodeGen|TestRunner|PerformanceTesting|Documentation|^Assembly-CSharp' }
$defines = 'ENABLE_MONO;UNITY_STANDALONE_WIN;UNITY_STANDALONE;UNITY_6000_3_OR_NEWER'
if ($Retail) { $defines += ';NIGHTRACER_RETAIL' }
$refs = @("$unityManaged/UnityEngine/UnityEngine.dll", "$unityManaged/UnityEngine/UnityEngine.*Module.dll") + ($runtimeRefs | ForEach-Object { $_.FullName }) + "$plug/*.dll"
$refItems = ($refs | ForEach-Object { "    <ReferencePath Include=`"$($_ -replace '/', '\')`" />" }) -join "`n"
$scripts = (Join-Path $project 'Assets/Scripts') -replace '/', '\'
$excludeItems = @("$scripts\**\Editor\**")
foreach ($raw in $Exclude) {
    foreach ($g in ($raw -split ',')) {
        $norm = ($g.Trim() -replace '/', '\').TrimStart('\')
        if (-not $norm) { continue }
        if ($norm -match '^Assets\\Scripts\\(.+)$') { $norm = $Matches[1] }
        $excludeItems += "$scripts\$norm"
    }
}
$excludeAttr = $excludeItems -join ';'
@"
<Project Sdk="Microsoft.NET.Sdk">
  <!-- generated by tools/game-unity/compile-check.ps1; do not edit -->
  <PropertyGroup>
    <TargetFramework>netstandard2.1</TargetFramework>
    <LangVersion>9.0</LangVersion>
    <EnableDefaultCompileItems>false</EnableDefaultCompileItems>
    <AllowUnsafeBlocks>true</AllowUnsafeBlocks>
    <Nullable>disable</Nullable>
    <GenerateAssemblyInfo>false</GenerateAssemblyInfo>
    <ProduceReferenceAssembly>false</ProduceReferenceAssembly>
    <DefineConstants>$defines</DefineConstants>
    <NoWarn>CS1591;CS0649;CS0414;CS0169;CS0618</NoWarn>
    <OutDir>$($work -replace '/', '\')\out\</OutDir>
  </PropertyGroup>
  <ItemGroup>
    <Compile Include="$scripts\**\*.cs" Exclude="$excludeAttr" />
  </ItemGroup>
  <ItemGroup>
$refItems
  </ItemGroup>
</Project>
"@ | Set-Content -Encoding utf8 (Join-Path $work 'check.csproj')

$log = & dotnet build (Join-Path $work 'check.csproj') --nologo -v q -clp:NoSummary 2>&1
$exit = $LASTEXITCODE
# file(line,col): error CSxxxx: message [project] -> drop the project suffix and the worktree prefix, print each error once
$errors = $log | ForEach-Object { "$_" } | Where-Object { $_ -match 'error CS\d+' } | ForEach-Object { ($_ -replace '\s*\[[^\]]*\]\s*$', '').Replace("$root\", '') } | Select-Object -Unique
$errors
"compile-check: $(@($errors).Count) error(s), dotnet exit $exit, refs from $ScriptAssemblies"
if ($exit -ne 0 -and @($errors).Count -eq 0) { $log | Select-Object -Last 20 }
exit $exit
