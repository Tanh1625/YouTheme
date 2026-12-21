<#
.SYNOPSIS
    Packages GlassDesk into a distribution-ready portable folder, ZIP archive, and optional Inno Setup installer.
#>
param(
    [ValidateSet("SelfContained", "FrameworkDependent")]
    [string]$Mode = "SelfContained",
    [string]$Version = "1.0.0",
    [switch]$SkipTests
)

$ErrorActionPreference = "Stop"
$RepoRoot = Split-Path -Parent $PSScriptRoot
$SetupDir = $PSScriptRoot
$DistRoot = Join-Path $RepoRoot "dist"
$AppProj = Join-Path $RepoRoot "src\GlassDesk.App\GlassDesk.App.csproj"
$TestProj = Join-Path $RepoRoot "tests\GlassDesk.Tests\GlassDesk.Tests.csproj"

$DotnetExe = "dotnet"
if (-not (Get-Command dotnet -ErrorAction SilentlyContinue) -and (Test-Path "C:\Program Files\dotnet\dotnet.exe")) {
    $DotnetExe = "C:\Program Files\dotnet\dotnet.exe"
}

Write-Host "=== Dong goi GlassDesk ($Mode, v$Version) ===" -ForegroundColor Cyan

# Stop running instance so files are not locked
Stop-Process -Name GlassDesk.App -Force -ErrorAction SilentlyContinue
Start-Sleep -Milliseconds 300

if (-not $SkipTests) {
    Write-Host "[1/4] Chay unit test kiem tra truoc khi dong goi..." -ForegroundColor Yellow
    & $DotnetExe test $TestProj -c Release
    if ($LASTEXITCODE -ne 0) {
        throw "Unit test that bai. Dung dong goi."
    }
}

$PkgName = if ($Mode -eq "SelfContained") { "GlassDesk-Portable-win-x64" } else { "GlassDesk-Slim-win-x64" }
$OutDir = Join-Path $DistRoot $PkgName
$ZipPath = Join-Path $DistRoot "$PkgName.zip"

if (Test-Path $OutDir) { Remove-Item $OutDir -Recurse -Force }
if (Test-Path $ZipPath) { Remove-Item $ZipPath -Force }
New-Item -ItemType Directory -Path $OutDir -Force | Out-Null

Write-Host "[2/4] Dang publish ung dung (.NET 8 win-x64)..." -ForegroundColor Yellow
$SelfContainedArg = if ($Mode -eq "SelfContained") { "true" } else { "false" }
& $DotnetExe publish $AppProj `
    -c Release `
    -r win-x64 `
    --self-contained $SelfContainedArg `
    -p:PublishSingleFile=true `
    -p:IncludeNativeLibrariesForSelfExtract=true `
    -p:EnableCompressionInSingleFile=true `
    -p:DebugType=none `
    -p:DebugSymbols=false `
    -p:Version=$Version `
    -o $OutDir

if ($LASTEXITCODE -ne 0) {
    throw "dotnet publish that bai."
}

# Remove leftover pdb files if any
Get-ChildItem $OutDir -Filter "*.pdb" -Recurse | Remove-Item -Force -ErrorAction SilentlyContinue

Write-Host "[3/4] Them bo file Setup / Uninstall / Huong dan cho nguoi nhan..." -ForegroundColor Yellow
Copy-Item (Join-Path $SetupDir "Setup-GlassDesk.bat") $OutDir -Force
Copy-Item (Join-Path $SetupDir "Uninstall-GlassDesk.bat") $OutDir -Force
Copy-Item (Join-Path $SetupDir "HUONG-DAN.txt") $OutDir -Force

Write-Host "[4/4] Nen file ZIP phan phoi: $ZipPath" -ForegroundColor Yellow
Compress-Archive -Path (Join-Path $OutDir "*") -DestinationPath $ZipPath -CompressionLevel Optimal

# Compile Inno Setup installer automatically if ISCC is installed
$Iscc = Get-Command iscc -ErrorAction SilentlyContinue | Select-Object -ExpandProperty Source -ErrorAction SilentlyContinue
if (-not $Iscc) {
    $DefaultIscc = "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe"
    if (Test-Path $DefaultIscc) { $Iscc = $DefaultIscc }
}

if ($Iscc) {
    Write-Host "[Bonus] Dang bien dich bo cai dat EXE voi Inno Setup..." -ForegroundColor Cyan
    & $Iscc "/DAppVersion=$Version" "/DPublishDir=$OutDir" "/DOutputDir=$DistRoot" (Join-Path $SetupDir "GlassDesk-Setup.iss")
}

Write-Host ""
Write-Host "DONG GOI THANH CONG!" -ForegroundColor Green
Write-Host "  Thu muc : $OutDir"
Write-Host "  File ZIP: $ZipPath"
