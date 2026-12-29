# Only after approval. Launches two disposable windows and takes focus during setup.
param([switch]$MachineClear, [switch]$RequireTyping)
$ErrorActionPreference = 'Stop'
if (-not $MachineClear) { throw 'Ask the user for a machine-clear window before passing -MachineClear.' }
$oldApproval = $env:FLAUI_ISOLATION_APPROVED
$oldTyping = $env:FLAUI_ISOLATION_TYPING
try {
    $env:FLAUI_ISOLATION_APPROVED = '1'
    $env:FLAUI_ISOLATION_TYPING = if ($RequireTyping) { '1' } else { '0' }
    if ($RequireTyping) { Write-Host 'Type exactly flaui in the Isolation sentinel after it has been visible for one second. Leave the mouse still.' }
    $project = Join-Path $PSScriptRoot '../tests/FlaUI.Mcp.IntegrationTests'
    $log = "isolation-$([guid]::NewGuid().ToString('N')).trx"
    $results = Join-Path $project 'TestResults'
    dotnet test $project --results-directory $results --filter 'FullyQualifiedName~IsolationDesktopTests' --logger 'console;verbosity=detailed' --logger "trx;LogFileName=$log"
    if ($LASTEXITCODE) { throw 'Desktop isolation validation failed.' }
    [xml]$trx = Get-Content -LiteralPath (Join-Path $results $log) -Raw
    $runs = @($trx.TestRun.Results.UnitTestResult)
    if ($runs.Count -ne 1 -or $runs[0].outcome -ne 'Passed' -or $runs[0].testName -notlike '*IsolationDesktopTests.*') {
        throw 'No unique passing live isolation result.'
    }
}
finally {
    $env:FLAUI_ISOLATION_APPROVED = $oldApproval
    $env:FLAUI_ISOLATION_TYPING = $oldTyping
}
