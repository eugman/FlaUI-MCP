# Only after approval. Launches two disposable windows and takes focus during setup.
param([switch]$MachineClear, [switch]$RequireTyping)
$ErrorActionPreference = 'Stop'
if (-not $MachineClear) { throw 'Ask the user for a machine-clear window before passing -MachineClear.' }
$oldApproval = $env:FLAUI_ISOLATION_APPROVED
$oldTyping = $env:FLAUI_ISOLATION_TYPING
try {
    $env:FLAUI_ISOLATION_APPROVED = '1'
    $env:FLAUI_ISOLATION_TYPING = if ($RequireTyping) { '1' } else { '0' }
    if ($RequireTyping) { Write-Host 'Click the blank Isolation sentinel textbox if needed, then keep the pointer still. Type flaui only when the title says Ready - type flaui.' }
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
