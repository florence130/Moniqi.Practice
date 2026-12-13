$ErrorActionPreference='Stop'
$driver=Join-Path $PSScriptRoot 'Verify-DsrNativeFlow.ps1'
$tokens=$null;$errors=$null;[Management.Automation.Language.Parser]::ParseFile($driver,[ref]$tokens,[ref]$errors)|Out-Null
if($errors.Count){throw 'Driver parser failed.'}
$results=@()
foreach($case in @('success','unknown-start','control-restore-failure','runtime-change','leave-failure')){
    $result=(& $driver -VerifyControlsOnly -MockScenario $case | Out-String | ConvertFrom-Json)
    $requests=@(Get-ChildItem -LiteralPath $result.evidence -Filter '*.request.json'|Sort-Object Name|ForEach-Object {,@(Get-Content $_.FullName -Raw|ConvertFrom-Json)})
    foreach($action in @('--enter','--start','--jump','--restart','--leave')){if(@($requests|Where-Object {$_[0] -eq $action}).Count -gt 1){throw "Repeated $action"}}
    if($case -in @('success','unknown-start')){
        if($result.outcome -ne 'controls-verified' -or !$result.settingsRestored -or !$result.offlineConfirmed){throw 'Control success/restoration failed.'}
        foreach($name in @('role-zero','role-restored','preset-alternative','preset-restored','p1-native-actors','jump-p7','restart-p7')){if(!(Test-Path (Join-Path $result.evidence "$name.json"))){throw "Missing $name evidence"}}
        $start=($requests|Where-Object {$_[0] -eq '--start'})
        $p1=Get-Content (Join-Path $result.evidence 'p1-native-actors.json') -Raw|ConvertFrom-Json
        if($p1.playerRoleOverride -ne -1 -or !@($p1.npcPresets|Where-Object {$_.id -eq 'war' -and $_.selectedRoles -contains 0}).Count){throw 'Configuration was not restored before start.'}
    }
    if($case -eq 'control-restore-failure'){
        if($result.outcome -ne 'failed' -or !$result.settingsRestored -or !$result.offlineConfirmed){throw 'Ready recovery failed.'}
        if(@($requests|Where-Object {$_[0] -eq '--start'}).Count){throw 'Started with unrestored configuration.'}
    }
    if($case -in @('runtime-change','leave-failure') -and $result.settingsRestored){throw 'Unsafe recovery reported success.'}
    $results+=@{case=$case;passed=$true;evidence=$result.evidence}
}
$results|ConvertTo-Json -Depth 6
