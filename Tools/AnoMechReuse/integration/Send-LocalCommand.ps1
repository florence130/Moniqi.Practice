param(
    [Parameter(Mandatory)][int]$GamePid,
    [Parameter(Mandatory)][long]$ProcessStartUtcTicks,
    [Parameter(Mandatory)][ValidateSet('observe','enter','run','reset','leave')][string]$Action,
    [string]$ConfigDirectory
)
$ErrorActionPreference = 'Stop'
if (!$ConfigDirectory) {
    $workspaceRoot = (Resolve-Path (Join-Path $PSScriptRoot '../../..')).Path
    $ConfigDirectory = Join-Path $workspaceRoot 'Tools/NativeHostCN/Profile/pluginConfigs/Moniqi.Practice'
}
$gameProcess = Get-Process -Id $GamePid
if ($gameProcess.ProcessName -ne 'ffxiv_dx11' -or $gameProcess.StartTime.ToUniversalTime().Ticks -ne $ProcessStartUtcTicks) {
    throw 'Game process identity changed; no request was published.'
}
$nonce = [Guid]::NewGuid()
$issued = [DateTimeOffset]::UtcNow
$command = [ordered]@{ Schema=1; Pid=$GamePid; ProcessStartUtcTicks=$ProcessStartUtcTicks; IssuedUtc=$issued.ToString('o'); ExpiresUtc=$issued.AddSeconds(60).ToString('o'); Nonce=$nonce.ToString(); Action=$Action }
New-Item -ItemType Directory -Force $ConfigDirectory | Out-Null
$inbox = Join-Path $ConfigDirectory 'practice-control-command.json'
$temporary = $inbox + '.' + $nonce.ToString('N') + '.tmp'
try {
    [IO.File]::WriteAllText($temporary, ($command | ConvertTo-Json -Compress), [Text.UTF8Encoding]::new($false))
    [IO.File]::Move($temporary, $inbox, $false)
} finally {
    if (Test-Path -LiteralPath $temporary) { Remove-Item -LiteralPath $temporary }
}
[ordered]@{ Nonce=$nonce; Action=$Action; Published=$true; ExecutionConfirmed=$false; Ledger=(Join-Path $ConfigDirectory 'practice-control-ledger.jsonl'); Instruction='Read the matching nonce in the ledger. Never automatically resend an uncertain command.' } | ConvertTo-Json
