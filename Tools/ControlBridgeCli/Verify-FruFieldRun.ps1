[CmdletBinding()]
param(
    [string]$RunName = 'bard-p2',
    [int]$Job = 23,
    [ValidateRange(1, 7200)][int]$Seconds = 230,
    [string]$Phase = 'FruEncounterScenario.P2',
    [string]$Stage = $PSScriptRoot
)

& Tools/ControlBridgeCli/Verify-EncounterFieldRun.ps1 -Duty fru -RunName $RunName -Job $Job -Seconds $Seconds -Phase $Phase -Stage $Stage
