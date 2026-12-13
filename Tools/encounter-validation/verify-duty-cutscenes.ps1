#Requires -Version 7.4
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$SqPack,
    [string]$DalamudHome = (Join-Path $PSScriptRoot '../NativeHostCN/Dalamud'),
    [switch]$IncludeShotTracks,
    [string]$OutputFile
)

$ErrorActionPreference = 'Stop'
[void][Reflection.Assembly]::LoadFrom((Join-Path $DalamudHome 'Lumina.dll'))
[void][Reflection.Assembly]::LoadFrom((Join-Path $DalamudHome 'Lumina.Excel.dll'))

function Get-ResourceCensus([byte[]]$Bytes, [Lumina.GameData]$Game) {
    $ascii = [Text.Encoding]::ASCII
    $entries = [BitConverter]::ToUInt32($Bytes, 8)
    for ($i = 0; $i -lt $entries; $i++) {
        $entry = 12 + 16 * $i
        if ($ascii.GetString($Bytes, $entry, 4) -cne 'CTRL') { continue }
        $field = $entry + 8
        $start = [long]$field + [BitConverter]::ToUInt32($Bytes, $field)
        $end = $start + [BitConverter]::ToUInt32($Bytes, $field + 4)
        if ($start + 8 -gt $end -or $end -gt $Bytes.Length) { throw 'Invalid scene resource directory.' }
        $table = $start + [BitConverter]::ToUInt32($Bytes, $start)
        $count = [BitConverter]::ToUInt32($Bytes, $start + 4)
        if ($count -eq 0 -or $table + 8L * $count -gt $end) { throw 'Truncated scene resource table.' }
        $paths = [Collections.Generic.HashSet[string]]::new([StringComparer]::OrdinalIgnoreCase)
        for ($j = 0; $j -lt $count; $j++) {
            $field = $table + 8 * $j
            $offset = $field + [BitConverter]::ToInt32($Bytes, $field)
            if ($offset -lt $start -or $offset -ge $end) { throw 'Invalid scene resource path offset.' }
            $zero = [Array]::IndexOf($Bytes, [byte]0, [int]$offset, [int]($end - $offset))
            if ($zero -le $offset) { throw 'Invalid scene resource path.' }
            [void]$paths.Add($ascii.GetString($Bytes, $offset, $zero - $offset))
        }
        $missing = @($paths | Where-Object { !$Game.FileExists($_) } | Sort-Object)
        if ($missing.Count) { throw ("Missing {0} original resources, including {1}" -f $missing.Count, ($missing | Select-Object -First 1)) }
        return [pscustomobject]@{ records = $count; uniquePaths = $paths.Count; installed = $paths.Count }
    }
    throw 'Missing scene resource table.'
}
function Get-ShotChannels([byte[]]$Bytes, [int]$Record, [int]$Payload, [int]$Limit) {
    $base = $Record + 12L
    $table = $base + [BitConverter]::ToUInt32($Bytes, $Record + 12)
    $count = [BitConverter]::ToUInt32($Bytes, $Record + 16)
    $end = $base + [BitConverter]::ToUInt32($Bytes, $Record + 24)
    $rows = $table + 16L * $count
    if ($table -lt $Payload -or $rows -gt $end -or $end -gt $Limit) { throw 'Camera curves outside timeline.' }
    for ($j = 0; $j -lt $count; $j++) {
        $field = $table + 16 * $j
        $size = [BitConverter]::ToUInt32($Bytes, $field + 12)
        $first = $field + [BitConverter]::ToUInt32($Bytes, $field + 8)
        if ($first -ne $rows -or $first + 24L * $size -gt $end) { throw 'Invalid camera key range.' }
        $keys = @(for ($k = 0; $k -lt $size; $k++) {
            $p = $first + 24 * $k
            $values = @(foreach ($offset in 4,8,12,16,20) {
                $v = [BitConverter]::ToSingle($Bytes, $p + $offset)
                if (![float]::IsFinite($v)) { throw 'Invalid camera key value.' }
                $v
            })
            ,(@([BitConverter]::ToUInt32($Bytes, $p)) + $values)
        })
        # Key columns are type, frame, reciprocal interval, value and two tangent fields.
        # Some cameras start before the track origin. Preserve their signed fractional frame.
        for ($k = 0; $k -lt $keys.Count; $k++) {
            $inverse = $keys[$k][2]
            if ($k + 1 -eq $keys.Count) {
                if ($inverse -ne 0) { throw 'Final camera key has another interval.' }
                continue
            }
            $delta = [double]$keys[$k + 1][1] - $keys[$k][1]
            if ($delta -le 0 -or [Math]::Abs($delta * $inverse - 1) -gt .0002) {
                throw 'Invalid camera curve frame interval.'
            }
        }
        [pscustomobject]@{ group = [BitConverter]::ToUInt32($Bytes, $field); channel = [BitConverter]::ToUInt32($Bytes, $field + 4); keys = @($keys) }
        $rows += 24 * $size
    }
    if ($rows -ne $end) { throw 'Unconsumed camera key data.' }
}

