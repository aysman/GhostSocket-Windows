param(
    [Parameter(Position = 0)]
    [string]$NewVerArg = "",

    [switch]$Force
)

$ErrorActionPreference = "Stop"

$ProjectDir   = $PSScriptRoot
if ([string]::IsNullOrWhiteSpace($ProjectDir)) {
    $ProjectDir = "D:\Projekty\GhostSocket-Windows"
}
$ProjPath     = Join-Path $ProjectDir "GhostSocket.App\GhostSocket.App.csproj"
$PublishDir   = Join-Path $ProjectDir "publish\win-x64"
$DistDir      = Join-Path $ProjectDir "dist"
$RepoReleases = "aysman/GhostSocket-Windows"

Set-Location $ProjectDir

# 0a. Ostrzeżenie / blokada przy niezatwierdzonych zmianach w repozytorium
$dirty = git status --porcelain 2>$null
if (-not [string]::IsNullOrWhiteSpace($dirty)) {
    Write-Host "UWAGA: W repozytorium $ProjectDir są niezatwierdzone zmiany:" -ForegroundColor Yellow
    git status -s
    if (-not $Force) {
        Write-Host "BŁĄD: Przerwano wydanie z powodu niezatwierdzonych zmian. Użyj -Force, aby wymusić start." -ForegroundColor Red
        exit 1
    }
    Write-Host "==> Kontynuuję mimo niezatwierdzonych zmian (-Force)." -ForegroundColor Yellow
}

# 0b. Pobranie najwyższej opublikowanej wersji z GitHub Releases oraz bieżącej z .csproj
$GhTags = @()
if (Get-Command gh -ErrorAction SilentlyContinue) {
    $rawTags = gh release list --repo $RepoReleases --limit 50 --json tagName -q '.[].tagName' 2>$null
    if ($LASTEXITCODE -eq 0 -and -not [string]::IsNullOrWhiteSpace($rawTags)) {
        $GhTags = ($rawTags -split "`r?`n") | ForEach-Object { $_.Trim() -replace '^v', '' } | Where-Object { $_ -match '^\d+\.\d+(\.\d+)?$' }
    }
}

[xml]$csprojXml = Get-Content $ProjPath -Raw
$CurrentVer = ($csprojXml.Project.PropertyGroup | ForEach-Object { $_.Version } | Where-Object { -not [string]::IsNullOrWhiteSpace($_) } | Select-Object -First 1)
if ([string]::IsNullOrWhiteSpace($CurrentVer)) {
    $CurrentVer = ($GhTags | Sort-Object { [version]$_ } | Select-Object -Last 1)
}
if ([string]::IsNullOrWhiteSpace($CurrentVer)) {
    $CurrentVer = "1.0.0"
}

$AllVers = @($CurrentVer) + $GhTags | Where-Object { $_ -match '^\d+\.\d+(\.\d+)?$' }
$HighestVer = $AllVers | Sort-Object {
    $parts = $_.Split('.')
    if ($parts.Count -eq 2) { [version]"$_.0" } else { [version]$_ }
} | Select-Object -Last 1

$SuggestedVer = $CurrentVer

Write-Host "==> Aktualna wersja w .csproj: $CurrentVer" -ForegroundColor Cyan
Write-Host "==> Najwyższa opublikowana wersja na GitHubie: $HighestVer" -ForegroundColor Cyan

# 1. Wybór wersji (argument CLI albo interaktywna propozycja — bez sztucznego podbijania)
if (-not [string]::IsNullOrWhiteSpace($NewVerArg)) {
    $NewVer = $NewVerArg.Trim() -replace '^v', ''
} else {
    $InputVer = Read-Host "Podaj numer wersji (Enter = $SuggestedVer)"
    $NewVer = if ([string]::IsNullOrWhiteSpace($InputVer)) { $SuggestedVer } else { $InputVer.Trim() -replace '^v', '' }
}

if ($NewVer -notmatch '^\d+\.\d+(\.\d+)?$') {
    Write-Host "BŁĄD: Nieprawidłowy format numeru wersji '$NewVer' (oczekiwano np. 2.2.2)." -ForegroundColor Red
    exit 1
}

Write-Host "==> Wersja: $NewVer [poprzednio w .csproj: $CurrentVer]" -ForegroundColor Cyan

# 2. Aktualizacja <Version> w GhostSocket.App.csproj
$rawCsproj = Get-Content $ProjPath -Raw
if ($rawCsproj -match '<Version>[^<]*</Version>') {
    $rawCsproj = [regex]::Replace($rawCsproj, '<Version>[^<]*</Version>', "<Version>$NewVer</Version>", 1)
} else {
    $rawCsproj = [regex]::Replace($rawCsproj, '(<PropertyGroup[^>]*>)', "`$1`r`n    <Version>$NewVer</Version>", 1)
}
Set-Content -Path $ProjPath -Value $rawCsproj -NoNewline

# 3. Kompilacja Release (win-x64, self-contained single-file)
Write-Host "==> Kompilacja GhostSocket (Release, win-x64)..." -ForegroundColor Cyan
if (Test-Path $PublishDir) {
    Remove-Item -Recurse -Force $PublishDir
}

