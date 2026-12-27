@echo off
setlocal
if exist "%LOCALAPPDATA%\PPTBoard\uninstall.exe" (
    "%LOCALAPPDATA%\PPTBoard\uninstall.exe" /S
    exit /b %errorlevel%
)
powershell -NoProfile -ExecutionPolicy Bypass -Command "Get-Process PPTBoardWatcher,PPTBoard -ErrorAction SilentlyContinue | Stop-Process -Force; Remove-ItemProperty -Path 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run' -Name 'PPTBoardWatcher' -ErrorAction SilentlyContinue; Remove-Item -Path 'HKCU:\Software\PPTBoard','HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\PPTBoard' -Recurse -Force -ErrorAction SilentlyContinue; Remove-Item -Path (Join-Path $env:LOCALAPPDATA 'PPTBoard') -Recurse -Force -ErrorAction SilentlyContinue"
echo PPTBoard uninstalled.