function Get-SceneEnvironment([byte[]]$Bytes, [Lumina.GameData]$Game) {
    $ascii = [Text.Encoding]::ASCII
    $result = [ordered]@{}
    $count = [BitConverter]::ToUInt32($Bytes, 8)
    for ($i = 0; $i -lt $count; $i++) {
        $entry = 12 + 16 * $i
        $tag = $ascii.GetString($Bytes, $entry, 4)
        if ($tag -cnotin 'CTDS', 'CTIS') { continue }
        $start = $entry + 8L + [BitConverter]::ToUInt32($Bytes, $entry + 8)
        $size = [BitConverter]::ToUInt32($Bytes, $entry + 12)
        if ($size -lt 9 -or $start + $size -gt $Bytes.Length) { throw "Truncated $tag descriptor." }
        $field = [BitConverter]::ToUInt32($Bytes, $start)
        if ($field -lt 8 -or $field -ge $size) { throw "Invalid $tag name offset." }
        $zero = [Array]::IndexOf($Bytes, [byte]0, [int]($start + $field), [int]($size - $field))
        if ($zero -lt 0) { throw "Unterminated $tag name." }
        $name = $ascii.GetString($Bytes, $start + $field, $zero - $start - $field)
        if ($tag -ceq 'CTIS') { $result.textSheet = $name; continue }
        $path = "bg/$name.lvb"
        if (!$Game.FileExists($path)) { throw "Missing original stage $path." }
        $result.stage = $path
    }
    if (!$result.Contains('stage') -or !$result.Contains('textSheet')) { throw 'Incomplete scene environment.' }
    [pscustomobject]$result
}

