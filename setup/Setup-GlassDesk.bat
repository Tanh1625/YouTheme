@echo off
chcp 65001 >nul
setlocal EnableExtensions
title Cai dat GlassDesk

echo ============================================
echo          GLASSDESK - CAI DAT NHANH
echo ============================================
echo.

set "SRC_DIR=%~dp0"
set "INSTALL_DIR=%LocalAppData%\GlassDesk"
set "EXE_NAME=GlassDesk.App.exe"

if not exist "%SRC_DIR%%EXE_NAME%" (
    echo [LOI] Khong tim thay %EXE_NAME% trong thu muc setup.
    pause
    exit /b 1
)

echo [1/4] Kiem tra moi truong chay Windows .NET 8 Desktop...
where dotnet >nul 2>nul
if %errorlevel%==0 (
    dotnet --list-runtimes 2>nul | findstr /R "Microsoft\.WindowsDesktop\.App 8\." >nul
    if %errorlevel%==0 (
        echo   - Da co .NET 8 Desktop Runtime.
        goto :CopyFiles
    )
)

rem Neu la ban Self-Contained (khong co runtimeconfig rieng / hoac da nhung san runtime trong exe) thi bo qua buoc cai runtime
if not exist "%SRC_DIR%GlassDesk.App.runtimeconfig.json" (
    echo   - Ban dong goi doc lap ^(Self-Contained^), khong can cai them runtime.
    goto :CopyFiles
)

echo   - May chua co .NET 8 Desktop Runtime. Dang thu cai tu dong qua winget...
where winget >nul 2>nul
if %errorlevel%==0 (
    winget install Microsoft.DotNet.DesktopRuntime.8 --accept-package-agreements --accept-source-agreements
) else (
    echo   [CANH BAO] Chua co winget va chua co .NET 8 Desktop Runtime.
    echo   Vui long cai Microsoft .NET 8 Desktop Runtime x64 roi chay lai file nay.
    pause
    exit /b 1
)

:CopyFiles
echo [2/4] Dung phien ban GlassDesk cu (neu dang chay)...
taskkill /F /IM %EXE_NAME% >nul 2>nul
timeout /t 1 /nobreak >nul

echo [3/4] Chep ung dung vao "%INSTALL_DIR%"...
if not exist "%INSTALL_DIR%" mkdir "%INSTALL_DIR%"
xcopy /E /I /Y "%SRC_DIR%*" "%INSTALL_DIR%\" >nul

echo [4/4] Tao shortcut ngoai Desktop & Start Menu...
powershell -NoProfile -ExecutionPolicy Bypass -Command ^
  "$ws = New-Object -ComObject WScript.Shell; " ^
  "$desktop = [Environment]::GetFolderPath('Desktop'); " ^
  "$startMenu = Join-Path ([Environment]::GetFolderPath('StartMenu')) 'Programs\GlassDesk'; " ^
  "if (-not (Test-Path $startMenu)) { New-Item -ItemType Directory -Path $startMenu -Force | Out-Null }; " ^
  "$sc1 = $ws.CreateShortcut((Join-Path $desktop 'GlassDesk.lnk')); " ^
  "$sc1.TargetPath = '%INSTALL_DIR%\%EXE_NAME%'; " ^
  "$sc1.WorkingDirectory = '%INSTALL_DIR%'; " ^
  "$sc1.Save(); " ^
  "$sc2 = $ws.CreateShortcut((Join-Path $startMenu 'GlassDesk.lnk')); " ^
  "$sc2.TargetPath = '%INSTALL_DIR%\%EXE_NAME%'; " ^
  "$sc2.WorkingDirectory = '%INSTALL_DIR%'; " ^
  "$sc2.Save(); " ^
  "$sc3 = $ws.CreateShortcut((Join-Path $startMenu 'Go cai dat GlassDesk.lnk')); " ^
  "$sc3.TargetPath = '%INSTALL_DIR%\Uninstall-GlassDesk.bat'; " ^
  "$sc3.WorkingDirectory = '%INSTALL_DIR%'; " ^
  "$sc3.Save();"

echo.
echo Cai dat hoan tat! Dang mo GlassDesk...
start "" "%INSTALL_DIR%\%EXE_NAME%"
timeout /t 2 /nobreak >nul
exit /b 0
