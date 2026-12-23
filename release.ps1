param(
    [Parameter(Mandatory = $false)]
    [string]$Version = "",

    [Parameter(Mandatory = $false)]
    [string]$Notes = "Sync source changes, build portable EXE and ZIP release"
)

$ErrorActionPreference = "Stop"

$RepoRoot = $PSScriptRoot
if ([string]::IsNullOrWhiteSpace($RepoRoot)) {
    $RepoRoot = "D:\Projekty\GhostSocket-Windows"
}
Set-Location $RepoRoot

$ProjPath = Join-Path $RepoRoot "GhostSocket.App\GhostSocket.App.csproj"
$PublishDir = Join-Path $RepoRoot "publish\win-x64"

if (-not (Test-Path $ProjPath)) {
    throw "Nie znaleziono pliku projektu: $ProjPath"
}

# 1. Sprawdzenie GitHub CLI (gh)
if (-not (Get-Command gh -ErrorAction SilentlyContinue)) {
    throw "Brak GitHub CLI (gh). Zainstaluj: winget install --id GitHub.cli"
}
gh auth status | Out-Null

# 2. Ustalenie wersji (jeśli nie podano, podbija ostatni tag vX.Y.Z o +1 w patch)
if ([string]::IsNullOrWhiteSpace($Version)) {
    $latestTag = git tag --sort=-creatordate | Select-Object -First 1
    if ($latestTag -match '^v?(\d+)\.(\d+)\.(\d+)$') {
        $major = [int]$Matches[1]
        $minor = [int]$Matches[2]
        $patch = [int]$Matches[3] + 1
        $Version = "$major.$minor.$patch"
    } else {
        $Version = "2.2.3"
    }
}
$Tag = if ($Version.StartsWith("v")) { $Version } else { "v$Version" }
$CleanVer = $Tag.TrimStart("v")

Write-Host "=== GhostSocket-Windows Release: $Tag ===" -ForegroundColor Cyan

# 3. Upewnij się, że publish/ jest w .gitignore
if (-not (Test-Path ".gitignore") -or -not ((Get-Content ".gitignore" -Raw) -match '(?m)^publish/?$')) {
    Add-Content -Path ".gitignore" -Value "`npublish/"
}

# 4. Synchronizacja kodu z GitHubem (bez binarek z publish/)
git add -A
$status = git status --porcelain
if (-not [string]::IsNullOrWhiteSpace($status)) {
    git commit -m "Release $Tag - $Notes"
}
git push origin main

# 5. Budowanie Release win-x64 (self-contained single-file)
Write-Host "`n=== Budowanie GhostSocket.App.exe ($Tag) ===" -ForegroundColor Cyan
if (Test-Path $PublishDir) {
    Remove-Item -Recurse -Force $PublishDir
}

dotnet publish $ProjPath `
    -c Release `
    -r win-x64 `
    --self-contained true `
    -p:PublishSingleFile=true `
    -p:IncludeNativeLibrariesForSelfExtract=true `
    -p:Version=$CleanVer `
    -o $PublishDir

if ($LASTEXITCODE -ne 0) {
    throw "dotnet publish zakończył się błędem."
}

$ExePath = Join-Path $PublishDir "GhostSocket.App.exe"
if (-not (Test-Path $ExePath)) {
    throw "Nie znaleziono zbudowanego pliku: $ExePath"
}

# 6. Pakowanie do ZIP (portable)
$ZipName = "GhostSocket-Windows-$Tag-win-x64-portable.zip"
$ZipPath = Join-Path $RepoRoot "publish\$ZipName"
if (Test-Path $ZipPath) {
    Remove-Item -Force $ZipPath
}
Write-Host "`n=== Pakowanie $ZipName ===" -ForegroundColor Cyan
Compress-Archive -Path "$PublishDir\*" -DestinationPath $ZipPath -Force

# 7. Tag i publikacja na GitHub Releases (EXE + ZIP)
Write-Host "`n=== Publikacja tagu $Tag i Release na GitHubie ===" -ForegroundColor Cyan
$tagExists = git tag -l $Tag
if ([string]::IsNullOrWhiteSpace($tagExists)) {
    git tag $Tag
    git push origin $Tag
} else {
    git push origin $Tag --force
}

$releaseExists = $false
try {
    gh release view $Tag | Out-Null
    $releaseExists = $true
} catch {
    $releaseExists = $false
}

if ($releaseExists) {
    gh release upload $Tag $ExePath $ZipPath --clobber
} else {
    gh release create $Tag $ExePath $ZipPath --title "GhostSocket $Tag" --notes $Notes
}

Write-Host "`nOK: Wydanie $Tag opublikowane na GitHubie wraz z EXE i ZIP!" -ForegroundColor Green
