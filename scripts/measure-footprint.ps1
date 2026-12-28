param(
    [int]$ProcessId = 0,
    [string]$ProcessName = "FloatingIsland",
    [int]$Seconds = 5,
    [string]$Label = "snapshot",
    [switch]$AsJson
)

$ErrorActionPreference = "Stop"

if ($Seconds -lt 1) {
    $Seconds = 1
}

$proc = $null
if ($ProcessId -gt 0) {
    $proc = Get-Process -Id $ProcessId -ErrorAction SilentlyContinue
} else {
    $proc = Get-Process -Name $ProcessName -ErrorAction SilentlyContinue |
        Sort-Object WorkingSet64 -Descending |
        Select-Object -First 1
}

if ($null -eq $proc) {
    Write-Error "Process not found (ProcessId=$ProcessId, ProcessName='$ProcessName')."
    exit 1
}

$targetPid = $proc.Id
$cpuStart = $proc.TotalProcessorTime
$timeStart = Get-Date

Start-Sleep -Seconds $Seconds

$proc.Refresh()
$cpuEnd = $proc.TotalProcessorTime
$timeEnd = Get-Date
$elapsedSec = [Math]::Max(0.001, ($timeEnd - $timeStart).TotalSeconds)
$avgCpuPct = [Math]::Round((($cpuEnd - $cpuStart).TotalSeconds / ($elapsedSec * [Environment]::ProcessorCount)) * 100.0, 2)

# Resolve the Windows perf counter instance name matching this PID (handles multiple instances safely).
$privateWsMB = [Math]::Round($proc.WorkingSet64 / 1MB, 1)
$privateBytesMB = [Math]::Round($proc.PrivateMemorySize64 / 1MB, 1)
$workingSetMB = [Math]::Round($proc.WorkingSet64 / 1MB, 1)

try {
    $idMatches = (Get-Counter '\Process(*)\ID Process' -ErrorAction SilentlyContinue).CounterSamples |
        Where-Object { [int]$_.CookedValue -eq $targetPid } |
        Select-Object -First 1
    if ($null -ne $idMatches) {
        $inst = $idMatches.InstanceName
        $memSamples = (Get-Counter "\Process($inst)\Working Set - Private", "\Process($inst)\Private Bytes", "\Process($inst)\Working Set" -ErrorAction SilentlyContinue).CounterSamples
        foreach ($s in $memSamples) {
            if ($s.Path -like '*working set - private') { $privateWsMB = [Math]::Round($s.CookedValue / 1MB, 1) }
            elseif ($s.Path -like '*private bytes') { $privateBytesMB = [Math]::Round($s.CookedValue / 1MB, 1) }
            elseif ($s.Path -like '*\working set') { $workingSetMB = [Math]::Round($s.CookedValue / 1MB, 1) }
        }
    }
} catch {
    # Leave fallback values from Get-Process when perf counters are unavailable
}

$gpu3dPct = 0.0
$sharedGpuMB = 0.0
try {
    $gpuSamples = (Get-Counter "\GPU Engine(pid_${targetPid}_*_engtype_3D)\Utilization Percentage" -ErrorAction SilentlyContinue).CounterSamples
    if ($gpuSamples) {
        $gpuSum = ($gpuSamples | Measure-Object -Property CookedValue -Sum).Sum
        $gpu3dPct = [Math]::Round($gpuSum, 2)
    }
} catch {
    $gpu3dPct = 0.0
}

try {
    $gpuMemSamples = (Get-Counter "\GPU Process Memory(pid_${targetPid}_*)\Shared Usage" -ErrorAction SilentlyContinue).CounterSamples
    if ($gpuMemSamples) {
        $memSum = ($gpuMemSamples | Measure-Object -Property CookedValue -Sum).Sum
        $sharedGpuMB = [Math]::Round($memSum / 1MB, 1)
    }
} catch {
    $sharedGpuMB = 0.0
}

$result = [PSCustomObject]@{
    Label          = $Label
    Pid            = $targetPid
    PrivateWsMB    = $privateWsMB
    PrivateBytesMB = $privateBytesMB
    WorkingSetMB   = $workingSetMB
    AvgCpuPct      = $avgCpuPct
    Gpu3DPct       = $gpu3dPct
    SharedGpuMB    = $sharedGpuMB
    Threads        = $proc.Threads.Count
    Handles        = $proc.HandleCount
}

if ($AsJson) {
    $result | ConvertTo-Json -Compress
} else {
    $result | Format-Table -AutoSize
}
