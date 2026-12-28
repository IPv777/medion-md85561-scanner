param(
    [switch]$InstallZadig
)

$ErrorActionPreference = "Stop"
$RepoRoot = Split-Path -Parent $PSScriptRoot
$InstallDir = Join-Path $env:USERPROFILE "MedionScanner"
$OutDir = Join-Path ([Environment]::GetFolderPath('MyPictures')) "Diapositives"
$RawDir = Join-Path $OutDir "brutes"
$Desktop = [Environment]::GetFolderPath('Desktop')
$Csc = "C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe"

Write-Host "=== Installation native WinUSB — Medion MD 85561 ===" -ForegroundColor Cyan

if (-not (Test-Path $Csc)) { throw "csc.exe introuvable ($Csc). Installez .NET Framework 4.x." }

New-Item -ItemType Directory -Path $InstallDir, $OutDir, $RawDir -Force | Out-Null

# 1. Copy & compile single-file native WinUSB app (~38 KB, zero dependencies)
Copy-Item (Join-Path $RepoRoot "windows\ScannerDiapos.cs") $InstallDir -Force
$exe = Join-Path $InstallDir "ScannerDiapos.exe"
Write-Host "Compilation de ScannerDiapos.exe (WinUSB natif x64)..."
& $Csc /nologo /platform:x64 /target:winexe /codepage:65001 /optimize+ /r:System.Windows.Forms.dll /r:System.Drawing.dll /out:$exe (Join-Path $InstallDir "ScannerDiapos.cs")
if ($LASTEXITCODE -ne 0) { throw "Erreur compilation ScannerDiapos.cs" }

# 2. Check if WinUSB is bound to 05a9:1550
$dev = pnputil /enum-devices /connected 2>$null | Select-String -Pattern "VID_05A9&PID_1550" -Context 0,4
$isWinUsb = ($dev -match "USBDevice")
if (-not $isWinUsb) {
    Write-Host ""
    Write-Host "ATTENTION : le pilote WinUSB n'est pas encore associe au scanner (05A9:1550)." -ForegroundColor Yellow
    if ($InstallZadig -or -not (Get-Command zadig -ErrorAction SilentlyContinue)) {
        Write-Host "Installation de Zadig via winget..."
        winget install --id akeo.ie.Zadig -e --accept-source-agreements --accept-package-agreements
    }
    Write-Host "Lancez Zadig -> Options -> List All Devices -> OVT Scanner (05A9 1550) -> WinUSB -> Replace Driver." -ForegroundColor Yellow
} else {
    Write-Host "Pilote WinUSB deja actif pour 05A9:1550 !" -ForegroundColor Green
}

# 3. Create Desktop shortcuts
$ws = New-Object -ComObject WScript.Shell

$s1 = $ws.CreateShortcut((Join-Path $Desktop "Démarrer le scanner.lnk"))
$s1.TargetPath = $exe
$s1.WorkingDirectory = $InstallDir
$s1.Description = "Démarrer le scanner de diapositives Medion (natif WinUSB)"
$s1.IconLocation = "C:\Windows\System32\imageres.dll,67"
$s1.Save()

$s2 = $ws.CreateShortcut((Join-Path $Desktop "Mes diapositives.lnk"))
$s2.TargetPath = $OutDir
$s2.Description = "Ouvrir le dossier des diapositives numérisées"
$s2.IconLocation = "C:\Windows\System32\imageres.dll,108"
$s2.Save()

Write-Host ""
Write-Host "Installation terminee !" -ForegroundColor Green
Write-Host "Executable : $exe ($((Get-Item $exe).Length) octets)"
Write-Host "Diapositives : $OutDir (brutes dans $RawDir)"