dotnet publish $ProjPath `
    -c Release `
    -r win-x64 `
    --self-contained true `
    -p:PublishSingleFile=true `
    -p:IncludeNativeLibrariesForSelfExtract=true `
    -p:Version=$NewVer `
    -o $PublishDir

if ($LASTEXITCODE -ne 0) {
    Write-Host "BŁĄD: dotnet publish zakończył się niepowodzeniem." -ForegroundColor Red
    exit 1
}

$ExePath = Join-Path $PublishDir "GhostSocket.App.exe"
if (-not (Test-Path $ExePath)) {
    Write-Host "BŁĄD: Nie znaleziono zbudowanej aplikacji w $ExePath" -ForegroundColor Red
    exit 1
}

# 4. Zatwierdzenie wersji w głównej gałęzi main oraz tagu v$NewVer
$CurrentBranch = (git rev-parse --abbrev-ref HEAD).Trim()
$csprojDirty = git status --porcelain $ProjPath 2>$null
if (-not [string]::IsNullOrWhiteSpace($csprojDirty)) {
    Write-Host "==> Zapisywanie wersji $NewVer w repozytorium źródłowym..." -ForegroundColor Cyan
    git add $ProjPath
    git commit -m "Release $NewVer"
}

Write-Host "==> Synchronizacja i wysyłanie kodu źródłowego do głównej gałęzi main..." -ForegroundColor Cyan
git fetch origin main
if ($CurrentBranch -ne "main") {
    git checkout main
    git pull --ff-only origin main
    git merge --no-edit $CurrentBranch
}
git tag -f "v$NewVer"
git push origin main
git push -f origin "v$NewVer"

# 5. Pakowanie ZIP (portable), EXE oraz czystego archiwum kodu źródłowego do dist/
New-Item -ItemType Directory -Path $DistDir -Force | Out-Null
$ZipName = "GhostSocket-Windows-v$NewVer-win-x64-portable.zip"
$ZipPath = Join-Path $DistDir $ZipName
$ExeDistName = "GhostSocket-Windows-v$NewVer-win-x64.exe"
$ExeDistPath = Join-Path $DistDir $ExeDistName
$SrcName = "GhostSocket-$NewVer-source.zip"
$SrcPath = Join-Path $DistDir $SrcName

Remove-Item -Force -ErrorAction SilentlyContinue $ZipPath, $ExeDistPath, $SrcPath

Write-Host "==> Pakowanie $ZipName..." -ForegroundColor Cyan
Compress-Archive -Path "$PublishDir\*" -DestinationPath $ZipPath -Force

Write-Host "==> Kopiowanie $ExeDistName..." -ForegroundColor Cyan
Copy-Item -Path $ExePath -Destination $ExeDistPath -Force

Write-Host "==> Pakowanie aktualnego kodu źródłowego $SrcName..." -ForegroundColor Cyan
git archive --format=zip --prefix="GhostSocket-$NewVer/" -o $SrcPath HEAD

Write-Host ""
Write-Host "==================================================================" -ForegroundColor Green
Write-Host "GOTOWE! Paczki:" -ForegroundColor Green
Write-Host "  - Portable ZIP: $ZipPath"
Write-Host "  - Single EXE:   $ExeDistPath"
Write-Host "  - Kod źródł.:   $SrcPath"
Write-Host "==================================================================" -ForegroundColor Green
Write-Host ""

# 6. Interaktywna publikacja na GitHub Releases (jak w release.sh na macOS)
if (Get-Command gh -ErrorAction SilentlyContinue) {
    $Resp = Read-Host "Czy opublikować release v$NewVer (ZIP + EXE + źródła) w $RepoReleases? [t/N]"
    if ($Resp -match '^[tTyY]$') {
        $releaseExists = $false
        gh release view "v$NewVer" --repo $RepoReleases 2>$null | Out-Null
        if ($LASTEXITCODE -eq 0) { $releaseExists = $true }

        if ($releaseExists) {
            Write-Host "==> Nadpisywanie istniejących plików w release v$NewVer..." -ForegroundColor Cyan
            gh release upload "v$NewVer" $ZipPath $ExeDistPath $SrcPath `
                --repo $RepoReleases `
                --clobber
        } else {
            $NotesFile = Join-Path $ProjectDir "RELEASE_NOTES.md"
            if ((Test-Path $NotesFile) -and ((Get-Item $NotesFile).Length -gt 0)) {
                gh release create "v$NewVer" $ZipPath $ExeDistPath $SrcPath `
                    --repo $RepoReleases `
                    --title "GhostSocket $NewVer" `
                    --notes-file $NotesFile
            } else {
                gh release create "v$NewVer" $ZipPath $ExeDistPath $SrcPath `
                    --repo $RepoReleases `
                    --title "GhostSocket $NewVer" `
                    --notes "Release $NewVer"
            }
        }
        Write-Host "==> Wydanie v$NewVer zostało opublikowane!" -ForegroundColor Green
    }
}
