$ErrorActionPreference = 'Stop'
$cli = Join-Path $PSScriptRoot 'windhawk\windhawk-cli.exe'
if (Test-Path -LiteralPath $cli) {
    & $cli mod disable windows-11-taskbar-styler
    if ($LASTEXITCODE -ne 0) { throw 'Failed to disable taskbar style.' }
}
