param(
    [Parameter(Mandatory = $false)]
    [string]$Version = "1.0.2",
    [switch]$SkipPublish,
    [switch]$SkipZip
)

$ErrorActionPreference = "Stop"
$RepoRoot = Split-Path -Parent $PSScriptRoot
$PublishDir = Join-Path $RepoRoot "publish\FloatingIsland-v$Version-win-x64"
$ZipPath = Join-Path $RepoRoot "publish\FloatingIsland-v$Version-win-x64.zip"
$IssPath = Join-Path $RepoRoot "installer\FloatingIsland.iss"
$SetupExePath = Join-Path $RepoRoot "publish\FloatingIsland-v$Version-Setup.exe"

if (-not $SkipPublish) {
    Write-Host "Publishing FloatingIsland v$Version (win-x64 self-contained)..." -ForegroundColor Cyan
    & dotnet publish (Join-Path $RepoRoot "src\FloatingIsland.App\FloatingIsland.App.csproj") `
        -c Release -r win-x64 --self-contained true -o $PublishDir --nologo -v minimal
    if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed with exit code $LASTEXITCODE" }

    $HookDll = Join-Path $RepoRoot "src\FloatingIsland.Hook\bin\Release\net8.0\win-x64\FloatingIsland.Hook.dll"
    if (Test-Path $HookDll) {
        Copy-Item $HookDll (Join-Path $PublishDir "FloatingIsland.Hook.dll") -Force
    }
    if (-not (Test-Path (Join-Path $PublishDir "FloatingIsland.Hook.dll"))) {
        throw "FloatingIsland.Hook.dll is missing from $PublishDir"
    }

    Remove-Item (Join-Path $PublishDir "*.pdb"), (Join-Path $PublishDir "ScreenRecorderLib.xml") -ErrorAction SilentlyContinue
}

if (-not $SkipZip) {
    Write-Host "Creating portable zip: $ZipPath" -ForegroundColor Cyan
    Compress-Archive -Path (Join-Path $PublishDir "*") -DestinationPath $ZipPath -Force
}

$IsccCandidates = @(
    (Get-Command iscc -ErrorAction SilentlyContinue | Select-Object -ExpandProperty Source -ErrorAction SilentlyContinue),
    (Join-Path $env:LOCALAPPDATA "Programs\Inno Setup 6\ISCC.exe"),
    (Join-Path ${env:ProgramFiles(x86)} "Inno Setup 6\ISCC.exe"),
    (Join-Path $env:ProgramFiles "Inno Setup 6\ISCC.exe")
) | Where-Object { $_ -and (Test-Path $_) }

$Iscc = $IsccCandidates | Select-Object -First 1
if (-not $Iscc) {
    throw "Inno Setup 6 (ISCC.exe) not found. Install via: winget install --id JRSoftware.InnoSetup -e"
}

Write-Host "Compiling installer with Inno Setup ($Iscc)..." -ForegroundColor Cyan
& $Iscc "/DMyAppVersion=$Version" "/DPublishDir=$PublishDir" $IssPath /Q
if ($LASTEXITCODE -ne 0) { throw "ISCC failed with exit code $LASTEXITCODE" }

Write-Host "Done:" -ForegroundColor Green
Write-Host "  Portable EXE : $(Join-Path $PublishDir 'FloatingIsland.exe')"
if (-not $SkipZip) { Write-Host "  Portable ZIP : $ZipPath" }
Write-Host "  Setup EXE    : $SetupExePath"
