# Run locally on the worker machine with a trusted product profile and an owned synthetic fixture.
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$Package,
    [Parameter(Mandatory)][ValidateSet('remote','rdp','child')][string]$Mode,
    [Parameter(Mandatory)][ValidateRange(1,65535)][int]$Session,
    [Parameter(Mandatory)][guid]$Run,
    [ValidatePattern('^[a-zA-Z0-9._-]{1,80}$')][string]$Workflow='adhoc',
    [string]$HostBinary,
    [Parameter(Mandatory)][pscustomobject]$Profile,
    [Parameter(Mandatory)][string]$Fixture,
    [Parameter(Mandatory)][ValidatePattern('^[a-fA-F0-9]{64}$')][string]$FixtureHash
)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
function Assert-LocalItem([string]$Path) {
    $part = [IO.Path]::GetFullPath($Path)
    if ($part -notmatch '^[a-z]:\\') { throw 'Require a local path.' }
    if ([IO.DriveInfo]::new([IO.Path]::GetPathRoot($part)).DriveType -ne 'Fixed') { throw 'Require a fixed drive.' }
    while ($part) {
        if ([IO.File]::GetAttributes($part) -band [IO.FileAttributes]::ReparsePoint) { throw 'Linked path.' }
        $part = [IO.Path]::GetDirectoryName($part)
    }
}
foreach ($item in $Package,$Fixture,$Profile.Manifest) {
    if ($item -notmatch '^[a-z]:\\') { throw 'Supply local absolute paths.' }
    Assert-LocalItem $item
}
$root = (Resolve-Path -LiteralPath $Package).ProviderPath
$source = (Resolve-Path -LiteralPath $Fixture).ProviderPath
foreach ($item in $root,$source,$Profile.Manifest) { Assert-LocalItem $item }
if ($Run -eq [guid]::Empty -or $source -ne $Profile.Fixture -or
    (Get-FileHash -LiteralPath $source).Hash -ne $FixtureHash -or
    (Get-FileHash -LiteralPath $Profile.Manifest).Hash -cne $Profile.ManifestHash) { throw 'Fixture or manifest mismatch.' }
if ($Mode -in 'remote','rdp' -and $env:COMPUTERNAME -ne 'eugene-gaming') { throw 'Unexpected destination.' }
$hostHash = $null
if ($Workflow -cne 'adhoc') {
    if (!$HostBinary -or $HostBinary -notmatch '^[a-z]:\\') { throw 'Named workflows require a local host binary.' }
    Assert-LocalItem $HostBinary
    $HostBinary = (Resolve-Path -LiteralPath $HostBinary).ProviderPath
    Assert-LocalItem $HostBinary
    $hostHash = (Get-FileHash -LiteralPath $HostBinary).Hash
}
$folder = Join-Path $root 'bindings'
[IO.Directory]::CreateDirectory($folder) | Out-Null
Assert-LocalItem $folder
$file = Join-Path $folder ($Run.ToString('N')+'.json')
$binding = [ordered]@{
    Dependencies = $Profile.Dependencies
    Workflow = $Workflow; HostBinary = $HostBinary; HostHash = $hostHash
    Run = $Run; Machine = [Environment]::MachineName; Mode = $Mode.ToLowerInvariant(); Session = $Session
    ProcessId = $Profile.ProcessId; ProcessName = $Profile.ProcessName; StartedTicks = $Profile.StartedTicks
    Window = $Profile.Window; Title = $Profile.Title; Manifest = $Profile.Manifest; ManifestHash = $Profile.ManifestHash
    Fixture = $source; FixtureHash = $FixtureHash.ToUpperInvariant(); Expires = [DateTimeOffset]::UtcNow.AddMinutes(5).ToString('o')
}
$bytes = [Text.Encoding]::UTF8.GetBytes(($binding | ConvertTo-Json -Compress))
$stream = [IO.File]::Open($file,[IO.FileMode]::CreateNew)
try { $stream.Write($bytes) } finally { $stream.Dispose() }
[pscustomobject]@{Run=$Run;BindingHash=[Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($bytes));Expires=$binding.Expires}
