# Project-scoped locations inherited by build and test subprocesses.
& {
    $cacheRoot = $env:MONIQI_CACHE_ROOT
    if (!$cacheRoot) {
        $volume = if (Test-Path -LiteralPath 'F:\') { 'F:\' } else { [IO.Path]::GetPathRoot($PSScriptRoot) }
        $cacheRoot = Join-Path $volume ('MoniqiCache\' + [Environment]::UserName)
    }
    if (![IO.Path]::IsPathRooted($cacheRoot) -or [IO.Path]::GetPathRoot([IO.Path]::GetFullPath($cacheRoot)) -eq [IO.Path]::GetPathRoot($env:SystemRoot)) {
        throw 'Set MONIQI_CACHE_ROOT to an absolute data-drive directory for this project.'
    }
    $env:MONIQI_CACHE_ROOT = [IO.Path]::GetFullPath($cacheRoot)
    $paths = @{ TEMP='temp'; TMP='temp'; DOTNET_CLI_HOME='cli'; NUGET_PACKAGES='packages'; NUGET_HTTP_CACHE_PATH='http'; NUGET_PLUGINS_CACHE_PATH='plugins'; NUGET_SCRATCH='scratch'; npm_config_cache='npm'; PYTHONPYCACHEPREFIX='pycache' }
    foreach ($name in $paths.Keys) {
        $directory = Join-Path $env:MONIQI_CACHE_ROOT $paths[$name]
        [IO.Directory]::CreateDirectory($directory) | Out-Null
        [Environment]::SetEnvironmentVariable($name,$directory,'Process')
    }
    $env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
}
