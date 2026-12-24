param(
    [Parameter(Mandatory)][string]$ActDirectory,
    [string]$PluginPath,
    [switch]$Cafe,
    [switch]$WithSkin,
    [Parameter(Mandatory)][string]$ConsolePath,
    [Parameter(Mandatory)][string]$FixtureLog,
    [Parameter(Mandatory)][string]$OutputDirectory
)
$ErrorActionPreference = 'Stop'
$dir = [IO.Path]::GetFullPath($OutputDirectory)
if (Test-Path -LiteralPath $dir) { throw 'Choose a new, empty output path for the portable ACT profile.' }
$null = [IO.Directory]::CreateDirectory($dir)
$fixture = Get-Content -LiteralPath $FixtureLog -Encoding UTF8 | Where-Object { $_.StartsWith('ACT practice fixture ') } | Select-Object -First 1
if (!$fixture) { throw 'Run DragonsongFairyHealsFromItsOwnClock with normal console verbosity to obtain a runtime fixture.' }
[IO.File]::WriteAllText("$dir\fixture.json", $fixture.Substring('ACT practice fixture '.Length))
if ($PluginPath) { [IO.File]::WriteAllText("$dir\plugin.path", (Resolve-Path -LiteralPath $PluginPath).Path) }
[IO.File]::WriteAllText("$dir\helper.path", (Resolve-Path -LiteralPath $ConsolePath).Path)
if ($Cafe) { [IO.File]::WriteAllText("$dir\cafe.flag", 'isolated') }
foreach ($file in 'Advanced Combat Tracker.dll','ICSharpCode.SharpZipLib.dll','Trinet.Core.IO.Ntfs.dll','GammaJul.LgLcd.dll') {
    $api = if ($Cafe) { Join-Path $ActDirectory $file } else { Join-Path $ActDirectory "DLibs\$file" }
    if (Test-Path -LiteralPath $api) { Copy-Item -LiteralPath $api -Destination $dir }
}
$exe = Join-Path $dir 'PracticeActHost.exe'
$csc = Join-Path $env:windir 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$null = New-Item -ItemType Directory -Path "$dir\Plugins","$dir\DLibs","$dir\Config"
Copy-Item -LiteralPath "$dir\Advanced Combat Tracker.dll" -Destination "$dir\DLibs"
if ($WithSkin) {
    # Copy only the renderer and its runtime. Use a completely new CEF profile and no user scripts.
    $base = if ($Cafe) { Join-Path $ActDirectory 'AppData\Advanced Combat Tracker' } else { $ActDirectory }
    $libs = if ($Cafe) { 'Plugins\ngld\libs' } else { 'Plugins\ACT.OverlayPlugin\libs' }
    $cef = Join-Path $base 'OverlayPluginCef\x64'
    $dest = [IO.Directory]::CreateDirectory("$dir\OverlayPluginCef\x64").FullName
    foreach ($dll in 'HtmlRenderer.dll','Newtonsoft.Json.dll') {
        Copy-Item -LiteralPath (Join-Path $ActDirectory "$libs\$dll") -Destination $dir
    }
    Get-ChildItem -LiteralPath $cef -File | Where-Object { $_.Extension -in '.dll','.pak','.dat','.bin' -or $_.Name -eq 'CefSharp.BrowserSubprocess.exe' } |
        Copy-Item -Destination $dest
    $null = [IO.Directory]::CreateDirectory("$dest\locales")
    foreach ($locale in 'en-US','zh-CN','ja') {
        if (Test-Path -LiteralPath "$cef\locales\$locale.pak") { Copy-Item -LiteralPath "$cef\locales\$locale.pak" -Destination "$dest\locales" }
    }
    [IO.File]::WriteAllText("$exe.config", '<configuration><runtime><assemblyBinding xmlns="urn:schemas-microsoft-com:asm.v1"><probing privatePath="OverlayPluginCef\x64" /></assemblyBinding></runtime></configuration>')
}
# A portable ACT profile with a plugin list expects a parser at startup. Register an
# inert listener to satisfy that check without loading a game parser or reading any log.
[IO.File]::WriteAllText("$dir\EmptyParser.cs", @'
using Advanced_Combat_Tracker;
using System.Windows.Forms;
public sealed class EmptyParser : IActPluginV1 {
    public void InitPlugin(TabPage page, Label label) { ActGlobals.oFormActMain.BeforeLogLineRead += delegate { }; }
    public void DeInitPlugin() { }
}
'@)
& $csc /nologo /target:library /r:System.Windows.Forms.dll "/r:$dir\Advanced Combat Tracker.dll" "/out:$dir\Plugins\EmptyParser.dll" "$dir\EmptyParser.cs"
if ($LASTEXITCODE) { throw 'Inert test parser compilation failed.' }
& $csc /nologo /codepage:65001 /target:library "/out:$dir\TriggernometryPlugin.dll" "$PSScriptRoot\PracticePartyFixture.cs"
if ($LASTEXITCODE) { throw 'Isolated trigger fixture compilation failed.' }
& $csc /nologo /codepage:65001 /target:winexe /r:System.Windows.Forms.dll /r:System.Drawing.dll /r:System.Web.Extensions.dll `
    "/r:$dir\Advanced Combat Tracker.dll" "/r:$dir\TriggernometryPlugin.dll" "/out:$exe" "$PSScriptRoot\PracticeActHost.cs" "$PSScriptRoot\PracticeActHost.Skin.cs" "$PSScriptRoot\PracticeActHost.Party.cs"
if ($LASTEXITCODE) { throw 'ACT test host compilation failed.' }
$process = Start-Process -FilePath $exe -WorkingDirectory $dir -ArgumentList '-portable','-noload','-skipmutex' -WindowStyle Hidden -PassThru
if (!$process.WaitForExit(80000)) {
    if ($process.Path -eq $exe) { $process.Kill() }
    throw 'The isolated ACT test host timed out.'
}
Get-Content -LiteralPath "$dir\result.log" -Encoding UTF8
if ($process.ExitCode -ne 0) { throw 'Isolated ACT check failed.' }
