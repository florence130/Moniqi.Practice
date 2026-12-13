param([string]$BuildDirectory='Legacy/Unity/Builds/FRU-P1-0.5')
$ErrorActionPreference = 'Stop'
$taskRoot = Split-Path -Parent $PSScriptRoot
$taskBuild = Join-Path $taskRoot $BuildDirectory
$taskLog = Join-Path $taskRoot 'Evidence/player-smoke.log'
$taskResult = Join-Path $taskBuild 'smoke-result.json'
if (Test-Path -LiteralPath $taskResult) { Remove-Item -LiteralPath $taskResult }
0..5 | ForEach-Object { $taskImage=Join-Path $taskBuild ('smoke-'+$_+'.png'); if(Test-Path -LiteralPath $taskImage){Remove-Item -LiteralPath $taskImage} }
$taskWatch = [Diagnostics.Stopwatch]::StartNew()
$taskProcess = Start-Process -FilePath (Join-Path $taskBuild 'FRU-P1.exe') -ArgumentList @('--smoke','-screen-width','1440','-screen-height','900','-logFile',('"'+$taskLog+'"')) -WindowStyle Hidden -PassThru
$taskPeak = 0L
while (!$taskProcess.HasExited) {
    $taskProcess.Refresh()
    if (!$taskProcess.HasExited) { $taskPeak=[Math]::Max($taskPeak,$taskProcess.WorkingSet64) }
    if ($taskWatch.Elapsed.TotalSeconds -gt 100) { Stop-Process -Id $taskProcess.Id; throw 'Smoke run exceeded 100 seconds' }
    Start-Sleep -Milliseconds 500
}
$taskWatch.Stop()
$taskRun = Get-Content -LiteralPath $taskResult -Raw | ConvertFrom-Json
$taskErrors = @(Select-String -LiteralPath $taskLog -Pattern 'Exception|Assertion failed|NullReference')
$taskPassed = $taskRun.finished -and $taskRun.failures -eq 0 -and $taskRun.runtimeErrors -eq 0 -and $taskRun.captures -eq 6 -and $taskErrors.Count -eq 0
[ordered]@{recordedUtc=[DateTime]::UtcNow.ToString('o');passed=$taskPassed;wallSeconds=$taskWatch.Elapsed.TotalSeconds;sampledPeakWorkingSetBytes=$taskPeak;sampleIntervalMs=500;mode='Hidden-window full AI run; own Camera RenderTexture captures exclude IMGUI; not a GPU benchmark';result=$taskRun;logExceptionLines=$taskErrors.Count} | ConvertTo-Json -Depth 4 | Out-File -LiteralPath (Join-Path $taskRoot 'Evidence/runtime-validation.json') -Encoding utf8
Get-Content -LiteralPath (Join-Path $taskRoot 'Evidence/runtime-validation.json')
if (!$taskPassed) { throw 'Runtime validation failed; see Evidence/runtime-validation.json and player-smoke.log' }
