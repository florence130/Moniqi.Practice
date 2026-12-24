param(
    [Parameter(Mandatory)][string]$ConsolePath,
    [Parameter(Mandatory)][string]$ProfileDirectory,
    [string]$DieMoeArchive,
    [switch]$Loopback,
    [switch]$LocalSpeech,
    [string]$SampleWave
)
# Windows PowerShell 5.1 -STA. No user ACT process, plugin directory or settings are changed.
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName PresentationFramework,PresentationCore,WindowsBase
$assembly = [Reflection.Assembly]::LoadFrom((Resolve-Path -LiteralPath $ConsolePath).Path)
$instance = [Reflection.BindingFlags]'Public,NonPublic,Instance'
$static = [Reflection.BindingFlags]'Public,NonPublic,Static'
$engineType = $assembly.GetType('Moniqi.Desktop.ChairEngine',$true)
$filesType = $assembly.GetType('Moniqi.Desktop.ChairFiles',$true)
$profiles = $filesType.GetMethod('Find',$static).Invoke($null,(,[string[]]@($ProfileDirectory)))
$strategy = [Collections.Generic.Dictionary[string,string]]::new()
$now = [DateTimeOffset]::Now
$iso = $now.ToString("yyyy-MM-dd'T'HH:mm:ss.fffzzz",[Globalization.CultureInfo]::InvariantCulture)
$reader = [IO.StreamReader]::new($assembly.GetManifestResourceStream('Moniqi-Practice.xml'))
try { [xml]$xml = $reader.ReadToEnd() } finally { $reader.Dispose() }
$wire = [regex]$xml.TriggernometryExport.ExportedFolder.Triggers.Trigger.RegularExpression
function Assert-Chair($condition,[string]$label) {
    if (!$condition) { throw "Chair test failed: $label" }
}
function Read-ChairField($obj,[string]$name) {
    return ,$obj.GetType().GetField($name,$instance).GetValue($obj)
}
function New-ChairPacket([string]$name) {
    [Activator]::CreateInstance($assembly.GetType("Moniqi.Control.Protocol.$name",$true))
}
function New-ChairPull([string]$group='U7a',[int]$seat=2) {
    $script:engine = $engineType.GetConstructors($instance)[0].Invoke(@($profiles[$group],$seat,$strategy))
    $script:s = New-ChairPacket RuntimeSnapshot
    $s.state='running'; $s.runtimeId='practice'; $s.playerRoleOverride=$seat; $s.speed=1
    $s.dutyId = if ($group -ceq 'U6a') { 'dragonsong' } else { 'fru' }
    $s.cues = New-ChairPacket PracticeCueSheet
    $s.cues.runId='pull'
    $s.raidboss = New-ChairPacket RaidbossEvents
    $s.raidboss.scene=1; $s.raidboss.run='pull/1'
    $s.raidboss.zone = if ($group -ceq 'U6a') { 968 } else { 1238 }
    $s.actors = @(0..7 | ForEach-Object {
        $actor = New-ChairPacket ActorSnapshot
        $actor.id="actor:1000001$_"; $actor.role=$_; $actor.name="PrivateName$_"
        $actor.kind = if ($_ -eq $seat) { 'player' } else { 'bot' }
        $actor.classJob=@(21,19,24,28,22,20,23,25)[$_]
        $actor.hp=$actor.maxHp=1000; $actor.alive=$true; $actor.x=$_-4; $actor.z=($_%2)*2-1
        $actor
    })
}
function Set-ChairInput([single]$at,[string[]]$lines) {
    $s.cues.seconds=$s.elapsed=$at
    $s.raidboss.lines = @($lines | ForEach-Object { $_.Replace('@',$iso) })
    $s.raidboss.last += $lines.Length
}
function Read-ChairFrame {
    $engineType.GetMethod('Observe',$instance).Invoke($engine,@($s,$now))
    $script:frame = $engineType.GetMethod('Capture',$instance).Invoke($engine,@())
    Assert-Chair ((Read-ChairField $frame 'Errors') -eq 0) "rule error at $($s.cues.seconds)"
    $script:words = @((Read-ChairField $frame 'Speech') | ForEach-Object {
        $text=Read-ChairField $_ 'Speech'; $caption=Read-ChairField $_ 'Caption'; $group=Read-ChairField $_ 'Group'
        Assert-Chair ($wire.IsMatch("Moniqi.Practice.v1|$group|$text|$caption") -and $text -notmatch 'PrivateName|1000001\d|4000FE|\$\{') 'unsafe or unparseable speech'
        $text
    }) -join '/'
    $script:marks = @((Read-ChairField $frame 'Party') | ForEach-Object { Read-ChairField $_ 'Mark' }) -join ','
}
function Step-Chair([single]$at, [string[]]$lines=@()) {
    Set-ChairInput $at $lines
    Read-ChairFrame
}
function New-ChairCast([string]$action) { "20|@|4000FE01|Boss|$action|Skill|4000FE01|Boss|3|100|100|0|0|" }
function New-ChairHit([string]$action) {
    $fields=[string[]]::new(48)
    $fields[0]='21'; $fields[1]='@'; $fields[2]=$fields[6]='4000FE01'
    $fields[3]=$fields[7]='Boss'; $fields[4]=$action; $fields[5]='Skill'
    $fields[45]='0'; $fields[46]='1'
    $fields -join '|'
}
function New-ChairCue([int]$number,[string]$title,[string]$instruction,[single]$start) {
    $cue=New-ChairPacket PracticeCue
    $cue.id=$number; $cue.from=$start; $cue.until=$start+4; $cue.title=$title; $cue.instruction=$instruction
    $cue
}
Assert-Chair ($profiles.Count -eq 2) 'supply the two reviewed local exports'
foreach ($group in 'U6a','U7a') {
    $count=if ($group -ceq 'U6a') { 204 } else { 193 }
    Assert-Chair ((Read-ChairField $profiles[$group] 'Rules').Count -eq $count) "$group enabled rule count"
    $bytes=[IO.File]::ReadAllBytes((Join-Path $ProfileDirectory "$group.xml"))
    $bytes[-1]=$bytes[-1] -bxor 1
    $stream=[IO.MemoryStream]::new($bytes)
    try {
        $load=$profiles[$group].GetType().GetMethod('Load',$static)
        Assert-Chair ($null -eq $load.Invoke($null,@($stream))) "$group modified export accepted"
    } finally { $stream.Dispose() }
}
# Simulate a relocated ACT and a lost settings field without writing to any real profile.
$probeDir=[IO.Path]::Combine([IO.Path]::GetTempPath(),'练习 ACT '+[guid]::NewGuid().ToString('N'))
$cfg=[IO.Path]::Combine($probeDir,'新位置','Config')
$backups=[IO.Path]::Combine($cfg,'TriggernometryRepoBackups')
$cacheDir=[IO.Path]::Combine($probeDir,'cache')
$wsConfig=[IO.Path]::Combine($cfg,'RainbowMage.OverlayPlugin.config.json')
$saved=[Collections.Generic.Dictionary[string,string]]::new()
$discover=$filesType.GetMethod('Discover',$static)
$dutyNames=[string[]]@('U6a','U7a')
try {
    [void][IO.Directory]::CreateDirectory($backups)
    $configs=[string[]]@([IO.Path]::Combine($probeDir,'moved'),$cfg)
    $empty=$discover.Invoke($null,@($configs,$cacheDir,$saved,$dutyNames))
    Assert-Chair ((Read-ChairField $empty Rules).Count -eq 0) 'missing installation'
    [IO.File]::WriteAllText($wsConfig,'{"WSServerPort":12781,"WSServerIP":"::1","WSServerRunning":true}')
    foreach ($g in $dutyNames) {
        [IO.File]::Copy([IO.Path]::Combine($ProfileDirectory,"$g.xml"),[IO.Path]::Combine($backups,"backup $g.xml"))
    }
    $found=$discover.Invoke($null,@($configs,$cacheDir,$saved,$dutyNames))
    $seen=Read-ChairField $found Rules
    Assert-Chair ($seen.Count -eq 2 -and (Read-ChairField (Read-ChairField $found DieMoe) Endpoint) -ceq 'ws://[::1]:12781/ws') 'automatic ACT profiles and custom port'
    foreach($g in $dutyNames) {
        $check=$assembly.GetType('Moniqi.Desktop.ChairRuleSample').GetMethod('Evaluate',$static).Invoke($null,@($seen[$g],$null))
        $expected=if($g -ceq 'U6a'){'准备躲避'}else{'上北踩塔'}
        Assert-Chair ((Read-ChairField $check Caption) -ceq $expected -and (Read-ChairField $check Speech).Length -eq 1 -and
            (Read-ChairField $check Errors) -eq 0) "isolated rule preview $g"
    }
    $restored=$filesType.GetMethod('Restore',$static).Invoke($null,@($null,$cacheDir,$probeDir))
    Assert-Chair ($restored.Count -eq 2) 'recover digest cache without saved choices'
    $saved['U6a']=Read-ChairField $profiles['U6a'] Digest
    $pinned=$filesType.GetMethod('Restore',$static).Invoke($null,@($saved,$probeDir,$ProfileDirectory))
    Assert-Chair ($pinned.ContainsKey('U6a')) 'restore a matching selected export after the private cache was moved'
    [IO.File]::WriteAllText($wsConfig,'{"WSServerPort":12782,"WSServerRunning":true,"HideOverlaysWhenNotActive":true}')
    $updated=$discover.Invoke($null,@($configs,$cacheDir,$saved,[string[]]@()))
    Assert-Chair ((Read-ChairField $updated Rules).Count -eq 0 -and (Read-ChairField (Read-ChairField $updated DieMoe) HideOverlaysWhenNotActive) -and
        (Read-ChairField (Read-ChairField $updated DieMoe) Endpoint) -ceq 'ws://127.0.0.1:12782/ws') 'detect port change with complete profiles'
    $saved['U7a']=$profiles['U7a'].GetType().GetField('SevenDieMoe',$static).GetRawConstantValue()
    $pinned=$discover.Invoke($null,@($configs,$cacheDir,$saved,$dutyNames))
    Assert-Chair ((Read-ChairField $pinned Rules).Count -eq 1 -and !(Read-ChairField $pinned Rules).ContainsKey('U7a')) 'do not replace pinned export'
    $pinned=$filesType.GetMethod('Restore',$static).Invoke($null,@($saved,$cacheDir,$probeDir))
    Assert-Chair (!$pinned.ContainsKey('U7a')) 'do not replace missing selection from cache'
    Write-Output 'Automatic discovery, relocated ACT, digest recovery, pinned profile and both test assignments passed.'
} finally {
    foreach ($g in $dutyNames) {
        [IO.File]::Delete([IO.Path]::Combine($backups,"backup $g.xml"))
        $digest=Read-ChairField $profiles[$g] Digest
        [IO.File]::Delete([IO.Path]::Combine($cacheDir,'ReadOnly',"$digest.xml"))
    }
    [IO.File]::Delete($wsConfig)
    foreach($folder in $backups,$cfg,([IO.Path]::GetDirectoryName($cfg)),([IO.Path]::Combine($cacheDir,'ReadOnly')),$cacheDir,$probeDir) {
        if ([IO.Directory]::Exists($folder)) { [IO.Directory]::Delete($folder,$false) }
    }
}
$settingsType=$assembly.GetType('Moniqi.Desktop.ChairStrategyWindow',$true)
$settings=$settingsType.GetConstructors($instance)[0].Invoke(@($profiles.Values,$null))
try {
    $fields=Read-ChairField $settings 'fields'
    $defaults=@{}
    foreach ($entry in $fields) { $defaults[$entry.Item1]=$entry.Item3.SelectedValue }
    Assert-Chair ($fields.Count -eq 31 -and $defaults['U7a.P1线Prio'] -ceq 'HTD' -and
        $defaults['U7a.P2光暴'] -ceq '灰九' -and $defaults['U7a.P4一运'] -ceq '翻绳THMR' -and
        $defaults['U7a.P5挡枪'] -ceq 'TMRH' -and !($defaults.Keys -match '指挥|标点|悬浮窗|isCmd$') -and $defaults['U7a.P4二运自动摇号'] -ceq '自身') 'author defaults for voice strategies without marking or window controls'
} finally { $settings.Close() }
$mirrors=@('M0|@|00020001|01|','M0|@|02000100|04|','M0|@|02000100|06|')
$links=@((New-ChairCast '9D14'),'263|@|4000FE01|9D14|100|100|0|0|')
$chain=1,2,3,6,5,4,1
for ($i=0;$i -lt 6;$i++) {
    $links+="35|@|1000001$($chain[$i])|PrivateName|1000001$($chain[$i+1])|OtherName|||006E|"
}
$modern = $profiles['U7a']
if ($DieMoeArchive) {
    $cache = [IO.Path]::Combine([IO.Path]::GetTempPath(), ('chair-test-' + [guid]::NewGuid().ToString('N')))
    $sourceHash=(Get-FileHash -LiteralPath $DieMoeArchive).Hash
    $sources=[string[]]@($DieMoeArchive,(Join-Path $ProfileDirectory 'U6a.xml'))
    try {
        $loaded=$filesType.GetMethod('Import',$static).Invoke($null,@($sources,$cache))
        $source=Read-ChairField $loaded DieMoe
        $imported=Read-ChairField $loaded Rules
        $legacy=$imported['U7a']
        Assert-Chair ($imported.Count -eq 2 -and (Read-ChairField $legacy Version) -ceq '0.10.2' -and
            (Read-ChairField $legacy Rules).Count -eq 184 -and (Read-ChairField $imported['U6a'] Version) -ceq '1.2.1') '2.1 backed-up profile and separate DSR input'
        Assert-Chair ((Read-ChairField $source FoxTts) -and $false -eq (Read-ChairField $source WebSocketRunning) -and
            (Read-ChairField $source Endpoint) -ceq 'ws://127.0.0.1:10501/ws') 'DieMoe supplied FoxTTS and WebSocket flags'
        $selection=[Collections.Generic.Dictionary[string,string]]::new()
        foreach ($key in $imported.Keys) {
            $hash=Read-ChairField $imported[$key] Digest
            $selection[$key]=$hash
            Assert-Chair ((Get-FileHash -LiteralPath (Join-Path $cache "ReadOnly/$hash.xml")).Hash -ceq $hash) 'exact cached bytes'
        }
        $restored=$filesType.GetMethod('Restore',$static).Invoke($null,@($selection,$cache,$ProfileDirectory))
        Assert-Chair ((Read-ChairField $restored['U7a'] Version) -ceq '0.10.2' -and
            @(Get-ChildItem -LiteralPath $cache -Recurse -File).Count -eq 2 -and
            (Get-FileHash -LiteralPath $DieMoeArchive).Hash -ceq $sourceHash) 'selection, bounded cache and untouched original'
        $profiles['U7a']=$legacy
        $strategy['U7a.P2光暴']='翻绳THD'
        $strategy['U7a.P1四线标点mode']='2'
        New-ChairPull
        Step-Chair 0
        Assert-Chair (!$words -and (Read-ChairField $frame Waymarks).Count -eq 8) '2.1 duty entry, settings and waymarks'
        Step-Chair 1 (New-ChairCast '9CD7')
        Step-Chair 5.49
        Assert-Chair (!$words) '2.1 premature halo'
        Step-Chair 5.5
        Assert-Chair ($words -ceq '南北靠外，偏向红色火圈') '2.1 halo exact wording'
        Step-Chair 6 @('M1|@|4000FE01|459B|100|100|0|0|','M5|@|4000FE01|459B|1E43|')
        Step-Chair 18.8 '35|@|4000FE01|Boss|10000012|PrivateName|||00F9|'
        Assert-Chair ($words -ceq '去上北，1号火，靠前站位' -and $marks -ceq ',,,,,,,') '2.1 AAA landing, first tether, no forced commander'
        foreach ($seat in 0..7) {
            New-ChairPull U7a $seat
            Step-Chair 1 (New-ChairCast '9CF3')
            Step-Chair 3 $mirrors
            $expected = if ($seat -in 2,3,6,7) { '去上北白镜子' } else { '去下南' }
            Assert-Chair ($words -ceq $expected) "2.1 original mirror assignment $seat"
        }
        New-ChairPull
        Step-Chair 1 @('M1|@|4000FE0B|45A5|100|100|0|0|','M1|@|4000FE0C|45A3|100|85|0|0|')
        $icons=@((Read-ChairField $frame MarkedEnemies) | ForEach-Object { Read-ChairField $_ Mark })
        Assert-Chair ($icons.Count -eq 2 -and $icons -contains 'triangle' -and $icons -contains 'attack1') '2.1 crystal marks'
        New-ChairPull
        Step-Chair 7 $links
        Assert-Chair ($words -ceq '上北踩塔' -and $marks -ceq ',,,,,,,') '2.1 original Light Rampant defaults'
        $strategy.Clear()
        $strategy['U7a@0.10.2.P2光暴']='翻绳THD'
        New-ChairPull
        Step-Chair 7 $links
        Assert-Chair ($words -ceq '下南踩塔') '2.1 explicit version-specific local override'
        $strategy.Clear()
        Write-Output 'Read-only 7z, FoxTTS configuration, exact XML cache, backup selection, 184 rules, duty entry, halo, tethers, mirrors, crystals and towers passed.'
    } finally {
        $profiles['U7a']=$modern
        if (Test-Path -LiteralPath (Join-Path $cache 'ReadOnly')) {
            $privateFolder=[IO.Path]::GetFullPath((Join-Path $cache 'ReadOnly'))
            foreach ($file in [IO.Directory]::EnumerateFiles($privateFolder,'*.xml')) {
                if ([IO.Path]::GetFileName($file) -cmatch '^[0-9A-F]{64}\.xml$') { [IO.File]::Delete($file) }
            }
            [IO.Directory]::Delete($privateFolder,$false)
        }
        if (Test-Path -LiteralPath $cache) { [IO.Directory]::Delete($cache,$false) }
    }
}
New-ChairPull
Step-Chair 7 $links
Assert-Chair ($words -ceq '上北踩塔' -and $marks -ceq ',,,,,,,') '0.15 original Light Rampant defaults'
# The following checks exercise an explicit local strategy override. Source defaults must remain intact.
$strategy['U7a.P2光暴']='翻绳THD'
$strategy['U7a.P1四线标点mode']='2'
$strategy['U7a.P2光暴标点mode']='2'
$strategy['U6a.b指挥']='1'
New-ChairPull
Step-Chair 0
Step-Chair 1 (New-ChairCast '9CD7')
Step-Chair 5.49
Assert-Chair (!$words) 'early halo'
Step-Chair 5.5
Assert-Chair ($words -match '红色火圈') '4.5 second halo'
Step-Chair 6 @('M1|@|4000FE01|459B|100|100|0|0|','M5|@|4000FE01|459B|1E43|')
Step-Chair 18.8 '35|@|4000FE01|Boss|10000012|PrivateName|||00F9|'
Assert-Chair ($words -match '上北.*1号火') 'first tether'
Step-Chair 21.6 '35|@|4000FE11|Boss|10000016|Name|||00F9|'
Step-Chair 24.4 '35|@|4000FE12|Boss|10000011|Name|||011F|'
Step-Chair 26.8 '35|@|4000FE14|Boss|10000014|Name|||00F9|'
Assert-Chair ($marks -ceq 'attack2,stop2,stop1,attack1,bind2,attack3,bind1,attack4') 'four tethers, eight assignments'

