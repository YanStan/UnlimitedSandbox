param([string]$ProjectRoot)

$ErrorActionPreference = 'Stop'
try {
    $source = Join-Path $PSScriptRoot 'Assets'
    if (-not (Test-Path -LiteralPath (Join-Path $source 'Scripts\Mobs\TestMonsterSpawner.cs') -PathType Leaf)) {
        throw 'Extract the entire patch ZIP before running this installer.'
    }

    if (-not $ProjectRoot) {
        Add-Type -AssemblyName System.Windows.Forms
        $dialog = New-Object System.Windows.Forms.FolderBrowserDialog
        $dialog.Description = 'Select the Unlimited UNITY PROJECT folder (contains Assets and ProjectSettings)'
        $dialog.ShowNewFolderButton = $false
        if ($dialog.ShowDialog() -ne [System.Windows.Forms.DialogResult]::OK) { exit 2 }
        $ProjectRoot = $dialog.SelectedPath
    }
    $ProjectRoot = [System.IO.Path]::GetFullPath($ProjectRoot)
    # Selecting the Assets folder itself is accepted, too.
    if ((Split-Path -Path $ProjectRoot -Leaf) -eq 'Assets') {
        $ProjectRoot = Split-Path -Path $ProjectRoot -Parent
    }
    $assets = Join-Path $ProjectRoot 'Assets'
    if (-not (Test-Path -LiteralPath (Join-Path $ProjectRoot 'ProjectSettings\ProjectVersion.txt') -PathType Leaf) -or
        -not (Test-Path -LiteralPath (Join-Path $assets 'Scripts\Mobs\TestMonsterSpawner.cs') -PathType Leaf)) {
        throw "Not the Unlimited Unity project: $ProjectRoot"
    }

    # Check every payload file before touching the project.
    $manifest = Get-Content -LiteralPath (Join-Path $PSScriptRoot 'manifest.json') -Raw | ConvertFrom-Json
    foreach ($item in $manifest.files) {
        $rel = $item.path.Replace('/', '\')
        if (-not $rel.StartsWith('Assets\') -or $rel.Contains('..')) { throw "Invalid manifest path: $rel" }
        $from = Join-Path $PSScriptRoot $rel
        if (-not (Test-Path -LiteralPath $from -PathType Leaf)) { throw "Missing patch file: $rel" }
        if ((Get-FileHash -Algorithm SHA256 -LiteralPath $from).Hash.ToLowerInvariant() -ne $item.sha256) {
            throw "Patch file damaged: $rel"
        }
    }

    Write-Host "Project: $ProjectRoot" -ForegroundColor Cyan
    $answer = Read-Host 'Close Unity before continuing. Type Y to apply the patch'
    if ($answer -notmatch '^(y|Y)$') { exit 2 }
    $backup = Join-Path $env:LOCALAPPDATA ('UnlimitedPatchBackups\TroglodyteV4-' + (Get-Date -Format 'yyyyMMdd-HHmmssfff'))
    $changed = 0
    foreach ($item in $manifest.files) {
        $rel = $item.path.Replace('/', '\')
        $from = Join-Path $PSScriptRoot $rel
        $to = Join-Path $ProjectRoot $rel
        if (Test-Path -LiteralPath $to -PathType Leaf) {
            if ((Get-FileHash -Algorithm SHA256 -LiteralPath $to).Hash.ToLowerInvariant() -eq $item.sha256) { continue }
            $saved = Join-Path $backup $rel
            New-Item -ItemType Directory -Path (Split-Path -Parent $saved) -Force | Out-Null
            Copy-Item -LiteralPath $to -Destination $saved -Force
        }
        New-Item -ItemType Directory -Path (Split-Path -Parent $to) -Force | Out-Null
        Copy-Item -LiteralPath $from -Destination $to -Force
        $changed++
    }

    # Re-read actual installed files, not the copies in the ZIP.
    foreach ($item in $manifest.files) {
        $to = Join-Path $ProjectRoot ($item.path.Replace('/', '\'))
        if ((Get-FileHash -Algorithm SHA256 -LiteralPath $to).Hash.ToLowerInvariant() -ne $item.sha256) {
            throw "Installed file differs from patch: $to"
        }
    }
    $spawner = Join-Path $assets 'Scripts\Mobs\TestMonsterSpawner.cs'
    if (-not (Select-String -LiteralPath $spawner -SimpleMatch 'TroglodyteResource.LoadEntry()' -Quiet)) {
        throw 'The actual spawner is still outdated.'
    }
    $duplicateNames = @('TestMonsterSpawner.cs','MobCatalog.cs','MobCatalogEditor.cs','TroglodyteResource.cs','TestMonster.cs','InspectionGroundAnchor.cs')
    foreach ($n in $duplicateNames) {
        $found = @(Get-ChildItem -LiteralPath $assets -Filter $n -File -Recurse)
        if ($found.Count -gt 1) {
            Write-Host "WARNING: duplicate $n :" -ForegroundColor Yellow
            $found | ForEach-Object { Write-Host $_.FullName }
        }
    }
    Write-Host "SUCCESS: $changed files updated; all $($manifest.files.Count) payload hashes verified." -ForegroundColor Green
    Write-Host "Current spawner: $spawner"
    Write-Host "Model: $(Join-Path $assets 'Resources\Unlimited\TroglodyteNative.glb')"
    if (Test-Path -LiteralPath $backup) { Write-Host "Backup: $backup" }
    Write-Host 'Open the same project in Unity, clear Console, wait for import, then enter Play.'
    exit 0
} catch {
    Write-Host "ERROR: $($_.Exception.Message)" -ForegroundColor Red
    exit 1
}
