param(
    [string]$SourceDir = "",
    [string]$InstallDir = "$env:LOCALAPPDATA\Programs\Pebbles",
    [string]$DataDir = "$env:LOCALAPPDATA\Pebbles",
    [switch]$WhatIf
)

$ErrorActionPreference = "Stop"
$RepoDir = Split-Path -Parent $PSScriptRoot
$Csproj = Join-Path $RepoDir "Pebbles.csproj"
if (-not (Test-Path $Csproj)) { Write-Error "Pebbles.csproj not found in $RepoDir"; exit 1 }

[xml]$projXml = Get-Content $Csproj
$newVerStr = ($projXml.Project.PropertyGroup | Where-Object { $_.Version } | Select-Object -First 1).Version.Trim()
$newVer = [version]$newVerStr

if (-not $SourceDir) {
    $SourceDir = Join-Path $RepoDir "bin\Release\net8.0-windows10.0.19041.0"
}
$newExe = Join-Path $SourceDir "Pebbles.exe"
if (-not (Test-Path $newExe)) {
    Write-Error "Build not found at $newExe. Run 'dotnet build -c Release' first."
    exit 1
}

# 1. Check installed version
$curExe = Join-Path $InstallDir "Pebbles.exe"
$curVer = [version]"0.0.0.0"
if (Test-Path $curExe) {
    $fv = (Get-Item $curExe).VersionInfo.FileVersion
    if ($fv) { $curVer = [version]($fv -replace '\+.*$', '') }
}
if ($newVer -le $curVer) {
    Write-Error "STOP: New version ($newVer) is not higher than installed version ($curVer)."
    exit 2
}

# 2. Check uncommitted changes
$dirty = git -C $RepoDir status --porcelain
if ($dirty) {
    Write-Error "STOP: Uncommitted changes in $RepoDir. Commit or stash before installing."
    exit 3
}