Assert-Chair (!$assembly.GetType('Moniqi.Desktop.ChairBoard') -and !$assembly.GetType('Moniqi.Desktop.ChairOverlay')) 'retired minimap is absent'
foreach ($seat in 0..7) {
    New-ChairPull U7a $seat
    Step-Chair 1 (New-ChairCast '9CF3')
    Step-Chair 3 $mirrors
    Assert-Chair ((Read-ChairField $frame 'Self') -eq $seat) "seat $seat"
    if ($seat -in 2,6,7,3) {
        Assert-Chair ($words -match '上北白镜') "north mirror $seat"
        $spots=@((Read-ChairField $frame 'Shapes') | Where-Object { (Read-ChairField $_ 'Kind') -ceq 'spot' } |
            Sort-Object { (Read-ChairField $_ 'From').X })
        $mine=@($spots | Where-Object { (Read-ChairField $_ 'Color')[2] -gt 1 })
        Assert-Chair ($spots.Count -eq 4 -and $mine.Count -eq 1 -and
            $spots[[Array]::IndexOf(@(2,6,7,3),$seat)] -eq $mine[0]) "white baits H1 D3 D4 H2 at $seat"
    } else { Assert-Chair ($words -notmatch '白镜') "incorrect ranged white mirror $seat" }
    $matchesBefore=Read-ChairField $frame 'Matches'
    Read-ChairFrame
    Assert-Chair (!$words -and (Read-ChairField $frame 'Matches') -eq $matchesBefore) 'rolling log replay'
}
New-ChairPull
Step-Chair 7 $links
Assert-Chair ($words -ceq '下南踩塔' -and $marks -ceq ',attack1,bind2,attack2,attack3,bind1,attack4,') 'six tether light rampage route'
New-ChairPull
Step-Chair 1 @('M1|@|4000FE0B|45A5|100|100|0|0|','M1|@|4000FE0C|45A3|100|85|0|0|')
$crystals=@((Read-ChairField $frame 'MarkedEnemies') | ForEach-Object { Read-ChairField $_ 'Mark' })
Assert-Chair ($crystals.Count -eq 2 -and $crystals -contains 'triangle' -and $crystals -match 'attack') 'crystal markers'
Step-Chair 1.1 'M1|@|4000FE0B|459B|100|100|0|0|'
Assert-Chair ((Read-ChairField $frame 'MarkedEnemies').Length -eq 0) 'reused enemy slot'
$s.cues.items=@((New-ChairCue 15 '冰晶击退' '站在中心偏东北约 3 米处，向外击退。' 2))
Step-Chair 2
Assert-Chair (!$words) 'practice knockback must not leak into original rules'
$s.cues.items=@((New-ChairCue 9 '冰晶转场' '你分在西侧，面向场外，先站光水晶右侧，左右交替躲三轮圈，再从左往右放三次射线。' 4))
Step-Chair 4
Assert-Chair (!$words) 'practice crystal instructions must not leak into original rules'
Step-Chair 4.4
Assert-Chair (!$words) 'repeat ice cue'
$s.cues.items=@((New-ChairCue 16 '乐园再生 · 人群无脑塔' '首塔在西北，以首塔为 6 点，每塔两人。双奶固定踩左上塔，先在首塔左侧等。' 10))
Step-Chair 10
Assert-Chair (!$words -and (Read-ChairField $frame 'Detail') -notmatch '近一奶左远右') 'practice towers must not leak into original rules'