function Get-SceneParts([byte[]]$Bytes, [int]$TimelineCount) {
    $count = [BitConverter]::ToUInt32($Bytes, 8)
    for ($i = 0; $i -lt $count; $i++) {
        $entry = 12 + 16 * $i
        if ([Text.Encoding]::ASCII.GetString($Bytes, $entry, 4) -cne 'CTCB') { continue }
        $start = $entry + 8L + [BitConverter]::ToUInt32($Bytes, $entry + 8)
        $nodes = [BitConverter]::ToUInt32($Bytes, $entry + 12)
        if ($nodes -eq 0 -or $start + 24L * $nodes -gt $Bytes.Length) { throw 'Truncated scene parts.' }
        $end = $start + [BitConverter]::ToUInt32($Bytes, $start)
        if ($end -gt $Bytes.Length -or $end -lt $start + 24L * $nodes) { throw 'Invalid scene part table.' }
        for ($j = 0; $j -lt $nodes; $j++) {
            $node = $start + 8 + 24 * $j
            $index = [BitConverter]::ToUInt32($Bytes, $node)
            $kind = [BitConverter]::ToUInt16($Bytes, $node + 6)
            $edges = [BitConverter]::ToUInt32($Bytes, $node + 12)
            $table = $node - 8 + [BitConverter]::ToUInt32($Bytes, $node + 8)
            if ($table + 16L * $edges -gt $end) { throw 'Invalid scene branch table.' }
            $branches = @(for ($k = 0; $k -lt $edges; $k++) {
                $edge = $table + 16 * $k
                $offset = $edge + [BitConverter]::ToUInt32($Bytes, $edge + 8)
                $length = [BitConverter]::ToUInt32($Bytes, $edge + 12)
                if ($offset + 4L * $length -gt $end) { throw 'Invalid scene branch list.' }
                $next = @(for ($n = 0; $n -lt $length; $n++) {
                    $target = [BitConverter]::ToUInt32($Bytes, $offset + 4 * $n)
                    if ($target -ge $nodes) { throw 'Invalid scene branch target.' }
                    $target
                })
                [pscustomobject]@{ next = $next }
            })
            if ($kind -in 0,1 -and $index -ge $TimelineCount) { throw 'Invalid scene timeline selection.' }
            [pscustomobject]@{ node = $j; kind = $kind; index = $index; branches = $branches }
        }
        return
    }
    throw 'Missing scene part table.'
}

# Publish absolute times only along the unambiguous sequence. A branch or a non-timeline
# node needs director state before its successor can be placed on a playback clock.
function Get-LinearTimelinePrefix($Parts, $Timelines) {
    $seen = [Collections.Generic.HashSet[int]]::new()
    $node = 0
    $startFrame = 0
    while ($seen.Add($node)) {
        $part = $Parts[$node]
        if ($part.kind -notin 0,1) { break }
        $timeline = $Timelines[$part.index]
        [pscustomobject]@{ node = $node; timeline = $part.index; startFrame = $startFrame; durationFrames = $timeline.durationFrames }
        $startFrame += $timeline.durationFrames
        if ($part.branches.Count -ne 1 -or $part.branches[0].next.Count -ne 1) { break }
        $node = $part.branches[0].next[0]
    }
}

