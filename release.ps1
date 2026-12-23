$ErrorActionPreference = "Stop"

$RepoRoot    = Split-Path -Parent $MyInvocation.MyCommand.Path
$AppDir      = Join-Path $RepoRoot "GhostSocket.App"
$CsprojPath  = Join-Path $AppDir "GhostSocket.App.csproj"
$Artifacts   = Join-Path $RepoRoot "artifacts"
$PublishDir  = Join-Path $Artifacts "publish-win-x64"
$VpkDir      = Join-Path $Artifacts "velopack-releases"

# 1. Odczyt aktualnej wersji z .csproj i pytanie uzytkownika
$csproj = Get-Content $CsprojPath -Raw
$currentVersion = if ($csproj -match '<Version>([^<]+)</Version>') { $Matches[1].Trim() } else { "1.0.0" }

Write-Host "`n=== GhostSocket-Windows Release ===" -ForegroundColor Cyan
Write-Host "Aktualna wersja w csproj: $currentVersion" -ForegroundColor Yellow

$newVersion = Read-Host "Podaj numer wersji do wydania (ENTER = zostaw $currentVersion)"
if ([string]::IsNullOrWhiteSpace($newVersion)) {
    $newVersion = $currentVersion
}
$newVersion = $newVersion.Trim().TrimStart('v', 'V')

if ($newVersion -notmatch '^\d+\.\d+\.\d+$') {
    Write-Host "BLAD: Wersja musi miec format X.Y.Z (np. 2.2.2 lub 2.2.3)" -ForegroundColor Red
    exit 1
}

# 2. Aktualizacja wersji w GhostSocket.App.csproj
$csproj = $csproj -replace '<Version>[^<]+</Version>', "<Version>$newVersion</Version>"
$csproj = $csproj -replace '<AssemblyVersion>[^<]+</AssemblyVersion>', "<AssemblyVersion>$newVersion.0</AssemblyVersion>"
$csproj = $csproj -replace '<FileVersion>[^<]+</FileVersion>', "<FileVersion>$newVersion.0</FileVersion>"
Set-Content -Path $CsprojPath -Value $csproj -NoNewline
Write-Host "OK: Ustawiono wersje $newVersion w GhostSocket.App.csproj" -ForegroundColor Green

# 3. Czyszczenie i publikacja portable ZIP
if (Test-Path $PublishDir) { Remove-Item $PublishDir -Recurse -Force }
if (Test-Path $VpkDir)     { Remove-Item $VpkDir -Recurse -Force }
New-Item -ItemType Directory -Path $Artifacts -Force | Out-Null

$ZipPath = Join-Path $Artifacts "GhostSocket-Windows-v$newVersion-win-x64-portable.zip"
if (Test-Path $ZipPath) { Remove-Item $ZipPath -Force }

Write-Host "`n[1/4] Publikowanie wersji portable (self-contained win-x64)..." -ForegroundColor Cyan
dotnet publish $CsprojPath `
    -c Release `
    -r win-x64 `
    --self-contained true `
    -p:PublishSingleFile=false `
    -p:DebugType=none `
    -p:DebugSymbols=false `
    -o $PublishDir

if ($LASTEXITCODE -ne 0) {
    Write-Host "BLAD: dotnet publish nie powiodlo sie." -ForegroundColor Red
    exit $LASTEXITCODE
}

Write-Host "[2/4] Pakowanie archiwum ZIP..." -ForegroundColor Cyan
Compress-Archive -Path "$PublishDir\*" -DestinationPath $ZipPath -CompressionLevel Optimal
Write-Host "OK: $ZipPath" -ForegroundColor Green

# 4. Instalator Velopack (Setup.exe) z --runtime win-x64
$releaseAssets = @($ZipPath)
$vpkCmd = Get-Command vpk -ErrorAction SilentlyContinue
if ($vpkCmd) {
    Write-Host "[3/4] Budowanie instalatora Velopack (win-x64)..." -ForegroundColor Cyan
    New-Item -ItemType Directory -Path $VpkDir -Force | Out-Null
    vpk pack `
        --packId "GhostSocket" `
        --packVersion $newVersion `
        --packDir $PublishDir `
        --mainExe "GhostSocket.App.exe" `
        --packTitle "GhostSocket" `
        --runtime win-x64 `
        --outputDir $VpkDir

    if ($LASTEXITCODE -eq 0) {
        $setupFiles = Get-ChildItem -Path $VpkDir -Filter "*Setup.exe" -File
        foreach ($sf in $setupFiles) {
            $releaseAssets += $sf.FullName
            Write-Host "OK: $($sf.FullName)" -ForegroundColor Green
        }
    } else {
        Write-Host "UWAGA: vpk pack zwrocil blad - w Release trafi samo archiwum ZIP." -ForegroundColor Yellow
    }
} else {
    Write-Host "[3/4] Pominieto instalator Setup.exe (brak 'vpk' w PATH)." -ForegroundColor Yellow
}

# 5. Git commit, tag, push i GitHub Release
Write-Host "`n[4/4] Git commit, tag v$newVersion i publikacja na GitHubie..." -ForegroundColor Cyan
git -C $RepoRoot add -A
git -C $RepoRoot reset -- artifacts/

$hasChanges = (git -C $RepoRoot status --porcelain)
if ($hasChanges) {
    git -C $RepoRoot commit -m "Release v$newVersion"
}

git -C $RepoRoot tag -f "v$newVersion"
git -C $RepoRoot push origin main
git -C $RepoRoot push origin "v$newVersion" --force

$ghCmd = Get-Command gh -ErrorAction SilentlyContinue
if ($ghCmd) {
    $tagExists = $false
    try {
        gh release view "v$newVersion" --repo aysman/GhostSocket-Windows 2>$null | Out-Null
        if ($LASTEXITCODE -eq 0) { $tagExists = $true }
    } catch {}

    if ($tagExists) {
        gh release upload "v$newVersion" @releaseAssets --clobber --repo aysman/GhostSocket-Windows
        Write-Host "`nOK: Zaktualizowano pliki w istniejacym Release v$newVersion!" -ForegroundColor Green
    } else {
        gh release create "v$newVersion" @releaseAssets `
            --title "GhostSocket v$newVersion" `
            --generate-notes `
            --repo aysman/GhostSocket-Windows
        Write-Host "`nOK: Utworzono nowy Release v$newVersion na GitHubie!" -ForegroundColor Green
    }
} else {
    Write-Host "UWAGA: Brak 'gh' CLI. Pliki do recznego wrzucenia:" -ForegroundColor Yellow
    $releaseAssets | ForEach-Object { Write-Host "  - $_" }
}