New-ChairPull U6a
Step-Chair 1 (New-ChairCast '63C8')
Assert-Chair ($words -match '准备躲避') 'mercy'
Step-Chair 2 '263|@|4000FE01|63C1|100|100|0|0|'
Assert-Chair ($words -match '穿左' -and (Read-ChairField $frame 'Shapes').Length -ge 1) 'left swing'
Step-Chair 9 (New-ChairHit '6B92')
Step-Chair 13 'M3|@|4000FE09|315D|100|109|0|-3.1416|'
Step-Chair 16 (New-ChairHit '6B94')
Step-Chair 16.8 @(5,2,7,0 | ForEach-Object { "26|@|BA0|Status|27.2|E0000000||1000001$_|PrivateName|01|999|0|" })
Assert-Chair ($words -match '死宣2' -and $marks -ceq 'attack1,bind1,attack2,bind2,bind3,attack3,square,attack4') 'doom recipients and priority'
New-ChairPull U6a
Step-Chair 0
$before=Read-ChairField $frame 'Matches'
Step-Chair 1 @('263|@|4000FE01|63C1|${text}|100|0|0|','M1|@|4000FE01|bad-name|90|99|0|0|')
Assert-Chair (!$words -and (Read-ChairField $frame 'Matches') -eq $before) 'non-numeric input'
$s.actors[2].alive=$false
Step-Chair 2 (New-ChairCast '63C8')
Assert-Chair (!$words) 'dead seat'
$s.actors[2].alive=$true
Read-ChairFrame
Assert-Chair (!$words) 'no old call on raise'
New-ChairPull U6a
Step-Chair 8 ((New-ChairCast '63C8').Replace('@',$now.AddSeconds(-8).ToString("yyyy-MM-dd'T'HH:mm:ss.fffzzz")))
Assert-Chair (!$words) 'late attachment'
Write-Output 'Reviewed U6a/U7a, strategies, simulation timing, eight seats, markers, mirror geometry, ice, towers and doom passed.'
if (!$Loopback -and !$LocalSpeech) { return }

