@echo off
chcp 65001 >nul
setlocal EnableExtensions
title Go cai dat GlassDesk

echo ============================================
echo         GLASSDESK - GO CAI DAT
echo ============================================
echo.

set "INSTALL_DIR=%LocalAppData%\GlassDesk"
set "EXE_NAME=GlassDesk.App.exe"

echo [1/4] Dung GlassDesk va khoi phuc Taskbar Windows...
taskkill /F /IM %EXE_NAME% >nul 2>nul
timeout /t 1 /nobreak >nul

if exist "%INSTALL_DIR%\%EXE_NAME%" (
    "%INSTALL_DIR%\%EXE_NAME%" --restore-taskbar
) else if exist "%~dp0%EXE_NAME%" (
    "%~dp0%EXE_NAME%" --restore-taskbar
)

echo [2/4] Xoa tu khoi dong cung Windows (neu co)...
reg delete "HKCU\Software\Microsoft\Windows\CurrentVersion\Run" /v "GlassDesk" /f >nul 2>nul

echo [3/4] Xoa shortcut Desktop & Start Menu...
powershell -NoProfile -ExecutionPolicy Bypass -Command ^
  "$desktop = [Environment]::GetFolderPath('Desktop'); " ^
  "Remove-Item (Join-Path $desktop 'GlassDesk.lnk') -Force -ErrorAction SilentlyContinue; " ^
  "$startMenu = Join-Path ([Environment]::GetFolderPath('StartMenu')) 'Programs\GlassDesk'; " ^
  "Remove-Item $startMenu -Recurse -Force -ErrorAction SilentlyContinue;"

echo [4/4] Don dep thu muc cai dat...
if exist "%INSTALL_DIR%" (
    start "" /b cmd /c "timeout /t 2 /nobreak >nul & rmdir /S /Q ""%INSTALL_DIR%"""
)

echo.
echo Da go cai dat GlassDesk va khoi phuc Taskbar ve mac dinh.
timeout /t 2 /nobreak >nul
exit /b 0
