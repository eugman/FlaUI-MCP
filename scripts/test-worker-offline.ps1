# No desktop automation, scheduled tasks or SSH calls.
[CmdletBinding()]
param([Parameter(Mandatory)][string]$Package)
$ErrorActionPreference = 'Stop'
$root = (Resolve-Path -LiteralPath $Package).Path
$manifest = Get-Content -LiteralPath (Join-Path $root manifest.json) -Raw | ConvertFrom-Json
foreach ($entry in $manifest) {
    $path = Join-Path $root $entry.file
    if ((Get-FileHash -LiteralPath $path).Hash -ne $entry.sha256) { throw "Mismatch $path" }
}
foreach ($required in 'Worker\Worker.exe','WinFormsTestApp\WinFormsTestApp.exe') {
    if ($required -notin $manifest.file) { throw "Missing $required" }
}
$worker = Join-Path $root 'Worker\Worker.exe'
$test = Start-Process -FilePath $worker -ArgumentList 'selftest' -WindowStyle Hidden -PassThru
if (-not $test.WaitForExit(20000)) {
    $test.Kill()
    throw 'Offline transport timed out.'
}
if ($test.ExitCode -ne 0) { throw 'Worker selftest failed.' }
$fresh = [guid]::NewGuid()
function ssh.exe { throw "Unexpected SSH attempt during offline tests." }
$blocked = $false
try { & (Join-Path $PSScriptRoot 'invoke-worker.ps1') -Session 1 -Mode remote -Run $fresh -Operation fixture }
catch { if ($_.Exception.Message -notlike 'Requires explicit*') { throw }; $blocked = $true }
if (-not $blocked) { throw 'Missing test guard.' }
$blocked = $false
try { & (Join-Path $PSScriptRoot 'invoke-worker.ps1') -Session 1 -Mode remote -Run $fresh -Operation inspect }
catch { if ($_.Exception.Message -notlike 'Requires a product*') { throw }; $blocked = $true }
if (!$blocked) { throw 'Unbound inspection reached transport.' }
$blocked = $false
try { & (Join-Path $PSScriptRoot 'Invoke-InspectionTrial.ps1') -Session 1 -Mode remote -Run $fresh -Operation fixture -LocalPackage $root -EvidenceDirectory $root }
catch { if ($_.Exception.Message -notlike 'Requires a supervised*') { throw }; $blocked = $true }
if (!$blocked) { throw 'Missing trial guard.' }
& (Join-Path $PSScriptRoot 'test-series-offline.ps1')
'Package verified, transport round trip and refusal passed.'
