param(
    [Parameter(Mandatory = $true)]
    [string]$Version,
    [string]$RepoRoot = $PSScriptRoot,
    [string]$Runtime = "win-x64",
    [switch]$AllowDirty,
    [switch]$SkipTests
)

$ErrorActionPreference = "Stop"

if (-not $RepoRoot) {
    $RepoRoot = (Get-Location).Path
}

Push-Location -Path $RepoRoot
try {
    # 1. Sprawdzenie stanu repozytorium git
    if (-not $AllowDirty -and (Get-Command git -ErrorAction SilentlyContinue)) {
        $status = git status --porcelain
        if ($status) {
            throw "Repozytorium ma niezatwierdzone zmiany. Użyj -AllowDirty, aby wymusić build."
        }
    }

    # 2. Build & testy Release
    Write-Host "=== 1. dotnet build (Release) ===" -ForegroundColor Cyan
    dotnet build -c Release
    if ($LASTEXITCODE -ne 0) { throw "dotnet build zakończył się błędem ($LASTEXITCODE)." }

    if (-not $SkipTests) {
        Write-Host "`n=== 2. dotnet test (Release) ===" -ForegroundColor Cyan
        dotnet test -c Release --no-build --verbosity minimal
        if ($LASTEXITCODE -ne 0) { throw "dotnet test zakończył się błędem ($LASTEXITCODE)." }
    }

    # 3. Publish win-x64
    $publishDir = Join-Path -Path $RepoRoot -ChildPath "artifacts\publish\$Runtime"
    $releasesDir = Join-Path -Path $RepoRoot -ChildPath "artifacts\releases"
    if (Test-Path $publishDir) { Remove-Item -Path $publishDir -Recurse -Force }
    New-Item -ItemType Directory -Path $publishDir -Force | Out-Null
    New-Item -ItemType Directory -Path $releasesDir -Force | Out-Null

    Write-Host "`n=== 3. dotnet publish ($Runtime, v$Version) ===" -ForegroundColor Cyan
    dotnet publish "GhostSocket.App\GhostSocket.App.csproj" `
        -c Release `
        -r $Runtime `
        --self-contained true `
        -p:Version=$Version `
        -o $publishDir
    if ($LASTEXITCODE -ne 0) { throw "dotnet publish zakończył się błędem ($LASTEXITCODE)." }

    # 4. Pakowanie Velopack (jeśli vpk jest dostępny)
    $vpk = Get-Command vpk -ErrorAction SilentlyContinue
    if ($vpk) {
        Write-Host "`n=== 4. Velopack pack (v$Version) ===" -ForegroundColor Cyan
        vpk pack `
            --packId GhostSocket `
            --packVersion $Version `
            --packDir $publishDir `
            --mainExe GhostSocket.App.exe `
            --outputDir $releasesDir
        if ($LASTEXITCODE -ne 0) { throw "vpk pack zakończył się błędem ($LASTEXITCODE)." }
        Write-Host "`n[OK] Paczka Velopack gotowa w: $releasesDir" -ForegroundColor Green
    } else {
        Write-Host "`n[INFO] Publish gotowy w: $publishDir" -ForegroundColor Yellow
        Write-Host "[INFO] Aby zbudować instalator Velopack, zainstaluj CLI: dotnet tool install -g vpk" -ForegroundColor Yellow
    }
}
finally {
    Pop-Location
}