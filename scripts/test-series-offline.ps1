# Synthetic evidence for the series reader. No application or desktop access.
$ErrorActionPreference='Stop'
Add-Type -AssemblyName System.Drawing
$root = Join-Path $env:TEMP ('inspection-series-'+[guid]::NewGuid().ToString('N'))
$scriptPath = Join-Path $PSScriptRoot 'Test-InspectionSeries.ps1'
$job = @{EvidenceDirectory=$root;Mode='child';Session=2;ProcessName='Example';Machine='lab';Workflow='example-v1';HostHash=('A'*64);PackageHash=('B'*64)}
function Assert-BlockedSeries($pattern) {
    try { & $scriptPath @job | Out-Null }
    catch { if ($_.Exception.Message -notlike $pattern) { throw }; return }
    throw "Accepted bad series ($pattern)"
}
New-Item -ItemType Directory -Path $root | Out-Null
try {
    foreach ($i in 1..10) {
        $run = [guid]::NewGuid()
        $id = $run.ToString('N')
        $trial = Join-Path $root $id
        New-Item -ItemType Directory -Path $trial | Out-Null
        $obs = @{Run=$run;PackageHash=$job.PackageHash;Stable=$true;Samples=90;DurationMs=2400;MaxGapMs=55;Changes=@()}
        $log = Join-Path $root "$id.observation.json"
        $obs | ConvertTo-Json | Set-Content $log
        $image = Join-Path $trial fixture.png
        $meta = Join-Path $trial capture.json
        $bitmap = [Drawing.Bitmap]::new(32,16)
        try {
            $bitmap.SetPixel($i,2,[Drawing.Color]::Red)
            $bitmap.Save($image,[Drawing.Imaging.ImageFormat]::Png)
        } finally { $bitmap.Dispose() }
        $hash = (Get-FileHash $image).Hash
        $binding = (Get-FileHash $log).Hash
        @{Run=$run;BindingHash=$binding;ProcessName='Example';Window=55;StartedTicks=456
            Machine=$job.Machine;Workflow=$job.Workflow;HostHash=$job.HostHash;PackageHash=$job.PackageHash
            frame=@{method='native-window';nativeCapture=$true;screenFallback=$false;identityChecked=$true
                processId=44;processStartedTicks=456;width=32;height=16}} | ConvertTo-Json -Depth 5 | Set-Content $meta
        @{Run=$run;Status='unverified';Protocol=2;Mode='child';Session=2;Hash=$hash;MetadataHash=(Get-FileHash $meta).Hash;BindingHash=$binding} |
            ConvertTo-Json | Set-Content (Join-Path $trial result.json)
        $review = @{Run=$run;Verdict='accepted';Marker="phase $i";Hash=$hash;TypingUnaffected=$true}
        $review | ConvertTo-Json | Set-Content (Join-Path $trial review.json)
        if ($i -eq 9) { Assert-BlockedSeries 'Need ten*' }
    }
    $result = & $scriptPath @job
    if ($result.ReviewedTrials -ne 10 -or $result.AutomaticPromotion) { throw 'Wrong review outcome.' }
    $receipt = Join-Path $trial result.json
    $saved = Get-Content $receipt -Raw | ConvertFrom-Json
    $original = [IO.File]::ReadAllBytes($meta)
    foreach ($field in 'Workflow','Machine','PackageHash','HostHash') {
        $changed = [Text.Encoding]::UTF8.GetString($original) | ConvertFrom-Json
        $changed.$field = if ($field -like '*Hash') { 'C'*64 } else { 'different' }
        $changed | ConvertTo-Json -Depth 5 | Set-Content $meta
        $saved.MetadataHash = (Get-FileHash $meta).Hash
        $saved | ConvertTo-Json | Set-Content $receipt
        Assert-BlockedSeries 'Unexpected machine*'
    }
    [IO.File]::WriteAllBytes($meta,$original)
    $saved.MetadataHash = (Get-FileHash $meta).Hash
    $saved | ConvertTo-Json | Set-Content $receipt
    $obs.PackageHash = 'D'*64
    $obs | ConvertTo-Json | Set-Content $log
    Assert-BlockedSeries 'Unexpected machine*'
    $obs.PackageHash = $job.PackageHash
    $obs | ConvertTo-Json | Set-Content $log
    $review.Marker = 'phase 1'
    $review | ConvertTo-Json | Set-Content (Join-Path $trial review.json)
    Assert-BlockedSeries 'Missing independent*'
    Set-Content $image 'tampered'
    Assert-BlockedSeries 'Invalid product*'
    $receipt = Join-Path $trial result.json
    $saved = Get-Content $receipt -Raw | ConvertFrom-Json
    $saved.Hash = (Get-FileHash $image).Hash
    $saved | ConvertTo-Json | Set-Content $receipt
    Assert-BlockedSeries 'Invalid PNG*'
    $changed = Get-Content $meta -Raw | ConvertFrom-Json
    $changed.frame.screenFallback = $true
    $changed | ConvertTo-Json -Depth 5 | Set-Content $meta
    $saved.MetadataHash = (Get-FileHash $meta).Hash
    $saved | ConvertTo-Json | Set-Content $receipt
    Assert-BlockedSeries 'Missing strict*'
    $obs.Changes = @('cursor')
    $obs | ConvertTo-Json | Set-Content $log
    Assert-BlockedSeries 'Unstable*'
    'Trial sequence and negative evidence tests passed.'
} finally {
    if ((Resolve-Path -LiteralPath $root).Path -eq $root -and (Split-Path $root -Parent) -eq $env:TEMP) {
        Remove-Item -LiteralPath $root -Recurse -Force
    }
}
