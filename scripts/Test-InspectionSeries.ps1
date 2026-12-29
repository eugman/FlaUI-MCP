# Verify one reviewed sequence. This command never enables a capability.
[CmdletBinding()]
param([Parameter(Mandatory)][string]$EvidenceDirectory,
      [Parameter(Mandatory)][ValidateSet('remote','rdp','child')][string]$Mode,
      [Parameter(Mandatory)][ValidateRange(1,65535)][int]$Session,
      [Parameter(Mandatory)][string]$ProcessName,
      [Parameter(Mandatory)][ValidateNotNullOrEmpty()][string]$Machine,
      [Parameter(Mandatory)][ValidatePattern('^[a-zA-Z0-9._-]{1,80}$')][string]$Workflow,
      [Parameter(Mandatory)][ValidatePattern('^[a-fA-F0-9]{64}$')][string]$PackageHash,
      [Parameter(Mandatory)][ValidatePattern('^[a-fA-F0-9]{64}$')][string]$HostHash)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
Add-Type -AssemblyName System.Drawing
function Assert-NativeImage($capture, $image) {
    $frame = $capture.frame
    if ($frame.method -cne 'native-window' -or $frame.nativeCapture -isnot [bool] -or !$frame.nativeCapture -or
        $frame.identityChecked -isnot [bool] -or !$frame.identityChecked -or
        $frame.screenFallback -isnot [bool] -or $frame.screenFallback -or $frame.processId -le 0 -or
        $capture.StartedTicks -le 0 -or $frame.processStartedTicks -ne $capture.StartedTicks -or $capture.Window -le 0) {
        throw 'Missing strict native identity.'
    }
    $file = [IO.File]::OpenRead($image)
    try {
        $png = [Drawing.Image]::FromStream($file,$false,$true)
        try {
            if ($png.RawFormat.Guid -ne [Drawing.Imaging.ImageFormat]::Png.Guid -or
                $png.Width -ne $frame.width -or $png.Height -ne $frame.height) { throw 'Invalid format or size.' }
        } finally { $png.Dispose() }
    } catch { throw 'Invalid PNG evidence.' }
    finally { $file.Dispose() }
}
$dir = (Resolve-Path -LiteralPath $EvidenceDirectory).ProviderPath
$logs = @(Get-ChildItem -LiteralPath $dir -File -Filter '*.observation.json' | Sort-Object LastWriteTimeUtc)
if ($logs.Count -lt 10) { throw 'Need ten supervised trials in a dedicated workflow directory.' }
if ($Workflow -eq 'adhoc') { throw 'Ad hoc captures cannot qualify a workflow.' }
$seen = @{}
foreach ($log in ($logs | Select-Object -Last 10)) {
    $id = $log.Name.Split('.')[0]
    if ($id -cnotmatch '^[a-f0-9]{32}$' -or $log.Name -cne "$id.observation.json") { throw 'Malformed trial name.' }
    $trial = Join-Path $dir $id
    $obs = Get-Content -LiteralPath $log.FullName -Raw | ConvertFrom-Json
    $result = Get-Content -LiteralPath (Join-Path $trial result.json) -Raw | ConvertFrom-Json
    $review = Get-Content -LiteralPath (Join-Path $trial review.json) -Raw | ConvertFrom-Json
    $meta = Join-Path $trial capture.json
    $image = Join-Path $trial fixture.png
    $capture = Get-Content -LiteralPath $meta -Raw | ConvertFrom-Json
    foreach ($record in $obs,$result,$review,$capture) {
        if ([guid]$record.Run -ne [guid]$id) { throw "Mismatched run $id" }
    }
    if ($obs.Stable -isnot [bool] -or !$obs.Stable -or $obs.Changes.Count -or $obs.Samples -lt 2 -or
        $obs.DurationMs -lt 2000 -or $obs.MaxGapMs -gt 250) { throw "Unstable or incomplete trial $id" }
    if ($result.Status -cne 'unverified' -or $result.Protocol -ne 2 -or $result.Mode -ne $Mode -or
        $result.Session -ne $Session -or $result.BindingHash -cnotmatch '^[A-F0-9]{64}$' -or
        $result.BindingHash -cne $capture.BindingHash -or $capture.ProcessName -cne $ProcessName -or
        (Get-FileHash -LiteralPath $meta).Hash -cne $result.MetadataHash -or
        (Get-FileHash -LiteralPath $image).Hash -cne $result.Hash) { throw "Invalid product evidence $id" }
    if ($obs.PackageHash -cne $PackageHash.ToUpperInvariant() -or $capture.Machine -cne $Machine -or $capture.Workflow -cne $Workflow -or
        $capture.PackageHash -cne $PackageHash.ToUpperInvariant() -or $capture.HostHash -cne $HostHash.ToUpperInvariant()) {
        throw "Unexpected machine, workflow or build for $id"
    }
    Assert-NativeImage $capture $image
    if ($review.Verdict -cne 'accepted' -or $review.Hash -cne $result.Hash -or
        [string]::IsNullOrWhiteSpace($review.Marker) -or $review.TypingUnaffected -isnot [bool] -or
        !$review.TypingUnaffected -or $seen.ContainsKey($result.Hash) -or $seen.ContainsKey($review.Marker)) {
        throw "Missing independent review or repeated image or marker $id"
    }
    $seen.Add($result.Hash,$true)
    $seen.Add($review.Marker,$true)
}
[pscustomobject]@{Mode=$Mode; Session=$Session; ProcessName=$ProcessName
    Machine=$Machine; Workflow=$Workflow; PackageHash=$PackageHash; HostHash=$HostHash; ReviewedTrials=10; AutomaticPromotion=$false}
