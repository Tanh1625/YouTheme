<#
.SYNOPSIS
    Prepares a Windows development machine to build and package GlassDesk.
#>
param(
    [switch]$InstallInnoSetup
)

$ErrorActionPreference = "Stop"
$RepoRoot = Split-Path -Parent $PSScriptRoot
$DotnetExe = "dotnet"
if (-not (Get-Command dotnet -ErrorAction SilentlyContinue) -and (Test-Path "C:\Program Files\dotnet\dotnet.exe")) {
    $DotnetExe = "C:\Program Files\dotnet\dotnet.exe"
}

Write-Host "=== GlassDesk - Setup Moi Truong Dev & Dong Goi ===" -ForegroundColor Cyan

# 1. Check / Install .NET 8 SDK
$hasNet8Sdk = $false
try {
    $sdks = & $DotnetExe --list-sdks 2>$null
    if ($sdks -match "^8\.") {
        $hasNet8Sdk = $true
    }
} catch {}

if (-not $hasNet8Sdk) {
    Write-Host "[1/3] Chua thay .NET 8 SDK. Dang cai dat qua winget..." -ForegroundColor Yellow
    if (-not (Get-Command winget -ErrorAction SilentlyContinue)) {
        throw "Thieu winget. Vui long tai va cai .NET 8 SDK tai https://dotnet.microsoft.com/download/dotnet/8.0"
    }
    winget install Microsoft.DotNet.SDK.8 --accept-package-agreements --accept-source-agreements
    if (Test-Path "C:\Program Files\dotnet\dotnet.exe") {
        $DotnetExe = "C:\Program Files\dotnet\dotnet.exe"
    }
} else {
    Write-Host "[1/3] Da co .NET 8 SDK." -ForegroundColor Green
}

# 2. Optional Inno Setup for generating Setup.exe
if ($InstallInnoSetup -and -not (Get-Command iscc -ErrorAction SilentlyContinue)) {
    Write-Host "[2/3] Dang cai Inno Setup qua winget..." -ForegroundColor Yellow
    winget install JRSoftware.InnoSetup --accept-package-agreements --accept-source-agreements
} else {
    Write-Host "[2/3] Bo qua / da co Inno Setup (tuy chon)." -ForegroundColor Gray
}

# 3. Restore & verify solution tests
Write-Host "[3/3] Khoi phuc goi NuGet va chay unit tests..." -ForegroundColor Cyan
& $DotnetExe restore (Join-Path $RepoRoot "GlassDesk.sln")
& $DotnetExe test (Join-Path $RepoRoot "tests\GlassDesk.Tests\GlassDesk.Tests.csproj") -c Release

Write-Host "Hoan tat! Chay 'powershell -ExecutionPolicy Bypass -File .\setup\package.ps1' de dong goi." -ForegroundColor Green
