param(
    [string]$InstallDir = (Join-Path $env:LOCALAPPDATA "PPTBoard")
)

$ErrorActionPreference = "Continue"
Write-Host "=== PPTBoard Read-Only Target Verification ==="
Write-Host "InstallDir: $InstallDir"
Write-Host "Exists: $(Test-Path $InstallDir)"

if (Test-Path $InstallDir) {
    $cultures = Get-ChildItem -Path $InstallDir -Directory | Where-Object { $_.Name -ne "logs" } | Select-Object -ExpandProperty Name
    Write-Host "Culture/Subdirs: $($cultures -join ', ')"
    foreach ($f in @("PPTBoard.exe", "PPTBoardWatcher.exe", "uninstall.exe")) {
        $p = Join-Path $InstallDir $f
        Write-Host "  $f : $(Test-Path $p)"
    }
}

$appReg = Get-ItemProperty -Path "HKCU:\Software\PPTBoard" -ErrorAction SilentlyContinue
Write-Host "HKCU\Software\PPTBoard : Version=$($appReg.Version) InstallDir=$($appReg.InstallDir)"
$runReg = Get-ItemProperty -Path "HKCU:\Software\Microsoft\Windows\CurrentVersion\Run" -Name "PPTBoardWatcher" -ErrorAction SilentlyContinue
Write-Host "HKCU Run PPTBoardWatcher : $($runReg.PPTBoardWatcher)"
$unReg = Get-ItemProperty -Path "HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\PPTBoard" -ErrorAction SilentlyContinue
Write-Host "HKCU Uninstall DisplayVersion : $($unReg.DisplayVersion)"

$procs = Get-Process -Name "PPTBoardWatcher", "PPTBoard", "wpp", "POWERPNT" -ErrorAction SilentlyContinue
Write-Host "Processes:"
foreach ($p in $procs) {
    Write-Host "  $($p.Name) PID=$($p.Id) SessionId=$($p.SessionId)"
}

$watcherExe = Join-Path $InstallDir "PPTBoardWatcher.exe"
if (Test-Path $watcherExe) {
    Write-Host "Running PPTBoardWatcher.exe /verify:"
    & $watcherExe /verify | Write-Host
}

$dpi = (Get-ItemProperty -Path "HKCU:\Control Panel\Desktop\WindowMetrics" -Name "AppliedDPI" -ErrorAction SilentlyContinue).AppliedDPI
Write-Host "AppliedDPI: $dpi"

Add-Type -TypeDefinition @"
using System.Runtime.InteropServices;
public static class DMetrics {
    [DllImport("user32.dll")] public static extern int GetSystemMetrics(int nIndex);
}
"@ -ErrorAction SilentlyContinue
try {
    Write-Host "SM_DIGITIZER=$([DMetrics]::GetSystemMetrics(94)) SM_MAXIMUMTOUCHES=$([DMetrics]::GetSystemMetrics(95))"
} catch {}

Write-Host "=== Verify Complete ==="
