# Inspection requires a one-run binding on the worker machine.
[CmdletBinding()]
param(
    [Parameter(Mandatory)][ValidateSet('remote','rdp','child')][string]$Mode,
    [Parameter(Mandatory)][ValidateRange(1,65535)][int]$Session,
    [Parameter(Mandatory)][ValidateSet('status','fixture','inspect','cancel','result')][string]$Operation,
    [Parameter(Mandatory)][guid]$Run,
    [ValidatePattern('^[0-9a-fA-F]{64}$')][string]$BindingHash,
    # Required for remote and rdp. SSH expects its host key under MACHINE.local.
    [ValidatePattern('^[a-zA-Z0-9][a-zA-Z0-9-]*$')][string]$Machine,
    [string]$ChildPackage,
    [switch]$TestApproved,
    [string]$EvidenceDirectory
)
$ErrorActionPreference = 'Stop'
if ($Operation -eq 'fixture' -and -not $TestApproved) { throw 'Requires explicit supervised fixture approval.' }
if ($Operation -eq 'inspect' -and !$BindingHash) { throw 'Requires a product fixture binding.' }
if ($Mode -in 'remote','rdp' -and !$Machine) { throw 'Requires the worker machine name.' }
if ($BindingHash) { $BindingHash = $BindingHash.ToUpperInvariant() }
$Mode = $Mode.ToLowerInvariant()
$Operation = $Operation.ToLowerInvariant()
$id = $Run.ToString('N')
$sshOptions = @('-o',"HostName=$Machine",'-o',"HostKeyAlias=$Machine.local",'-o','BatchMode=yes',
    '-o','StrictHostKeyChecking=yes','-o','UpdateHostKeys=no','-o','ConnectTimeout=5','-o','ServerAliveInterval=3','-o','ServerAliveCountMax=2')
function Request-FixtureStep([string]$Step) {
    $extra = @()
    if ($Step -eq 'inspect') { $extra = @($BindingHash) }
    if ($Mode -in 'remote','rdp') {
        $line = ssh.exe @sshOptions $Machine "FlaUI-Worker\Worker\Worker.exe call $Mode $Machine $Session $Step $id $extra"
    } else {
        $line = & (Join-Path $ChildPackage 'Worker\Worker.exe') call child $env:COMPUTERNAME $Session $Step $id @extra
    }
    if ($LASTEXITCODE -notin 0,2 -or -not $line) { throw "Transport lost. Inspect run $id without replay." }
    $reply = $line | ConvertFrom-Json
    if ($reply.Protocol -ne 2 -or $reply.Mode -ne $Mode -or $reply.Session -ne $Session -or [guid]$reply.Run -ne $Run) {
        throw 'Worker response identity mismatch.'
    }
    return $reply
}
$reply = Request-FixtureStep $Operation
if ($Operation -in 'fixture','inspect') {
    $watch = [Diagnostics.Stopwatch]::StartNew()
    while ($reply.Status -eq 'running' -and $watch.Elapsed.TotalSeconds -lt 75) {
        Start-Sleep -Milliseconds 650
        $reply = Request-FixtureStep 'result'
    }
    if ($reply.Status -eq 'running') {
        Request-FixtureStep 'cancel' | Out-Null
        throw "Cancellation requested for $id. Outcome pending. Inspect before proceeding."
    }
}
if ($reply.Hash -and ($reply.Status -cne 'unverified' -or !$reply.MetadataHash)) { throw 'Incomplete evidence.' }
if ($reply.Hash -and [string]$reply.BindingHash -cne [string]$BindingHash) { throw 'Evidence binding mismatch.' }
if ($reply.Hash -and $EvidenceDirectory) {
    $EvidenceDirectory = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($EvidenceDirectory)
    $out = Join-Path $EvidenceDirectory $id
    if (Test-Path -LiteralPath $out) { throw 'Refusing to replace evidence.' }
    $final = $out
    $out = Join-Path $EvidenceDirectory ".$id-$([guid]::NewGuid().ToString('N')).partial"
    New-Item -ItemType Directory -Path $out | Out-Null
    try {
        foreach ($file in 'fixture.png','capture.json','result.json') {
            $path = Join-Path $out $file
            if ($Mode -in 'remote','rdp') {
                scp.exe @sshOptions "${Machine}:FlaUI-Worker/runs/$id/$file" $path
                if ($LASTEXITCODE) { throw 'Evidence transfer failed.' }
            } else {
                Copy-Item -LiteralPath (Join-Path $ChildPackage "runs/$id/$file") -Destination $path
            }
        }
        $record = Get-Content -Raw -LiteralPath (Join-Path $out 'result.json') | ConvertFrom-Json
        if ([string]$record.BindingHash -cne [string]$BindingHash -or [guid]$record.Run -ne $Run -or $record.Mode -ne $Mode -or $record.Session -ne $Session -or
            $record.Protocol -ne $reply.Protocol -or $record.Status -ne $reply.Status -or $record.Hash -ne $reply.Hash -or
            $record.MetadataHash -ne $reply.MetadataHash -or $record.Detail -ne $reply.Detail) { throw 'Result mismatch.' }
        if ((Get-FileHash -LiteralPath (Join-Path $out 'fixture.png')).Hash -ne $reply.Hash) { throw 'Evidence mismatch.' }
        if ((Get-FileHash -LiteralPath (Join-Path $out 'capture.json')).Hash -ne $reply.MetadataHash) { throw 'Metadata mismatch.' }
        [IO.Directory]::Move($out,$final)
    } catch {
        throw "Unverified transfer retained at $out. Inspect run $id before proceeding. $($_.Exception.Message)"
    }
}
$reply
