# Copies every model whose .glb.meta is committed under Assets/Models/<name>/ from assets/original/<name>/ before Unity opens the project.
# Unity deletes a .meta whose asset is missing, so a worktree without the synced (git-ignored) .glb lost benchmark-playground.glb.meta on every Setup
# (reviews RG-036, RG-041). Called by the unity-batch.ps1 of game-unity, camera-unity and kn5-unity; copies only missing or changed files.
. "$PSScriptRoot/env.ps1"
$models = Join-Path $script:Project 'Assets/Models'
foreach ($meta in Get-ChildItem $models -Recurse -Filter '*.glb.meta') {
    $dst = $meta.FullName -replace '\.meta$', ''
    $src = Join-Path $script:Root ("assets/original/{0}/{1}" -f $meta.Directory.Name, [IO.Path]::GetFileName($dst))
    if (-not (Test-Path $src)) { throw "model source missing for $($meta.FullName): $src" }
    if ((Test-Path $dst) -and (Get-FileHash $dst).Hash -eq (Get-FileHash $src).Hash) { continue }
    Copy-Item $src $dst -Force
    "synced model $([IO.Path]::GetFileName($dst))"
}
