#Requires -Version 7.4
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$SqPack,
    [Parameter(Mandatory)][string]$SceneData,
    [Parameter(Mandatory)][string]$Video,
    [Parameter(Mandatory)][string]$OutputVideo,
    [Parameter(Mandatory)][string]$FFmpeg,
    [ValidateSet(3559,3560)][int]$Row = 3559,
    [string]$DalamudHome = (Join-Path $PSScriptRoot '../NativeHostCN/Dalamud')
)

$ErrorActionPreference = 'Stop'
$catalog = Get-Content -Raw -LiteralPath $SceneData | ConvertFrom-Json -AsHashtable
$scene = ($catalog.duties | Where-Object duty -eq 1006).scenes | Where-Object row -eq $Row
$parts = $scene.linearPrefix
$tag = 'C066'
if ($Row -eq 3560) {
    $tag = 'C126'
    # The visible ending follows the joining node before the final camera hold.
    $offset = 0
    $parts = @(foreach ($edge in @(@(0,2),@(2,4),@(4,1),@(1,-1))) {
        $node = $scene.parts | Where-Object node -eq $edge[0]
        $successors = @($node.branches | ForEach-Object { $_.next })
        if (!$node -or ($edge[1] -ge 0 -and $edge[1] -notin $successors) -or ($edge[1] -lt 0 -and $successors.Count)) { throw 'Ending route changed.' }
        if ($node.kind -in 0,1) {
            [pscustomobject]@{ timeline = $node.index; startFrame = $offset }
            $offset += $scene.timelines[$node.index].durationFrames
        }
    })
}
$cues = @(foreach ($part in $parts) {
    foreach ($clip in $scene.timelines[$part.timeline].clips) {
        if ($clip.type -eq $tag -and $null -ne $clip.timelineFrame) {
            [pscustomobject]@{ Frame = $part.startFrame + $clip.timelineFrame; Clip = $clip }
        }
    }
})
if ($cues.Count -ne 1) { throw "Expected one reachable $tag title cue for scene $Row." }
[void][Reflection.Assembly]::LoadFrom((Join-Path $DalamudHome 'Lumina.dll'))
[void][Reflection.Assembly]::LoadFrom((Join-Path $DalamudHome 'Lumina.Excel.dll'))
$output = [IO.Path]::GetFullPath($OutputVideo)
if ([IO.File]::Exists($output)) { throw "Output already exists at $output" }
$work = [IO.Directory]::CreateTempSubdirectory('eden-title-')
# Keep the encode on the destination volume for an atomic final rename.
$pending = Join-Path ([IO.Path]::GetDirectoryName($output)) ('.' + [Guid]::NewGuid().ToString('N') + '.mp4')
$game = [Lumina.GameData]::new((Resolve-Path -LiteralPath $SqPack).Path, [Lumina.LuminaOptions]::new())
try {
    $source = $game.GetFile($scene.path)
    if ([Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($source.Data)) -ne $scene.sha256) {
        throw 'The cue sheet and the installed scene differ.'
    }
    $cn = [Lumina.Data.Language]::ChineseSimplified
    if ($Row -eq 3559) {
        $zone = $game.GetExcelSheet[Lumina.Excel.Sheets.TerritoryType]($cn,'TerritoryType').GetRow($cues[0].Clip.territory)
        $icons = @($zone.PlaceNameRegionIcon,$zone.PlaceNameIcon)
    } else {
        $card = $game.GetExcelSheet[Lumina.Excel.Sheets.CutScreenImage]([Lumina.Data.Language]::None,'CutScreenImage').GetRow($cues[0].Clip.screenImage)
        $icons = @($card.Image)
    }
    $images = @(foreach ($icon in $icons) {
        $dir = [int]([Math]::Floor($icon / 1000) * 1000)
        $path = 'ui/icon/{0:D6}/chs/{1:D6}.tex' -f $dir,$icon
        $texture = $game.GetFile[Lumina.Data.Files.TexFile]($path)
        if (!$texture) { throw "Missing CN location title texture $path" }
        $raw = Join-Path $work.FullName "$icon.bgra"
        [IO.File]::WriteAllBytes($raw,$texture.ImageData)
        [pscustomobject]@{ Raw = $raw; Size = "$($texture.Header.Width)x$($texture.Header.Height)"; Source = $path }
    })
    $flags = @('-nostdin','-hide_banner','-loglevel','error','-i',$Video)
    foreach ($image in $images) {
        $flags += @('-stream_loop','-1','-f','rawvideo','-pixel_format','bgra','-video_size',$image.Size,'-framerate','30','-i',$image.Raw)
    }
    $start = $cues[0].Frame
    # The trigger and the artwork come from the CN game. Layout and hold are matched to the 5 s reference shot.
    $leave = $start + 120
    $end = $leave + 15
    $title = "scale=880:-1,format=rgba,fade=in:start_frame=${start}:nb_frames=12:alpha=1,fade=out:start_frame=${leave}:nb_frames=15:alpha=1,trim=end_frame=$($end + 1)"
    $filter = "[0:v]scale=960:540,setsar=1[v];[1:v]$title[r];[2:v]$title[t];[v][r]overlay=(W-w)/2:186:eof_action=pass[a];[a][t]overlay=(W-w)/2:218:eof_action=pass[out]"
    if ($Row -eq 3560) {
        # Visible for one flower-field shot in the reference. Hold and placement are provisional.
        $filter = "[0:v]scale=960:540,setsar=1[v];[1:v]$title[t];[v][t]overlay=(W-w)/2:191-h/2:eof_action=pass[out]"
    }
    & $FFmpeg @flags -filter_complex $filter -map '[out]' -map '0:a?' -c:v libx264 -preset fast -crf 16 -pix_fmt yuv420p -fps_mode passthrough -c:a copy -movflags +faststart $pending
    if ($LASTEXITCODE -ne 0) { throw "Title composition failed with exit code $LASTEXITCODE" }
    [IO.File]::Move($pending,$output)
    [pscustomobject]@{ Output = $output; Frame = $start; Scene = $Row; Images = $images.Source }
} finally {
    $game.Dispose()
    foreach ($file in $work.GetFiles()) { $file.Delete() }
    $work.Delete()
    if ([IO.File]::Exists($pending)) { [IO.File]::Delete($pending) }
}
