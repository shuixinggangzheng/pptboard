param(
    [string]$InstallDir = (Join-Path $env:LOCALAPPDATA "PPTBoard"),
    [string]$Version = "1.0.0"
)

$ErrorActionPreference = "Stop"
$srcDir = Split-Path -Parent $MyInvocation.MyCommand.Path

Write-Host "Installing PPTBoard $Version -> $InstallDir"

foreach ($name in @("PPTBoardWatcher", "PPTBoard")) {
    Get-Process -Name $name -ErrorAction SilentlyContinue | ForEach-Object {
        try { $_.Kill(); $_.WaitForExit(2000) | Out-Null } catch {}
    }
}

New-Item -ItemType Directory -Path $InstallDir -Force | Out-Null
Copy-Item -Path (Join-Path $srcDir "*") -Destination $InstallDir -Recurse -Force -Exclude @("install.ps1", "install.bat", "uninstall.bat")

$watcherExe = Join-Path $InstallDir "PPTBoardWatcher.exe"
New-Item -Path "HKCU:\Software\PPTBoard" -Force | Out-Null
Set-ItemProperty -Path "HKCU:\Software\PPTBoard" -Name "InstallDir" -Value $InstallDir
Set-ItemProperty -Path "HKCU:\Software\PPTBoard" -Name "Version" -Value $Version

Set-ItemProperty -Path "HKCU:\Software\Microsoft\Windows\CurrentVersion\Run" -Name "PPTBoardWatcher" -Value "`"$watcherExe`""

$unKey = "HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\PPTBoard"
New-Item -Path $unKey -Force | Out-Null
Set-ItemProperty -Path $unKey -Name "DisplayName" -Value "PPTBoard"
Set-ItemProperty -Path $unKey -Name "DisplayVersion" -Value $Version
Set-ItemProperty -Path $unKey -Name "Publisher" -Value "PPTBoard Contributors"
Set-ItemProperty -Path $unKey -Name "InstallLocation" -Value $InstallDir
if (Test-Path (Join-Path $InstallDir "uninstall.exe")) {
    $u = Join-Path $InstallDir "uninstall.exe"
    Set-ItemProperty -Path $unKey -Name "UninstallString" -Value "`"$u`""
    Set-ItemProperty -Path $unKey -Name "QuietUninstallString" -Value "`"$u`" /S"
}

if (Test-Path $watcherExe) {
    Start-Process -FilePath $watcherExe -WorkingDirectory $InstallDir -WindowStyle Hidden
}
Write-Host "PPTBoard $Version installed."
