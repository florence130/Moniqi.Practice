param([Parameter(Mandatory)][string]$SqPack,[Parameter(Mandatory)][string]$Stage,[Parameter(Mandatory)][string]$SceneData,[Parameter(Mandatory)][string]$Output)
$ErrorActionPreference='Stop'
$root=(Resolve-Path "$PSScriptRoot/../..").Path
$hostLib=Join-Path $root Tools/NativeHostCN/Dalamud
foreach ($name in 'Lumina','Lumina.Excel') { [void][Reflection.Assembly]::LoadFrom((Join-Path $hostLib "$name.dll")) }
$game=[Lumina.GameData]::new($SqPack)
try {
    $stageData=Get-Content -Raw -LiteralPath $Stage | ConvertFrom-Json -AsHashtable
    $catalog=Get-Content -Raw -LiteralPath $SceneData | ConvertFrom-Json -AsHashtable
    $scene=($catalog.duties | Where-Object duty -eq 1006).scenes | Where-Object row -eq 3560
    $data=$game.GetFile($scene.path).Data
    if ([Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($data)) -ne $scene.sha256) { throw 'Scene digest changed' }
    $parts=$scene.parts
    if (($parts[0].branches.Count -ne 1) -or (($parts[0].branches[0].next -join ',') -ne '2,3') -or $parts[2].branches[0].next[0] -ne 4 -or $parts[3].branches[0].next[0] -ne 4 -or $parts[4].kind -ne 2) { throw 'Unexpected party fork or join' }
    $camera=$parts[2].index; $party=$parts[3].index
    if ($scene.timelines[$party].durationFrames -ne $scene.timelines[$camera].durationFrames -or $scene.timelines[$party].cameras -ne 0 -or $scene.timelines[$party].sounds -ne 0) {throw 'Party timeline changed'}
    $cheers=@($scene.timelines[$party].clips | Where-Object { $_.type -eq 'C010' -and $_.name -eq 'cbem_joy' })
    if ($cheers.Count -ne 7 -or @($cheers.actorId | Sort-Object -Unique).Count -ne 7) {throw 'Expected seven distinct party cheers'}
    $stageData.partyTimeline=@($camera,$party)
    $gear=Get-Content -Raw -LiteralPath (Join-Path $root Native/Runtime/AnoMech/Core/Game/Party/TataruPartyAppearance.cs)
    $items=$game.GetExcelSheet[Lumina.Excel.Sheets.Item]([Lumina.Data.Language]::ChineseSimplified,'Item')
    # Default red mage practice roster. The player is the eighth seat.
    $jobs=@('DarkKnight','Paladin','WhiteMage','Scholar','Ninja','Reaper','Dancer','RedMage')
    $stageData.partyOutfits=@(foreach ($job in $jobs) {
        $pattern='(?s)\[JobId\.'+[Regex]::Escape($job)+'\]\s*=\s*\[(?<sets>.*?)\],'
        $block=[Regex]::Match($gear,$pattern).Groups['sets'].Value
        $ids=[Regex]::Match($block,'new\(100,\s*(?<ids>[\d, ]+)\)').Groups['ids'].Value
        $models=@(foreach ($id in ($ids -split ', ')) { $item=$items.GetRow([uint32]$id); if (!$item.ModelMain) {throw "Missing gear for $job"}; [uint64]$item.ModelMain })
        if ($models.Count -ne 5) {throw "Incomplete gear for $job"}
        ,$models
    })
    $stageData | ConvertTo-Json -Depth 20 | Set-Content -LiteralPath $Output -Encoding utf8NoBOM
} finally { $game.Dispose() }
