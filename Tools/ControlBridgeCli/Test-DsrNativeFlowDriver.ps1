$ErrorActionPreference='Stop'
$driver=Join-Path $PSScriptRoot 'Verify-DsrNativeFlow.ps1'
$tokens=$null;$parseErrors=$null
[Management.Automation.Language.Parser]::ParseFile($driver,[ref]$tokens,[ref]$parseErrors)|Out-Null
if($parseErrors.Count){throw 'Driver parse failed.'}
$checked=@()
foreach($case in @('success','unknown-start','runtime-change','timeout','leave-failure','pid-mismatch')){
    $result=(& $driver -MockScenario $case -MaxDurationSeconds 2 -PollSeconds 1 | Out-String | ConvertFrom-Json)
    $requests=@(Get-ChildItem -LiteralPath $result.evidence -Filter '*.request.json' | Sort-Object Name | ForEach-Object {,@(Get-Content -LiteralPath $_.FullName -Raw | ConvertFrom-Json)})
    $starts=@($requests | Where-Object {$_[0] -eq '--start'})
    $enters=@($requests | Where-Object {$_[0] -eq '--enter'})
    $leaves=@($requests | Where-Object {$_[0] -eq '--leave'})
    if($starts.Count -gt 1 -or $enters.Count -gt 1 -or $leaves.Count -gt 1){throw "Mutation repeated: $case"}
    switch($case){
        {$_ -in @('success','unknown-start')} {if($result.outcome -ne 'completed' -or !$result.settingsRestored){throw "Completion failed: $case"}}
        'runtime-change' {if($leaves.Count -or $result.settingsRestored){throw 'New runtime received old leave.'}}
        'timeout' {if($result.outcome -ne 'timeout' -or !$result.offlineConfirmed){throw 'Timeout handling incorrect.'}}
        'leave-failure' {if($result.offlineConfirmed -or $result.settingsRestored){throw 'Failed leave falsely restored.'}}
        'pid-mismatch' {if($requests.Count){throw 'PID mismatch sent request.'}}
    }
    if($case -eq 'unknown-start'){
        $receipts=@($requests | Where-Object {$_[0] -eq '--receipt'})
        if($receipts.Count -ne 1){throw 'Unknown command must query once in this fixture.'}
        $startFile=Get-ChildItem -LiteralPath $result.evidence -Filter '*.request.json' | Where-Object {(Get-Content $_.FullName -Raw|ConvertFrom-Json)[0] -eq '--start'}
        $stderr=Get-Content ($startFile.FullName.Replace('.request.json','.stderr.txt')) -Raw
        if($stderr -notmatch ('commandId='+[regex]::Escape($receipts[0][1]))){throw 'Queried wrong command identity.'}
    }
    $checked+=@{case=$case;evidence=$result.evidence;passed=$true}
}
$checked | ConvertTo-Json -Depth 5