# Exercise the asynchronous worker and the two independent real transport implementations.
# Only a private listener on an ephemeral loopback port receives these messages.
$probe=[Net.Sockets.TcpListener]::new([Net.IPAddress]::Loopback,0)
try { $probe.Start(); $port=$probe.LocalEndpoint.Port } finally { $probe.Stop() }
$listener=[Net.HttpListener]::new()
$listener.Prefixes.Add("http://localhost:$port/")
$owner=$assembly.GetType('Moniqi.Desktop.ActSpeech',$true)
$sender=[Activator]::CreateInstance($owner,$true)
$configure=$owner.GetMethod('Configure',$instance)
$observe=$owner.GetMethod('Observe',$instance)
$receipts=[Collections.Concurrent.ConcurrentQueue[string]]::new()
$record=[Delegate]::CreateDelegate([Action[string]],$receipts,$receipts.GetType().GetMethod('Enqueue'))
$owner.GetEvent('Status',$instance).GetAddMethod($true).Invoke($sender,@($record))
$owner.GetMethod('SetProfiles',$instance).Invoke($sender,@($profiles,$strategy))
function Set-ChairRoute([string]$mode) {
    $value=[Enum]::Parse($configure.GetParameters()[0].ParameterType,$mode)
    $configure.Invoke($sender,@($value,"ws://localhost:$port/ws",$port))
}
function Send-ChairSnapshot {
    $observe.Invoke($sender,@($s))
    $timer=[Diagnostics.Stopwatch]::StartNew()
    while (Read-ChairField (Read-ChairField $sender 'chair') 'working') {
        Assert-Chair ($timer.ElapsedMilliseconds -lt 5000) 'worker did not return'
        Start-Sleep -Milliseconds 10
    }
}
function Read-ChairRequest {
    $job=$listener.GetContextAsync()
    Assert-Chair ($job.Wait(3500)) 'no dynamic speech request'
    $job.Result
}
function Wait-ChairReceipt([string]$message) {
    $timer=[Diagnostics.Stopwatch]::StartNew()
    while ($null -ne (Read-ChairField $sender 'sending')) {
        Assert-Chair ($timer.ElapsedMilliseconds -lt 3500) 'transport did not finish'
        Start-Sleep -Milliseconds 10
    }
    Assert-Chair ($receipts.ToArray()[-1].EndsWith($message)) "receipt missing for $message"
}
function Read-ChairBody($ctx) {
    $text=[IO.StreamReader]::new($ctx.Request.InputStream,$ctx.Request.ContentEncoding)
    try { $text.ReadToEnd() } finally { $text.Dispose(); $ctx.Response.Close() }
}
try {
    if ($LocalSpeech) {
        # Exercise the real Windows voice and an original profile without an audio
        # device, ACT, an HTTP server or a running WebSocket. Keep WAV bytes in memory.
        Set-ChairRoute Local
        if ($DieMoeArchive) { $owner.GetMethod('SetProfiles',$instance).Invoke($sender,@($imported,$strategy)) }
        $local=Read-ChairField $sender 'localSpeech'
        $voice=$local.GetType().GetProperty('Voice',$instance).GetValue($local)
        $audio=[IO.MemoryStream]::new()
        try {
            $voice.SetOutputToWaveStream($audio)
            Assert-Chair ($voice.Voice.Culture.TwoLetterISOLanguageName -ceq 'zh') 'Windows Chinese voice'
            New-ChairPull U7a 2
            $s.raidboss.run='local/1'; $s.cues.runId='local'
            $iso=[DateTimeOffset]::Now.ToString("yyyy-MM-dd'T'HH:mm:ss.fffzzz",[Globalization.CultureInfo]::InvariantCulture)
            Set-ChairInput 7 $links
            Send-ChairSnapshot
            $expected=if ($DieMoeArchive) { '上北踩塔' } else { '下南踩塔' }
            Wait-ChairReceipt $expected
            $size=$audio.Length
            Assert-Chair ($size -gt 1000 -and [Text.Encoding]::ASCII.GetString($audio.GetBuffer(),0,4) -ceq 'RIFF' -and
                $receipts.ToArray()[-1].Contains($voice.Voice.Name)) 'real local wave from the assignment'
            Send-ChairSnapshot
            Assert-Chair ($audio.Length -eq $size -and $null -eq (Read-ChairField $sender 'sending')) 'no duplicate local speech'
            $s.state='paused'
            Send-ChairSnapshot
            Assert-Chair ($null -eq (Read-ChairField $local 'voice')) 'pause releases Windows audio'
            if ($SampleWave) {
                $wave = [IO.File]::Open($SampleWave,[IO.FileMode]::CreateNew,[IO.FileAccess]::Write)
                try { $audio.WriteTo($wave) } finally { $wave.Dispose() }
            }
            Write-Output "Windows Chinese speech rendered a $size-byte in-memory WAV from the original tower assignment. Duplicate suppression and pause passed."
        } finally {
            Set-ChairRoute Off
            $audio.Dispose()
        }
        if (!$Loopback) { return }
        $owner.GetMethod('SetProfiles',$instance).Invoke($sender,@($profiles,$strategy))
    }
    $listener.Start()
    New-ChairPull U7a 0
    $s.room=New-ChairPacket RoomSnapshot
    $s.room.mySeat=2; $s.room.state='running'; $s.room.selectedScenario='fru.Usurper'
    $s.actors[2].kind='peer'
    $s.dutyId=''
    Set-ChairRoute Triggernometry
    $iso=[DateTimeOffset]::Now.ToString("yyyy-MM-dd'T'HH:mm:ss.fffzzz",[Globalization.CultureInfo]::InvariantCulture)
    Set-ChairInput 7 $links
    Send-ChairSnapshot
    $body=Read-ChairBody (Read-ChairRequest)
    Assert-Chair ($body -ceq 'Moniqi.Practice.v1|U7a|下南踩塔|下南踩塔' -and $wire.IsMatch($body)) 'guest H1 HTTP assignment'
    Wait-ChairReceipt '下南踩塔'
    $feed=$s.raidboss
    $s.raidboss=$null
    $s.cues.items=@((New-ChairCue 10 'other' 'unrelated' 7))
    Send-ChairSnapshot
    $s.raidboss=$feed
    $s.cues.items=@()
    Send-ChairSnapshot
    Set-ChairRoute DieMoe
    Send-ChairSnapshot
    Assert-Chair ($null -eq (Read-ChairField $sender 'sending')) 'route switch or feed gap replay'
    if ($DieMoeArchive) {
        $owner.GetMethod('SetProfiles',$instance).Invoke($sender,@($imported,$strategy))
    }
    foreach ($channel in 'DieMoe','Cafe') {
    Set-ChairRoute $channel
    Send-ChairSnapshot
    Assert-Chair ($null -eq (Read-ChairField $sender 'sending')) 'changing ACT does not replay a prior announcement'
    $s.raidboss.run="second/$channel"; $s.cues.runId="second-$channel"; $s.raidboss.last=0
    $iso=[DateTimeOffset]::Now.ToString("yyyy-MM-dd'T'HH:mm:ss.fffzzz",[Globalization.CultureInfo]::InvariantCulture)
    Set-ChairInput 7 $links
    $s.room.state='paused'
    Send-ChairSnapshot
    Assert-Chair ($null -eq (Read-ChairField $sender 'sending')) 'room pause'
    $s.room.state='running'
    Send-ChairSnapshot
    $ctx=Read-ChairRequest
    Assert-Chair ($ctx.Request.IsWebSocketRequest -and $ctx.Request.RawUrl -ceq '/ws') 'dynamic say endpoint'
    $socket=$ctx.AcceptWebSocketAsync([NullString]::Value).GetAwaiter().GetResult().WebSocket
    try {
        $buffer=[byte[]]::new(2048)
        $none=[Threading.CancellationToken]::None
        $read=$socket.ReceiveAsync([ArraySegment[byte]]::new($buffer),$none)
        Assert-Chair ($read.Wait(2500) -and $read.Result.EndOfMessage) 'missing say payload'
        $data=[Text.Encoding]::UTF8.GetString($buffer,0,$read.Result.Count) | ConvertFrom-Json
        $expected=if ($DieMoeArchive) { '上北踩塔' } else { '下南踩塔' }
        Assert-Chair ($data.call -ceq 'say' -and $data.text -ceq $expected -and $data.rseq -gt 0) "dynamic $channel guest assignment"
        $bytes=[Text.Encoding]::UTF8.GetBytes(('{"$isNull":true,"rseq":'+$data.rseq+'}'))
        $socket.SendAsync([ArraySegment[byte]]::new($bytes),[Net.WebSockets.WebSocketMessageType]::Text,$true,$none).Wait()
        Wait-ChairReceipt $expected
    } finally { $socket.Dispose() }
    Send-ChairSnapshot
    Assert-Chair ($null -eq (Read-ChairField $sender 'sending')) 'no repeated announcement for an unchanged run'
    }
    Set-ChairRoute Triggernometry
    $s.raidboss.scene=0; $s.raidboss.run='legacy/3'; $s.cues.runId='legacy'
    $s.cues.items=@((New-ChairCue 1 'legacy' '基础练习播报' 8))
    Set-ChairInput 8 @()
    Send-ChairSnapshot
    Assert-Chair ($null -eq (Read-ChairField $sender 'sending') -and
        (Read-ChairField $sender 'lastRuleStatus') -match '缺少场地事件') 'no automatic legacy fallback'
    $owner.GetMethod('SetProfiles',$instance).Invoke($sender,@($null,$null))
    Send-ChairSnapshot
    Assert-Chair ((Read-ChairBody (Read-ChairRequest)) -ceq 'Moniqi.Practice.v1|U7a|基础练习播报|基础练习播报') 'explicit basic mode'
    Wait-ChairReceipt '基础练习播报'
    Set-ChairRoute Off
    Send-ChairSnapshot
    Assert-Chair (!$listener.GetContextAsync().Wait(150)) 'unexpected duplicate'
    Write-Output 'Guest H1 received one matching call per pull through both DieMoe and Cafe WebSocket routes and the legacy HTTP harness. Pause, reconnect, route switch and explicit basic mode passed.'
} finally {
    $owner.GetMethod('Stop',$instance).Invoke($sender,@())
    $listener.Close()
}
