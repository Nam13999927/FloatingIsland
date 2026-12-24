param(
    [Parameter(Mandatory = $false)]
    [string]$Version = "2.1.1",
    [switch]$SkipPublish,
    [switch]$SkipZip
)

$ErrorActionPreference = "Stop"
$RepoRoot = Split-Path -Parent $PSScriptRoot
$PublishDir = Join-Path $RepoRoot "publish\FloatingIsland-v$Version-win-x64"
$ZipPath = Join-Path $RepoRoot "publish\FloatingIsland-v$Version-win-x64.zip"
$IssPath = Join-Path $RepoRoot "installer\FloatingIsland.iss"
$SetupExePath = Join-Path $RepoRoot "publish\FloatingIsland-v$Version-Setup.exe"
$ChecksumsPath = Join-Path $RepoRoot "publish\SHA256SUMS.txt"

if (-not $SkipPublish) {
    if (Test-Path $PublishDir) {
        Remove-Item $PublishDir -Recurse -Force
    }

    $BaseVersion = ($Version -split '-')[0]
    $Parts = $BaseVersion -split '\.'
    while ($Parts.Count -lt 4) { $Parts += "0" }
    $NumericVersion = ($Parts[0..3] -join '.')

    Write-Host "Publishing FloatingIsland v$Version (win-x64 self-contained, FileVersion=$NumericVersion)..." -ForegroundColor Cyan
    & dotnet publish (Join-Path $RepoRoot "src\FloatingIsland.App\FloatingIsland.App.csproj") `
        -c Release -r win-x64 --self-contained true `
        "-p:Version=$Version" "-p:FileVersion=$NumericVersion" "-p:AssemblyVersion=$NumericVersion" `
        -o $PublishDir --nologo -v minimal
    if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed with exit code $LASTEXITCODE" }

    $HookDll = Join-Path $RepoRoot "src\FloatingIsland.Hook\bin\Release\net8.0\win-x64\FloatingIsland.Hook.dll"
    if (-not (Test-Path $HookDll)) {
        throw "FloatingIsland.Hook.dll not found at $HookDll"
    }
    Copy-Item $HookDll (Join-Path $PublishDir "FloatingIsland.Hook.dll") -Force

    Write-Host "Building FloatingIsland.Updater (net48 WinExe)..." -ForegroundColor Cyan
    & dotnet build (Join-Path $RepoRoot "src\FloatingIsland.Updater\FloatingIsland.Updater.csproj") -c Release --nologo -v minimal
    if ($LASTEXITCODE -ne 0) { throw "FloatingIsland.Updater build failed with exit code $LASTEXITCODE" }

    $UpdaterExe = Join-Path $RepoRoot "src\FloatingIsland.Updater\bin\Release\net48\FloatingIsland.Updater.exe"
    if (-not (Test-Path $UpdaterExe)) {
        throw "FloatingIsland.Updater.exe not found at $UpdaterExe"
    }
    Copy-Item $UpdaterExe (Join-Path $PublishDir "FloatingIsland.Updater.exe") -Force

    Remove-Item (Join-Path $PublishDir "*.pdb"), (Join-Path $PublishDir "ScreenRecorderLib.xml") -ErrorAction SilentlyContinue
}

if (-not $SkipZip) {
    Write-Host "Creating portable zip: $ZipPath" -ForegroundColor Cyan
    Compress-Archive -Path (Join-Path $PublishDir "*") -DestinationPath $ZipPath -Force
}

$IsccCandidates = @(
    (Get-Command iscc -ErrorAction SilentlyContinue | Select-Object -ExpandProperty Source -ErrorAction SilentlyContinue)
)
if ($env:LOCALAPPDATA) { $IsccCandidates += Join-Path $env:LOCALAPPDATA "Programs\Inno Setup 6\ISCC.exe" }
if (${env:ProgramFiles(x86)}) { $IsccCandidates += Join-Path ${env:ProgramFiles(x86)} "Inno Setup 6\ISCC.exe" }
if ($env:ProgramFiles) { $IsccCandidates += Join-Path $env:ProgramFiles "Inno Setup 6\ISCC.exe" }
$IsccCandidates = $IsccCandidates | Where-Object { $_ -and (Test-Path $_) }

$Iscc = $IsccCandidates | Select-Object -First 1
if (-not $Iscc) {
    throw "Inno Setup 6 (ISCC.exe) not found. Install via: winget install --id JRSoftware.InnoSetup -e"
}

Write-Host "Compiling installer with Inno Setup ($Iscc)..." -ForegroundColor Cyan
& $Iscc "/DMyAppVersion=$Version" "/DPublishDir=$PublishDir" $IssPath /Q
if ($LASTEXITCODE -ne 0) { throw "ISCC failed with exit code $LASTEXITCODE" }

Write-Host "Generating mandatory SHA256SUMS.txt..." -ForegroundColor Cyan
$SumLines = @()
if (Test-Path $SetupExePath) {
    $h = (Get-FileHash -Path $SetupExePath -Algorithm SHA256).Hash.ToLowerInvariant()
    $SumLines += "$h  $(Split-Path -Leaf $SetupExePath)"
}
if (-not $SkipZip) {
    if (-not (Test-Path $ZipPath)) {
        throw "Expected portable zip not found at $ZipPath (refusing to write partial SHA256SUMS.txt)"
    }
    $h = (Get-FileHash -Path $ZipPath -Algorithm SHA256).Hash.ToLowerInvariant()
    $SumLines += "$h  $(Split-Path -Leaf $ZipPath)"
}
if ($SumLines.Count -eq 0) {
    throw "No release artifacts found to hash for SHA256SUMS.txt"
}
[System.IO.File]::WriteAllLines($ChecksumsPath, $SumLines, (New-Object System.Text.UTF8Encoding($false)))

Write-Host "Done:" -ForegroundColor Green
Write-Host "  Portable EXE : $(Join-Path $PublishDir 'FloatingIsland.exe')"
if (-not $SkipZip) { Write-Host "  Portable ZIP : $ZipPath" }
Write-Host "  Setup EXE    : $SetupExePath"
Write-Host "  SHA256SUMS   : $ChecksumsPath"
