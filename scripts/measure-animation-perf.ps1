param(
    [string]$ProcessName = "FloatingIsland",
    [int]$DurationSeconds = 12,
    [ValidateSet("idle", "morph", "hover")]
    [string]$Phase = "idle",
    [string]$LogPath = "$env:LOCALAPPDATA\FloatingIsland\morph-perf.log",
    [switch]$SimulateGestures,
    [int]$GestureCycles = 8
)

$ErrorActionPreference = "Stop"

$proc = Get-Process -Name $ProcessName -ErrorAction SilentlyContinue | Select-Object -First 1
if (-not $proc) {
    Write-Error "Process '$ProcessName' is not running. Start FloatingIsland.exe with FLOATINGISLAND_PERF_LOG=1 first."
    exit 1
}

$targetPid = $proc.Id
$logicalCores = [Environment]::ProcessorCount
$initialLineCount = 0
if (Test-Path $LogPath) {
    $initialLineCount = @(Get-Content -Path $LogPath -ErrorAction SilentlyContinue).Count
}

Write-Host "Sampling PID $targetPid ($ProcessName) phase='$Phase' for ${DurationSeconds}s (SimulateGestures=$SimulateGestures)..."

if ($SimulateGestures) {
    if (-not ("FiPerfCursorHelper" -as [type])) {
        Add-Type -TypeDefinition @"
using System.Runtime.InteropServices;
public static class FiPerfCursorHelper {
    [DllImport("user32.dll")]
    public static extern bool SetCursorPos(int X, int Y);
}
"@
    }
}

$proc.Refresh()
$cpuStart = $proc.TotalProcessorTime
$sw = [System.Diagnostics.Stopwatch]::StartNew()
$gpuSamples = New-Object System.Collections.Generic.List[double]
$gpuAvailable = $true

function Sample-GpuOnce {
    if (-not $script:gpuAvailable) { return }
    try {
        $counterPath = "\GPU Engine(*pid_${targetPid}*)\Utilization Percentage"
        $sample = Get-Counter -Counter $counterPath -ErrorAction Stop
        $sum = 0.0
        foreach ($cs in $sample.CounterSamples) {
            $sum += [double]$cs.CookedValue
        }
        $script:gpuSamples.Add($sum)
    }
    catch {
        $script:gpuAvailable = $false
    }
}

if ($SimulateGestures -and $Phase -eq "morph") {
    [FiPerfCursorHelper]::SetCursorPos(960, 560) | Out-Null
    Start-Sleep -Milliseconds 350
    for ($c = 0; $c -lt $GestureCycles; $c++) {
        # Expand island at top-center of 1920x1080 display
        [FiPerfCursorHelper]::SetCursorPos(960, 14) | Out-Null
        Start-Sleep -Milliseconds 550
        # Sweep horizontally across expanded island to exercise hover/specular
        for ($s = 0; $s -lt 20; $s++) {
            $x = 800 + [int](($s * 320) / 19)
            [FiPerfCursorHelper]::SetCursorPos($x, 110) | Out-Null
            Start-Sleep -Milliseconds 15
        }
        if ($c % 2 -eq 0) { Sample-GpuOnce }
        # Collapse cleanly
        [FiPerfCursorHelper]::SetCursorPos(960, 560) | Out-Null
        Start-Sleep -Milliseconds 750
    }
    Sample-GpuOnce
}
elseif ($SimulateGestures -and $Phase -eq "idle") {
    [FiPerfCursorHelper]::SetCursorPos(960, 560) | Out-Null
    for ($i = 0; $i -lt $DurationSeconds; $i++) {
        Start-Sleep -Seconds 1
        Sample-GpuOnce
    }
}
else {
    for ($i = 0; $i -lt $DurationSeconds; $i++) {
        Start-Sleep -Seconds 1
        Sample-GpuOnce
    }
}

$sw.Stop()
$proc.Refresh()
$cpuDeltaSec = ($proc.TotalProcessorTime - $cpuStart).TotalSeconds
$wallSec = [Math]::Max(0.1, $sw.Elapsed.TotalSeconds)
$cpuPct = ($cpuDeltaSec / ($wallSec * $logicalCores)) * 100.0
$workingSetMb = [Math]::Round($proc.WorkingSet64 / 1MB, 1)

$gpuAvgStr = "N/A"
$gpuPeakStr = "N/A"
if ($gpuSamples.Count -gt 0) {
    $gpuAvg = ($gpuSamples | Measure-Object -Average).Average
    $gpuMax = ($gpuSamples | Measure-Object -Maximum).Maximum
    $gpuAvgStr = "{0:0.00}%" -f $gpuAvg
    $gpuPeakStr = "{0:0.00}%" -f $gpuMax
}

