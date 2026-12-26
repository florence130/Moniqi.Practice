# Offline export. Supply xivgear /fulldata responses with partyBonus=5 as <job>.json.
# Source keys and the zero-based set indices are recorded in the exported rows.
param(
    [Parameter(Mandatory)][string]$InputDirectory,
    [Parameter(Mandatory)][string]$FrameworkDirectory,
    [Parameter(Mandatory)][string]$SqPackDirectory,
    [string]$Output = "$PSScriptRoot/../../Sources/Combat/Rules/cn-2026.10.06/equipment-100-raid790-v1.json"
)
$ErrorActionPreference = 'Stop'
foreach ($library in 'Lumina.dll', 'Lumina.Excel.dll') {
    [void][Reflection.Assembly]::LoadFrom((Join-Path $FrameworkDirectory $library))
}
$sources = @{
    whm = '73551d94-354a-4e30-9205-5d52d2efaf3f'
    blm = '08698620-8f30-42df-b4c8-df525fe78a95'
    sch = 'ffd3b151-f71a-43dd-a201-470637ba9abf'
    ast = '5ee77798-4286-47cd-8ee7-b5872f25165c'
    sge = '5a21d4d0-b46d-4f3a-92c1-b49b36455af9'
}
$data = [Lumina.GameData]::new($SqPackDirectory, [Lumina.LuminaOptions]::new())
try {
    $cn = [Lumina.Data.Language]::ChineseSimplified
    $items = $data.GetExcelSheet[Lumina.Excel.Sheets.Item]($cn, 'Item')
    $jobs = $data.GetExcelSheet[Lumina.Excel.Sheets.ClassJob]($cn, 'ClassJob')
    $duty = $data.GetExcelSheet[Lumina.Excel.Sheets.ContentFinderCondition]($cn, 'ContentFinderCondition').GetRow(1094)
    if ($duty.TerritoryType.RowId -ne 1363 -or $duty.ClassJobLevelSync -ne 100 -or
        $duty.ItemLevelSync -ne 0 -or $duty.FixedItemLevelSync -or $duty.ItemLevelRequired -ne 0) {
        throw 'Revisit this preset for the installed duty revision.'
    }
    $results = [ordered]@{}
    foreach ($id in (19..25) + @(27,28) + (30..35) + (37..42)) {
        $job = $jobs.GetRow($id)
        $key = $job.Abbreviation.ExtractText().ToLowerInvariant()
        $source = $sources[$key] ?? "bis/$key/current"
        $sheet = Get-Content -LiteralPath "$InputDirectory/$key.json" -Raw | ConvertFrom-Json -AsHashtable
        if ($sheet.job -ne $key -or $sheet.level -ne 100 -or $sheet.partyBonus -ne 5) { throw "Invalid sheet for $key" }
        $set = switch ($key) {
            'whm' { $sheet.sets[3] } # 2.43 with the raid ring
            'blm' { $sheet.sets[4] } # 2.41 high critical hit
            default { $sheet.sets | Where-Object { $_.items.Weapon.id -in (49658..49678) } | Select-Object -First 1 }
        }
        if (!$set) { throw "Missing a raid weapon set for $key." }
        $s = $set.computedStats
        $primary = $s.jobStats.mainStat
        $primaryId = @{strength=1; dexterity=2; intelligence=4; mind=5}[$primary]
        $base = $s.gearStats[$primary]
        $weapon = $items.GetRow($set.items.Weapon.id)
        $delay = [int]($s.weaponDelay * 1000)
        $medicine = @{strength=49234; dexterity=49235; intelligence=49237; mind=49238}[$primary]
        $potion = $items.GetRow($medicine)
        $food = $items.GetRow($set.food)
        if ($s.job -ne $key -or !$medicine -or $primaryId -ne $job.PrimaryStat -or
            !$potion.CanBeHq -or $potion.ItemUICategory.RowId -ne 44 -or $potion.ItemAction.RowId -eq 0 -or
            !$food.CanBeHq -or $food.ItemUICategory.RowId -ne 46 -or $food.ItemAction.RowId -eq 0 -or
            $s.effectiveMedicineBonuses[$primary] -ne 0 -or $s.baseMainStatPlusRace -le 0 -or
            $s.effectiveFoodBonuses.vitality -le 0 -or $s.effectiveFoodBonuses[$primary] -ne 0 -or
            $s[$primary] -ne [math]::Floor($base * 105 / 100) -or $s.wdPhys -ne 158 -or
            $weapon.DamagePhys -ne 158 -or $weapon.DamageMag -ne $s.wdMag -or ($primaryId -ge 4 -and $s.wdMag -ne 158) -or
            $weapon.Delayms -ne $delay -or $weapon.RowId -notin (49658..49678) -or
            $set.items.Contains('OffHand') -ne ($key -eq 'pld') -or
            $set.items.Count -ne $(if ($key -eq 'pld') { 12 } else { 11 })) { throw "Invalid $key stats or weapon." }
        $hp = 40 * $job.ModifierHitPoints + [math]::Floor(($s.vitality - 440) * $(if ($job.Role -eq 1) { 430 } else { 301 }) / 10)
        if ($hp -ne $s.hp) { throw "Invalid $key maximum HP." }
        $pieces = [ordered]@{}
        foreach ($slot in ($set.items.Keys | Sort-Object)) {
            $piece = $set.items[$slot]
            $row = $items.GetRow($piece.id)
            $level = if ($slot -in 'Weapon','OffHand') { 795 } else { 790 }
            if ($row.LevelItem.RowId -ne $level -or !$row.ClassJobCategory.Value.$key -or
                $piece.materia.Count -ne $row.MateriaSlotCount -or
                @($piece.materia | Where-Object { $_.id -notin 41771,41772,41773,41774,41781,41782 }).Count) {
                throw "Invalid $key item or melds in $slot ($($row.RowId))."
            }
            $pieces[$slot] = @($piece.id) + @($piece.materia | ForEach-Object { $_.id })
        }
        $results["$id"] = [ordered]@{
            job=$id; strength=$s.strength; dexterity=$s.dexterity; intelligence=$s.intelligence; mind=$s.mind
            medicineItem=$medicine; foodActiveAtCapture=$true; medicineActiveAtCapture=$false
            piety=$s.piety; criticalHit=$s.crit; directHit=$s.dhit; determination=$s.determination
            tenacity=$s.tenacity; skillSpeed=$s.skillspeed; spellSpeed=$s.spellspeed; hp=$s.hp
            raidSet=[ordered]@{
                source=$source; index=[array]::IndexOf($sheet.sets, $set); food=$set.food
                weapon=$weapon.RowId; delayMs=$delay; ownerBase=$s.baseMainStatPlusRace
                beforeParty=$base; vitality=$s.vitality; tribe=$sheet.race; pieces=$pieces
            }
        }
    }
    if ($results.Count -ne 21) { throw 'Missing combat jobs.' }
    [ordered]@{
        version='combat-100-raid790-weapon795-v1'; level=100; itemLevel=790
        weaponLevel=795; weaponDamage=158; partyBonus=5; jobs=$results
    } | ConvertTo-Json -Depth 8 | Set-Content -LiteralPath $Output -Encoding utf8NoBOM
}
finally { $data.Dispose() }