# 3. Check if this folder is the newest branch/worktree
$cbwOut = & $newExe --check-before-work $RepoDir 2>&1
if ($LASTEXITCODE -eq 2 -or ($cbwOut | Select-Object -First 1) -like "STOP*") {
    Write-Error "STOP: $RepoDir is not the newest copy.`n$($cbwOut -join "`n")"
    exit 4
}

$dbPath = Join-Path $DataDir "pebbles.db"
if ($WhatIf) {
    Write-Host "WHATIF: Ready to install Pebbles $newVer (current: $curVer) from $SourceDir to $InstallDir"
    Write-Host "WHATIF: Would backup $dbPath, stop Pebbles, copy files, verify chats/msgs counts, and check the installed runtime."
    exit 0
}

# 4. Checked database backup & counts before
$beforeChats = 0; $beforeMsgs = 0
if (Test-Path $dbPath) {
    $bkDir = Join-Path $DataDir "backups"
    New-Item -ItemType Directory -Path $bkDir -Force | Out-Null
    $bkFile = Join-Path $bkDir ("pebbles_" + (Get-Date -Format "yyyyMMdd_HHmmss") + ".db")
    $pyOut = python -c "
import sqlite3
s = sqlite3.connect(r'$dbPath')
d = sqlite3.connect(r'$bkFile')
s.backup(d)
qc = d.execute('PRAGMA quick_check').fetchone()[0]
c = s.execute('select count(*) from chats where pending=0').fetchone()[0]
m = s.execute('select count(*) from msgs').fetchone()[0]
d.close(); s.close()
assert qc == 'ok', qc
print(f'{c} {m}')
"
    if ($LASTEXITCODE -ne 0) { Write-Error "Database backup/quick_check failed."; exit 5 }
    $parts = $pyOut.Trim().Split(' ')
    $beforeChats = [int]$parts[0]; $beforeMsgs = [int]$parts[1]
    # one full copy is enough when nothing changed, and never more than the 3 newest
    $copies = @(Get-ChildItem $bkDir -Filter "pebbles_*.db" | Sort-Object Name -Descending)
    if ($copies.Count -gt 1 -and $copies[0].Length -eq $copies[1].Length -and (Get-FileHash $copies[0].FullName).Hash -eq (Get-FileHash $copies[1].FullName).Hash) { Remove-Item $copies[1].FullName -Force }
    Get-ChildItem $bkDir -Filter "pebbles_*.db" | Sort-Object Name -Descending | Select-Object -Skip 3 | ForEach-Object { Remove-Item $_.FullName, ($_.FullName + "-wal"), ($_.FullName + "-shm") -Force -ErrorAction SilentlyContinue }
}

# 5. Stop only Pebbles, copy old app as rollback, install new files
Get-Process Pebbles -ErrorAction SilentlyContinue | Where-Object { $_.Path -eq $curExe } | Stop-Process -Force
Start-Sleep -Milliseconds 600

$rollbackDir = Join-Path $env:TEMP ("pebbles_prev_" + (Get-Date -Format "yyyyMMdd_HHmmss"))
if (Test-Path $InstallDir) {
    Copy-Item $InstallDir $rollbackDir -Recurse -Force
}
New-Item -ItemType Directory -Path $InstallDir -Force | Out-Null

try {
    # A leftover standalone host searches for shared frameworks inside InstallDir.
    if (!(Test-Path (Join-Path $SourceDir "hostfxr.dll"))) {
        foreach ($name in "hostfxr.dll","hostpolicy.dll") {
            $oldHost = Join-Path $InstallDir $name
            if (Test-Path -LiteralPath $oldHost -PathType Leaf) {
                Rename-Item -LiteralPath $oldHost -NewName ($name + ".previous-" + [guid]::NewGuid()) -ErrorAction Stop
            }
        }
    }
    $srcFiles = Get-ChildItem $SourceDir -Recurse -File
    foreach ($f in $srcFiles) {
        $rel = $f.FullName.Substring($SourceDir.Length).TrimStart('\')
        $dst = Join-Path $InstallDir $rel
        New-Item -ItemType Directory -Path (Split-Path $dst) -Force | Out-Null
        Copy-Item $f.FullName $dst -Force
    }

    # Verify every copied file exists and matches length
    foreach ($f in $srcFiles) {
        $rel = $f.FullName.Substring($SourceDir.Length).TrimStart('\')
        $dst = Join-Path $InstallDir $rel
        if (-not (Test-Path $dst) -or (Get-Item $dst).Length -ne $f.Length) {
            throw "File verification failed for $rel"
        }
    }

    foreach ($oldPrev in Get-ChildItem $InstallDir -Filter "*.previous-*" -File -ErrorAction SilentlyContinue) {
        Remove-Item -LiteralPath $oldPrev.FullName -Force -ErrorAction SilentlyContinue
    }

    $probe = & $curExe --setup | Out-String
    if ($LASTEXITCODE -ne 0 -or !($probe | ConvertFrom-Json).mcpServers) { throw "Installed runtime check failed" }

    # Verify DB counts did not drop
    if (Test-Path $dbPath) {
        $afterOut = python -c "
import sqlite3
s = sqlite3.connect(r'$dbPath')
c = s.execute('select count(*) from chats where pending=0').fetchone()[0]
m = s.execute('select count(*) from msgs').fetchone()[0]
s.close()
print(f'{c} {m}')
"
        $ap = $afterOut.Trim().Split(' ')
        if ([int]$ap[0] -lt $beforeChats -or [int]$ap[1] -lt $beforeMsgs) {
            throw "Database counts decreased ($beforeChats/$beforeMsgs -> $($ap[0])/$($ap[1]))"
        }
    }
    Write-Host "INSTALLED Pebbles $newVerStr ($($srcFiles.Count) files verified, DB $beforeChats chats / $beforeMsgs msgs)."
}
catch {
    Write-Warning "Install failed: $_. Restoring previous app..."
    if (Test-Path $rollbackDir) {
        Get-ChildItem -LiteralPath $rollbackDir | Copy-Item -Destination $InstallDir -Recurse -Force
    }
    exit 6
}
