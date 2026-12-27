param(
    [Parameter(Mandatory = $false)]
    [string]$Configuration = "Release"
)

$ErrorActionPreference = "Stop"
$RepoRoot = Split-Path -Parent $PSScriptRoot
$HelperRoot = Join-Path $RepoRoot "src\FloatingIsland.BatteryHelper"
$UpstreamDir = Join-Path $HelperRoot "upstream"
$DriversDir = Join-Path $UpstreamDir "drivers"
$ShimsDir = Join-Path $HelperRoot "shims"
$OutDir = Join-Path $HelperRoot "bin\$Configuration"
$ObjDir = Join-Path $HelperRoot "obj\$Configuration"
$OutExe = Join-Path $OutDir "FloatingIsland.BatteryHelper.exe"

if (-not (Test-Path $UpstreamDir)) {
    throw "Upstream battery driver directory not found at $UpstreamDir"
}

$VsWhere = "${env:ProgramFiles(x86)}\Microsoft Visual Studio\Installer\vswhere.exe"
if (-not (Test-Path $VsWhere)) {
    throw "vswhere.exe not found. Install Visual Studio 2022 Build Tools with C++ x64 workload."
}

$VsPath = & $VsWhere -latest -products * -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -property installationPath
if ([string]::IsNullOrWhiteSpace($VsPath)) {
    throw "Visual Studio with VC.Tools.x86.x64 not found."
}

$VcVars = Join-Path $VsPath "VC\Auxiliary\Build\vcvarsall.bat"
if (-not (Test-Path $VcVars)) {
    throw "vcvarsall.bat not found at $VcVars"
}

New-Item -ItemType Directory -Force -Path $OutDir, $ObjDir | Out-Null
Get-ChildItem -Path $ObjDir -Filter "*.obj" -ErrorAction SilentlyContinue | Remove-Item -Force

$Sources = @(
    (Join-Path $HelperRoot "main.cpp"),
    (Join-Path $HelperRoot "custom_drivers.cpp"),
    (Join-Path $ShimsDir "battery_history_shim.cpp"),
    (Join-Path $ShimsDir "report_shim.cpp")
)
$Sources += Get-ChildItem -Path $UpstreamDir -Filter "*.cpp" -File | Select-Object -ExpandProperty FullName
$Sources += Get-ChildItem -Path $DriversDir -Filter "*.cpp" -File | Select-Object -ExpandProperty FullName

$SourceList = ($Sources | ForEach-Object { "`"$_`"" }) -join "`r`n"
$RespPath = Join-Path $ObjDir "sources.rsp"
[System.IO.File]::WriteAllText($RespPath, $SourceList, (New-Object System.Text.UTF8Encoding($false)))

$Libs = "hid.lib setupapi.lib cfgmgr32.lib ole32.lib oleaut32.lib advapi32.lib user32.lib runtimeobject.lib ws2_32.lib bluetoothapis.lib bcrypt.lib"
$BatPath = Join-Path $ObjDir "compile.cmd"
$BatContent = @"
@echo off
call "$VcVars" x64 >nul || exit /b 1
cl.exe /nologo /std:c++17 /permissive- /O2 /EHsc /utf-8 /W1 /MT /MP ^
    /DNOMINMAX /D_CRT_SECURE_NO_WARNINGS /D_UNICODE /DUNICODE /D_WIN32_WINNT=0x0A00 /DWINVER=0x0A00 ^
    /I"$UpstreamDir" /I"$DriversDir" ^
    /Fo"$ObjDir\\" /c "@$RespPath" || exit /b 1
link.exe /nologo /SUBSYSTEM:CONSOLE /OPT:REF /OPT:ICF ^
    "$ObjDir\*.obj" $Libs ^
    /OUT:"$OutExe" || exit /b 1
"@
[System.IO.File]::WriteAllText($BatPath, $BatContent, [System.Text.Encoding]::ASCII)

Write-Host "Building FloatingIsland.BatteryHelper.exe ($Configuration, x64, /MT)..." -ForegroundColor Cyan
& cmd.exe /c "`"$BatPath`""
if ($LASTEXITCODE -ne 0) {
    throw "FloatingIsland.BatteryHelper build failed with exit code $LASTEXITCODE"
}

Write-Host "Built: $OutExe" -ForegroundColor Green
