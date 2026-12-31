param(
    [Parameter(Mandatory = $false)]
    [string]$Version = "2.4.3",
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

    $HookOutDir = Join-Path $RepoRoot "src\FloatingIsland.Hook\bin\Release\net8.0\win-x64"
    $HookFiles = @(
        "FloatingIsland.Hook.exe",
        "FloatingIsland.Hook.dll",
        "FloatingIsland.Hook.deps.json",
        "FloatingIsland.Hook.runtimeconfig.json"
    )
    foreach ($HookFile in $HookFiles) {
        $SrcHookFile = Join-Path $HookOutDir $HookFile
        if (-not (Test-Path $SrcHookFile)) {
            throw "$HookFile not found at $SrcHookFile"
        }
        Copy-Item $SrcHookFile (Join-Path $PublishDir $HookFile) -Force
    }

    Write-Host "Running post-publish smoke test on FloatingIsland.Hook.exe..." -ForegroundColor Cyan
    $PublishedHookExe = Join-Path $PublishDir "FloatingIsland.Hook.exe"
    $SmokePipeName = "FloatingIsland.BuildSmoke.$([guid]::NewGuid().ToString('N'))"
    $SmokeLogPath = Join-Path $env:TEMP "fi-hook-smoke-$([guid]::NewGuid().ToString('N')).log"
    $SmokePipeServer = $null
    $SmokeProc = $null
    try {
        $SmokePipeServer = New-Object System.IO.Pipes.NamedPipeServerStream(
            $SmokePipeName,
            [System.IO.Pipes.PipeDirection]::In,
            1,
            [System.IO.Pipes.PipeTransmissionMode]::Byte,
            [System.IO.Pipes.PipeOptions]::Asynchronous)
        $ConnectTask = $SmokePipeServer.WaitForConnectionAsync()

        $Psi = New-Object System.Diagnostics.ProcessStartInfo
        $Psi.FileName = $PublishedHookExe
        $Psi.Arguments = "--agent antigravity --event PreInvocation --pipe $SmokePipeName --log `"$SmokeLogPath`""
        $Psi.RedirectStandardInput = $true
        $Psi.RedirectStandardOutput = $true
        $Psi.RedirectStandardError = $true
        $Psi.UseShellExecute = $false
        $Psi.CreateNoWindow = $true

        $SmokeProc = [System.Diagnostics.Process]::Start($Psi)
        $SmokePayload = '{"conversationId":"smoke-check-0001","hookEventName":"PreInvocation","cwd":"G:\\FloatingIsland"}'
        $SmokeProc.StandardInput.Write($SmokePayload)
        $SmokeProc.StandardInput.Close()

        if (-not $ConnectTask.Wait(5000)) {
            $LogDetails = if (Test-Path $SmokeLogPath) { Get-Content $SmokeLogPath -Raw } else { "<no log>" }
            throw "Hook smoke test failed: timed out waiting for pipe connection. Log: $LogDetails"
        }

        $Reader = New-Object System.IO.StreamReader($SmokePipeServer, [System.Text.Encoding]::UTF8)
        $ReadTask = $Reader.ReadLineAsync()
        if (-not $ReadTask.Wait(5000)) {
            throw "Hook smoke test failed: timed out reading pipe payload."
        }
        $ReceivedLine = $ReadTask.Result

        if (-not $SmokeProc.WaitForExit(5000)) {
            try { $SmokeProc.Kill() } catch {}
            throw "Hook smoke test failed: FloatingIsland.Hook.exe did not exit within 5s."
        }
        if ($SmokeProc.ExitCode -ne 0) {
            throw "Hook smoke test failed: exit code $($SmokeProc.ExitCode)."
        }

        if ($SmokeLogPath -and (Test-Path $SmokeLogPath)) {
            $SmokeLogText = Get-Content $SmokeLogPath -Raw
            if ($SmokeLogText -match "error:|FileNotFoundException") {
                throw "Hook smoke test failed: diagnostic log reported error: $SmokeLogText"
            }
        }

        if ([string]::IsNullOrWhiteSpace($ReceivedLine) -or
            $ReceivedLine -notlike '*"sessionId":"smoke-check-0001"*' -or
            $ReceivedLine -notlike '*"eventName":"PreInvocation"*') {
            throw "Hook smoke test failed: unexpected pipe payload: $ReceivedLine"
        }

        Write-Host "Hook smoke test PASSED." -ForegroundColor Green
    }
    finally {
        if ($SmokeProc) { $SmokeProc.Dispose() }
        if ($SmokePipeServer) { $SmokePipeServer.Dispose() }
        if (Test-Path $SmokeLogPath) {
            Remove-Item $SmokeLogPath -Force -ErrorAction SilentlyContinue
        }
    }

    Write-Host "Building FloatingIsland.Updater (net48 WinExe)..." -ForegroundColor Cyan
    & dotnet build (Join-Path $RepoRoot "src\FloatingIsland.Updater\FloatingIsland.Updater.csproj") -c Release `
        "-p:Version=$Version" "-p:FileVersion=$NumericVersion" "-p:AssemblyVersion=$NumericVersion" `
        --nologo -v minimal
    if ($LASTEXITCODE -ne 0) { throw "FloatingIsland.Updater build failed with exit code $LASTEXITCODE" }

    $UpdaterExe = Join-Path $RepoRoot "src\FloatingIsland.Updater\bin\Release\net48\FloatingIsland.Updater.exe"
    if (-not (Test-Path $UpdaterExe)) {
        throw "FloatingIsland.Updater.exe not found at $UpdaterExe"
    }
    Copy-Item $UpdaterExe (Join-Path $PublishDir "FloatingIsland.Updater.exe") -Force

    Write-Host "Building FloatingIsland.BatteryHelper (native C++ x64 /MT)..." -ForegroundColor Cyan
    & powershell -ExecutionPolicy Bypass -File (Join-Path $RepoRoot "scripts\build-battery-helper.ps1") -Configuration Release
    if ($LASTEXITCODE -ne 0) { throw "FloatingIsland.BatteryHelper build failed with exit code $LASTEXITCODE" }

    $BatteryHelperExe = Join-Path $RepoRoot "src\FloatingIsland.BatteryHelper\bin\Release\FloatingIsland.BatteryHelper.exe"
    if (-not (Test-Path $BatteryHelperExe)) {
        throw "FloatingIsland.BatteryHelper.exe not found at $BatteryHelperExe"
    }
    $PublishedBatteryHelperExe = Join-Path $PublishDir "FloatingIsland.BatteryHelper.exe"
    Copy-Item $BatteryHelperExe $PublishedBatteryHelperExe -Force

    Write-Host "Running post-publish smoke test on FloatingIsland.BatteryHelper.exe --once..." -ForegroundColor Cyan
    $BatOut = & $PublishedBatteryHelperExe --once
    if ($LASTEXITCODE -ne 0) {
        throw "BatteryHelper smoke test failed with exit code $LASTEXITCODE"
    }
    $BatJson = $BatOut | ConvertFrom-Json
    if ($BatJson.version -ne 1 -or $null -eq $BatJson.devices) {
        throw "BatteryHelper smoke test returned unexpected JSON: $BatOut"
    }
    Write-Host "BatteryHelper smoke test PASSED ($($BatJson.devices.Count) device(s) detected)." -ForegroundColor Green

    foreach ($LegalFile in @("LICENSE", "THIRD_PARTY_NOTICES.md")) {
        $LegalPath = Join-Path $RepoRoot $LegalFile
        if (Test-Path $LegalPath) {
            Copy-Item $LegalPath (Join-Path $PublishDir $LegalFile) -Force
        }
    }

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