function Get-SceneTimeline([byte[]]$Bytes) {
    $ascii = [Text.Encoding]::ASCII
    if ($Bytes.Length -lt 12 -or $ascii.GetString($Bytes, 0, 4) -cne 'CUTB' -or
        [BitConverter]::ToUInt32($Bytes, 4) -ne $Bytes.Length) { throw 'Invalid CUTB header.' }
    $count = [BitConverter]::ToUInt32($Bytes, 8)
    if (12L + 16L * $count -gt $Bytes.Length) { throw 'Truncated CUTB directory.' }
    for ($i = 0; $i -lt $count; $i++) {
        $entry = 12 + 16 * $i
        if ($ascii.GetString($Bytes, $entry, 4) -cne 'CTTL') { continue }
        $field = $entry + 8
        $start = [long]$field + [BitConverter]::ToUInt32($Bytes, $field)
        $size = [BitConverter]::ToUInt32($Bytes, $field + 4)
        if ($start -lt 12L + 16L * $count -or $size -lt 12 -or $start + $size -gt $Bytes.Length -or
            $ascii.GetString($Bytes, $start, 4) -cne 'TMLB' -or [BitConverter]::ToUInt32($Bytes, $start + 4) -ne $size) {
            throw "Invalid embedded scene timeline at directory entry $i."
        }
        $commands = [BitConverter]::ToUInt32($Bytes, $start + 8)
        if ($commands -eq 0 -or 8L * $commands -gt $size - 12) { throw 'Invalid timeline record count.' }
        $position = $start + 12
        $duration = $null
        $tags = @{}
        $clips = [Collections.Generic.List[object]]::new()
        $curves = @{}
        $parents = @{}
        for ($j = 0; $j -lt $commands; $j++) {
            if ($position + 8 -gt $start + $size) { throw 'Truncated timeline record header.' }
            $tag = $ascii.GetString($Bytes, $position, 4)
            $recordBytes = [BitConverter]::ToUInt32($Bytes, $position + 4)
            if ($recordBytes -lt 8 -or $position + $recordBytes -gt $start + $size) { throw "Invalid timeline record $tag." }
            if ($IncludeShotTracks) {
                if ($tag -ceq 'TMDH') {
                    if ($recordBytes -lt 16 -or $null -ne $duration) { throw 'Invalid timeline duration header.' }
                    $duration = [BitConverter]::ToInt16($Bytes, $position + 12)
                    if ($duration -lt 0) { throw 'Negative timeline duration.' }
                }
                if ($tag -cin 'TMAC','TMTR') {
                    $field = if ($tag -ceq 'TMAC') { 20 } else { 12 }
                    if ($recordBytes -lt $field + 8) { throw 'Truncated timeline ownership record.' }
                    $children = $position + 8L + [BitConverter]::ToInt32($Bytes, $position + $field)
                    $childCount = [BitConverter]::ToUInt32($Bytes, $position + $field + 4)
                    if ($childCount -and ($children -lt $start -or $children + 2L * $childCount -gt $start + $size)) {
                        throw 'Invalid timeline child list.'
                    }
                    $parent = @{ kind = $tag; id = [int][BitConverter]::ToUInt16($Bytes, $position + 8)
                        frame = [int][BitConverter]::ToInt16($Bytes, $position + 10) }
                    for ($child = 0; $child -lt $childCount; $child++) {
                        $parents.Add([int][BitConverter]::ToUInt16($Bytes, $children + 2 * $child), $parent)
                    }
                }
                if ($tag -ceq 'TMFC') {
                    if ($recordBytes -lt 32) { throw 'Truncated curve header.' }
                    $curves.Add([int][BitConverter]::ToUInt16($Bytes, $position + 8), $position)
                }
                if ($tag -ceq 'C126') {
                    if ($recordBytes -lt 28) { throw 'Truncated cutscene screen image.' }
                    $clips.Add([ordered]@{ type = $tag; id = [BitConverter]::ToUInt16($Bytes, $position + 8)
                        trackFrame = [BitConverter]::ToInt16($Bytes, $position + 10)
                        screenImage = [BitConverter]::ToUInt32($Bytes, $position + 24) })
                }
                if ($tag -ceq 'C066') {
                    if ($recordBytes -lt 24) { throw 'Truncated territory title cue.' }
                    $clips.Add([ordered]@{ type = $tag; id = [BitConverter]::ToUInt16($Bytes, $position + 8)
                        trackFrame = [BitConverter]::ToInt16($Bytes, $position + 10)
                        territory = [BitConverter]::ToUInt32($Bytes, $position + 20) })
                }
                if ($tag -cin 'C004','C010','C048','C063') {
                    $field = switch ($tag) { 'C004' {24} 'C010' {32} 'C048' {44} 'C063' {20} }
                    if ($recordBytes -lt [Math]::Max(28, $field + 4)) { throw 'Truncated clip header.' }
                    $offset = $position + 8L + [BitConverter]::ToInt32($Bytes, $position + $field)
                    if ($offset -lt $start -or $offset -ge $start + $size) { throw 'Invalid clip name offset.' }
                    $zero = [Array]::IndexOf($Bytes, [byte]0, [int]$offset, [int]($start + $size - $offset))
                    if ($zero -lt $offset) { throw 'Unterminated clip name.' }
                    $clip = [ordered]@{ type = $tag; id = [BitConverter]::ToUInt16($Bytes, $position + 8)
                        trackFrame = [BitConverter]::ToInt16($Bytes, $position + 10); durationFrames = [BitConverter]::ToInt32($Bytes, $position + 12)
                        name = $ascii.GetString($Bytes, $offset, $zero - $offset) }
                    if ($tag -ceq 'C048') {
                        $clip.Remove('durationFrames')
                        $clip.enabled = [BitConverter]::ToInt32($Bytes, $position + 12) -ne 0
                        $table = $position + 8L + [BitConverter]::ToInt32($Bytes, $position + 36)
                        $entries = [BitConverter]::ToUInt32($Bytes, $position + 40)
                        if ($entries -and ($table -lt $start -or $table + 12L * $entries -gt $start + $size)) {
                            throw 'Subtitle language table outside timeline.'
                        }
                        # C048 stores enabled, milliseconds and a third field per language. CHS is slot 4.
                        $clip.chineseDurationMs = 0
                        if ($entries -gt 4 -and [BitConverter]::ToInt32($Bytes, $table + 48) -ne 0) {
                            $clip.chineseDurationMs = [BitConverter]::ToInt32($Bytes, $table + 52)
                            if ($clip.chineseDurationMs -lt 0) { throw 'Negative subtitle duration.' }
                        }
                    }
                    if ($tag -ceq 'C004') { $clip.curveId = [int][BitConverter]::ToInt32($Bytes, $position + 20) }
                    if ($tag -ceq 'C063') { $clip.soundIndex = [BitConverter]::ToInt32($Bytes, $position + 24) }
                    $clips.Add($clip)
                }
            }
            $tags[$tag]++
            $position += $recordBytes
        }
        $timeline = [ordered]@{ bytes = $size; records = $commands; cameras = [int]$tags.C004
            motions = [int]$tags.C010; placements = [int]$tags.C018; sounds = [int]$tags.C063 }
        if ($IncludeShotTracks) {
            foreach ($clip in $clips) {
                $track = $parents[[int]$clip.id]
                if (!$track -or $track.kind -cne 'TMTR') { throw 'Clip has no owning track.' }
                $actor = $parents[$track.id]
                if ($actor -and $actor.kind -cne 'TMAC') { throw 'Unexpected track parent.' }
                $clip.trackId = $track.id
                $clip.actorId = if ($actor) { $actor.id } else { $null }
                $clip.timelineFrame = if ($actor) { $actor.frame + $track.frame + $clip.trackFrame } else { $null }
                if ($clip.type -cne 'C004') { continue }
                if (!$curves.ContainsKey($clip.curveId)) { throw "Unresolved camera curve $($clip.curveId)." }
                $clip.channels = @(Get-ShotChannels $Bytes $curves[$clip.curveId] $position ($start + $size))
            }
            if ($null -eq $duration) { throw 'Missing timeline duration header.' }
            $timeline.durationFrames = $duration
            $timeline.clips = $clips.ToArray()
        }
        [pscustomobject]$timeline
    }
}