Write-Host ""
Write-Host "### Phase: $Phase (PID $targetPid, ${wallSec}s)"
Write-Host "| Metric | Value |"
Write-Host "|---|---|"
Write-Host ("| Process CPU (normalized) | {0:0.00}% |" -f $cpuPct)
Write-Host ("| CPU Time Delta | {0:0.000}s |" -f $cpuDeltaSec)
Write-Host ("| Working Set | {0} MB |" -f $workingSetMb)
Write-Host ("| GPU Engine Avg | {0} |" -f $gpuAvgStr)
Write-Host ("| GPU Engine Peak | {0} |" -f $gpuPeakStr)

if (Test-Path $LogPath) {
    $allLines = @(Get-Content -Path $LogPath -ErrorAction SilentlyContinue)
    if ($allLines.Count -gt $initialLineCount) {
        $newLines = $allLines[$initialLineCount..($allLines.Count - 1)]
        $avgVals = New-Object System.Collections.Generic.List[double]
        $p50Vals = New-Object System.Collections.Generic.List[double]
        $p95Vals = New-Object System.Collections.Generic.List[double]
        $maxVals = New-Object System.Collections.Generic.List[double]
        $fpsVals = New-Object System.Collections.Generic.List[double]
        $overBudgetTotal = 0
        $framesTotal = 0
        $weightedAvgSum = 0.0
        $targetHzVal = ""

        foreach ($line in $newLines) {
            if ($line -match "frames=(\d+)\s+avg=([0-9.]+)ms\s+p50=([0-9.]+)ms\s+p95=([0-9.]+)ms\s+max=([0-9.]+)ms\s+fps=([0-9.]+)\s+targetHz=(\d+)\s+overBudget=(\d+)") {
                $frames = [int]$Matches[1]
                $avg = [double]$Matches[2]
                $framesTotal += $frames
                $weightedAvgSum += $frames * $avg
                $avgVals.Add($avg)
                $p50Vals.Add([double]$Matches[3])
                $p95Vals.Add([double]$Matches[4])
                $maxVals.Add([double]$Matches[5])
                $fpsVals.Add([double]$Matches[6])
                $targetHzVal = $Matches[7]
                $overBudgetTotal += [int]$Matches[8]
            }
            elseif ($line -match "frames=(\d+)\s+avg=([0-9.]+)ms\s+p95=([0-9.]+)ms\s+max=([0-9.]+)ms") {
                $frames = [int]$Matches[1]
                $avg = [double]$Matches[2]
                $framesTotal += $frames
                $weightedAvgSum += $frames * $avg
                $avgVals.Add($avg)
                $p95Vals.Add([double]$Matches[3])
                $maxVals.Add([double]$Matches[4])
            }
        }

        if ($avgVals.Count -gt 0) {
            $avgMean = if ($framesTotal -gt 0) { $weightedAvgSum / $framesTotal } else { ($avgVals | Measure-Object -Average).Average }
            $p95Mean = ($p95Vals | Measure-Object -Average).Average
            $maxPeak = ($maxVals | Measure-Object -Maximum).Maximum
            $p50MeanStr = if ($p50Vals.Count -gt 0) { "{0:0.00} ms" -f (($p50Vals | Measure-Object -Average).Average) } else { "N/A" }
            $fpsMeanStr = if ($avgMean -gt 0) { "{0:0.0}" -f (1000.0 / $avgMean) } elseif ($fpsVals.Count -gt 0) { "{0:0.0}" -f (($fpsVals | Measure-Object -Average).Average) } else { "N/A" }
            Write-Host ("| Morph Bursts | {0} ({1} frames) |" -f $avgVals.Count, $framesTotal)
            Write-Host ("| Avg Frame Delta | {0:0.00} ms |" -f $avgMean)
            Write-Host ("| P50 Frame Delta | {0} |" -f $p50MeanStr)
            Write-Host ("| P95 Frame Delta | {0:0.00} ms |" -f $p95Mean)
            Write-Host ("| Max Frame Delta | {0:0.00} ms |" -f $maxPeak)
            Write-Host ("| Effective FPS | {0} |" -f $fpsMeanStr)
            if ($targetHzVal -ne "") {
                Write-Host ("| Target Hz | {0} |" -f $targetHzVal)
                Write-Host ("| Over-Budget Frames (>1.25x) | {0} |" -f $overBudgetTotal)
            }
        }
        else {
            Write-Host "| Morph Bursts | 0 parsed (raw lines: $($newLines.Count)) |"
        }
    }
    else {
        Write-Host "| Morph Bursts | 0 new lines in log |"
    }
}
else {
    Write-Host "| Morph Bursts | Log file not found ($LogPath) |"
}
