# Derive a read-only target from this host's own trusted run folder. No process discovery.
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$RunDirectory,
    [Parameter(Mandatory)][string]$Title,
    [Parameter(Mandatory)][long]$Window
)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
if ($RunDirectory -notmatch '^[a-z]:\\' -or [IO.DriveInfo]::new([IO.Path]::GetPathRoot($RunDirectory)).DriveType -ne 'Fixed') {
    throw 'Supply an absolute local run directory.'
}
function Assert-Unlinked([string]$Path) {
    $part = [IO.Path]::GetFullPath($Path)
    while ($part) {
        if ([IO.File]::GetAttributes($part) -band [IO.FileAttributes]::ReparsePoint) { throw 'Linked host evidence.' }
        $part = [IO.Path]::GetDirectoryName($part)
    }
}
$dependencies = @{}
$dir = (Resolve-Path -LiteralPath $RunDirectory).ProviderPath
$path = Join-Path $dir manifest.json
Assert-Unlinked $path
$bytes = [IO.File]::ReadAllBytes($path)
$m = [Text.Encoding]::UTF8.GetString($bytes).TrimStart([char]0xfeff) | ConvertFrom-Json
if ($m.error) { throw 'Host reported an error.' }

$id = $m.runId
if ($id -cnotmatch '^fla_\d{8}_\d{6}_[a-f0-9]{8}$') { throw 'Expected a local run.' }
$fixture = Join-Path $dir "$id.bim"
Assert-Unlinked $fixture
if ($m.schemaVersion -ne 3 -or $id -cnotmatch '^fla_\d{8}_\d{6}_[a-f0-9]{8}$' -or
    $m.settingsRestored -ne $false -or $m.needsRecovery -ne $true -or $m.cleanupError -or $m.journalError -or
    $m.output -ne $dir -or $m.database -or $m.passed -or $m.launchRequestedTicks -le 0 -or
    $m.processStartedTicks -lt $m.launchRequestedTicks -or [IO.Path]::GetFileName($m.te3Path) -ne 'TabularEditor3.exe' -or
    $Title -cnotin @("$id - Tabular Editor 3", "$id.bim - Tabular Editor 3") -or
    (Get-FileHash -LiteralPath $fixture).Hash -ne $m.sourceHashes.'fixture.bim') {
    throw 'Expected an owned local synthetic model with a recorded launch.'
}
$started = $m.processStartedTicks

if ((Split-Path $dir -Leaf) -cne $id -or $m.processId -le 0 -or $started -le 0 -or $Window -le 0 -or $Title.Length -ge 511) {
    throw 'Missing or invalid host identity.'
}
[pscustomobject]@{
    Dependencies=$dependencies
    Manifest=$path; ManifestHash=[Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($bytes))
    Fixture=$fixture; ProcessName='TabularEditor3'; ProcessId=[int]$m.processId; StartedTicks=[long]$started
    Window=[long]$Window; Title=$Title
}
