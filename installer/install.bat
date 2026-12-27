@echo off
setlocal
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0install.ps1"
if errorlevel 1 exit /b %errorlevel%
echo PPTBoard 1.0.0 installed.
