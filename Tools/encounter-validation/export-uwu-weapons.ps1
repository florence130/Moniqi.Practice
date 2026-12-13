#Requires -Version 7.4
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$SqPack,
    [Parameter(Mandatory)][string]$OutputFile,
    [string]$DalamudHome = (Join-Path $PSScriptRoot '../NativeHostCN/Dalamud')
)
$ErrorActionPreference = 'Stop'
[void][Reflection.Assembly]::LoadFrom((Join-Path $DalamudHome 'Lumina.dll'))
[void][Reflection.Assembly]::LoadFrom((Join-Path $DalamudHome 'Lumina.Excel.dll'))
$game = [Lumina.GameData]::new((Resolve-Path -LiteralPath $SqPack).Path, [Lumina.LuminaOptions]::new())
try {
    $cn = [Lumina.Data.Language]::ChineseSimplified
    $duty = $game.GetExcelSheet[Lumina.Excel.Sheets.ContentFinderCondition]($cn, 'ContentFinderCondition').GetRow(539)
    if ($duty.TerritoryType.RowId -ne 777 -or $duty.ClassJobLevelSync -ne 70 -or $duty.ItemLevelSync -ne 375) { throw 'Unexpected duty sync.' }
    $level = $game.GetExcelSheet[Lumina.Excel.Sheets.ItemLevel]([Lumina.Data.Language]::None, 'ItemLevel').GetRow($duty.ItemLevelSync)
    $items = $game.GetExcelSheet[Lumina.Excel.Sheets.Item]($cn, 'Item')
    $examples = [ordered]@{ PLD=21493; MNK=21494; WAR=21495; DRG=21496; BRD=21497; NIN=21498; DRK=21499; MCH=21500;
        WHM=21501; BLM=21502; SMN=21503; SCH=21504; AST=21505; SAM=21506; RDM=21507; GNB=52606; DNC=52607;
        RPR=52608; SGE=52609; VPR=52610; PCT=52611 }
    $weapons = foreach ($entry in $examples.GetEnumerator()) {
        $w = $items.GetRow($entry.Value)
        $job = $entry.Key
        if ($w.LevelItem.RowId -ne $level.RowId -or $w.LevelEquip -ne 70 -or $w.EquipSlotCategory.RowId -notin (1,13) -or
            !$w.ClassJobCategory.Value.$job -or $w.DamagePhys -le 0 -or $w.Delayms -le 0) { throw "Invalid reference weapon for $job." }
        [ordered]@{ job=$job; item=$w.RowId; name=$w.Name.ExtractText(); physicalDamage=$w.DamagePhys;
            magicDamage=$w.DamageMag; autoAttackDelayMs=$w.Delayms }
    }
    [ordered]@{ duty=$duty.RowId; territory=$duty.TerritoryType.RowId; levelSync=$duty.ClassJobLevelSync;
        itemLevelSync=$level.RowId; itemLevelPhysicalDamage=$level.PhysicalDamage; itemLevelMagicalDamage=$level.MagicalDamage;
        source='Installed CN ItemLevel and Item sheets. Reference equipment examples for each job.';
        weapons=@($weapons) } | ConvertTo-Json -Depth 5 | Set-Content -Encoding utf8 -LiteralPath $OutputFile
} finally { $game.Dispose() }