$data = [Lumina.GameData]::new((Resolve-Path -LiteralPath $SqPack).Path, [Lumina.LuminaOptions]::new())
try {
    $cn = [Lumina.Data.Language]::ChineseSimplified
    $journals = $data.GetExcelSheet[Lumina.Excel.Sheets.CompleteJournal]($cn, 'CompleteJournal')
    $journalKeys = $data.GetExcelSheet[Lumina.Excel.RawRow]($cn, 'CompleteJournal')
    $instances = $data.GetExcelSheet[Lumina.Excel.Sheets.InstanceContent]($cn, 'InstanceContent')
    $conditions = $data.GetExcelSheet[Lumina.Excel.Sheets.ContentFinderCondition]($cn, 'ContentFinderCondition')
    $catalog = $data.GetExcelSheet[Lumina.Excel.Sheets.Cutscene]([Lumina.Data.Language]::None, 'Cutscene')
    $duties = foreach ($key in @(@(7689, 788, 30106, 2866, 2867), @(7766, 1006, 30143, 3559, 3560), @(7555, 539, 30067, 1789, 1790))) {
        $journalId, $conditionId, $instanceId, $opening, $ending = $key
        $journal = $journals.GetRow($journalId)
        $instance = $instances.GetRow($instanceId)
        $name = $journal.Name.ExtractText()
        $slots = @($journal.Cutscene | ForEach-Object RowId)
        if ($journalKeys.GetRow($journalId).ReadUInt32Column(0) -ne $conditionId -or
            $instance.ContentFinderCondition.RowId -ne $conditionId -or $instance.Cutscene.RowId -ne $opening -or
            [string]::IsNullOrWhiteSpace($name) -or $name -cne $conditions.GetRow($conditionId).Name.ExtractText() -or
            $slots[0] -ne $opening -or $slots[1] -ne $ending -or @($slots | Where-Object { $_ -ne 0 }).Count -ne 2) {
            throw "Duty, instance and journal no longer agree for journal row $journalId."
        }
        $scenes = foreach ($slot in 0..1) {
            $id = $slots[$slot]
            $path = 'cut/' + $catalog.GetRow($id).Path.ExtractText() + '.cutb'
            $asset = $data.GetFile($path)
            if ($null -eq $asset) { throw "Missing scene $id at $path." }
            $timelines = @(Get-SceneTimeline $asset.Data)
            if ($timelines.Count -eq 0) { throw "Scene $id has no embedded shot timelines." }
            foreach ($channel in 'cameras', 'motions', 'placements', 'sounds') {
                if (($timelines | Measure-Object -Property $channel -Sum).Sum -lt 1) { throw "Scene $id has no authored $channel." }
            }
            $scene = [ordered]@{ slot = $slot; row = $id; path = $path; bytes = $asset.Data.Length
                sha256 = [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($asset.Data)); timelines = $timelines; resources = Get-ResourceCensus $asset.Data $data }
            if ($IncludeShotTracks) {
                $scene.parts = @(Get-SceneParts $asset.Data $timelines.Count)
                $scene.linearPrefix = @(Get-LinearTimelinePrefix $scene.parts $timelines)
                $scene.environment = Get-SceneEnvironment $asset.Data $data
                $captions = @($timelines.clips | Where-Object { $_.type -ceq 'C048' -and $_.name })
                if ($captions.Count) {
                    if (!$scene.environment.textSheet) { throw "Scene $id has subtitle keys without a text sheet." }
                    $sheet = $data.GetExcelSheet[Lumina.Excel.RawRow]($cn, $scene.environment.textSheet)
                    $lines = [Collections.Generic.Dictionary[string,string]]::new([StringComparer]::Ordinal)
                    foreach ($row in $sheet) {
                        $key = $row.ReadStringColumn(0).ExtractText()
                        if ($key) { $lines.Add($key, $row.ReadStringColumn(1).ExtractText()) }
                    }
                    foreach ($caption in $captions) {
                        if (!$lines.ContainsKey($caption.name)) { throw "Missing subtitle key $($caption.name) in scene $id." }
                        $caption.chineseText = $lines[$caption.name]
                        if ($caption.name -cmatch '^TEXT_(VOICEMAN)_([0-9]+)_([0-9]+)_') {
                            $bank = $Matches[1].ToLowerInvariant()
                            $key = $bank + '_' + $Matches[2]
                            $line = $Matches[3]
                            $expansion = $path.Split('/')[1]
                            $folder = "cut/$expansion/sound/$($bank.Substring(0,6))/$key"
                            $caption.chineseVoice = @(foreach ($sex in 'm','f') {
                                $voice = "$folder/vo_${key}_${line}_${sex}_chs.scd"
                                if ($data.FileExists($voice)) { $voice }
                            })
                        }
                    }
                }
            }
            [pscustomobject]$scene
        }
        [pscustomobject]@{ journal = $journalId; duty = $conditionId; instance = $instanceId; name = $name; scenes = @($scenes) }
    }
    $version = Get-Content -LiteralPath (Join-Path $SqPack '../ffxivgame.ver') -Raw
    $json = [pscustomobject]@{ version = $version.Trim(); duties = @($duties) } | ConvertTo-Json -Depth 13
    if ($OutputFile) { [IO.File]::WriteAllText($OutputFile, $json) } else { $json }
} finally {
    $data.Dispose()
}
