# Run on the approved destination as the intended user, with a fresh verified package.
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$Package,
    [Parameter(Mandatory)][ValidatePattern('^[a-zA-Z0-9][a-zA-Z0-9-]*$')][string]$Machine,
    [Parameter(Mandatory)][ValidateRange(1,65535)][int]$Session,
    [Parameter(Mandatory)][ValidatePattern('^[0-9a-fA-F]{64}$')][string]$ManifestHash,
    [ValidatePattern('^[a-zA-Z0-9_-]+$')][string]$InspectionProcess,
    [ValidateSet('remote','rdp')][string]$Mode='remote',
    [switch]$SetupApproved
)
$ErrorActionPreference = 'Stop'
if (-not $SetupApproved) { throw 'Requires explicit setup approval.' }
if ($env:COMPUTERNAME -ne $Machine) { throw 'Wrong worker machine.' }
$root = (Resolve-Path -LiteralPath $Package).Path
if ($root -ne (Join-Path $HOME 'FlaUI-Worker') -or ((Get-Item -LiteralPath $root).Attributes -band [IO.FileAttributes]::ReparsePoint)) {
    throw 'Use a newly provisioned, unlinked FlaUI-Worker folder under the SSH user profile.'
}
$manifest = Join-Path $root 'manifest.json'
if ((Get-FileHash -LiteralPath $manifest).Hash -ne $ManifestHash) { throw 'Manifest hash mismatch.' }
$expected = @{}
foreach ($file in (Get-Content -LiteralPath $manifest -Raw | ConvertFrom-Json)) {
    $name = $file.file
    if ($name -notmatch '^(Worker|WinFormsTestApp)\\' -or $name -match '\.\.|:') { throw 'Unexpected package path.' }
    $expected.Add($name,$file.sha256)
}
foreach ($required in 'Worker\Worker.exe','WinFormsTestApp\WinFormsTestApp.exe') {
    if (-not $expected.ContainsKey($required)) { throw "Missing $required" }
}
foreach ($file in Get-ChildItem -LiteralPath $root -Force -Recurse) {
    if ($file.Attributes -band [IO.FileAttributes]::ReparsePoint) { throw 'Linked package item.' }
    if ($file.PSIsContainer -or $file.FullName -eq $manifest) { continue }
    $name = $file.FullName.Substring($root.Length + 1)
    if ((Get-FileHash -LiteralPath $file.FullName).Hash -ne $expected[$name]) { throw "Unverified file $name" }
    $expected.Remove($name)
}
if ($expected.Count) { throw 'Missing package files.' }
$user = [Security.Principal.WindowsIdentity]::GetCurrent().Name
$exe = Join-Path $root 'Worker\Worker.exe'
if (-not (Test-Path -LiteralPath $exe -PathType Leaf)) { throw 'Missing worker' }
$Mode = $Mode.ToLowerInvariant()
& $exe probe $Mode $Machine $Session
if ($LASTEXITCODE) { throw 'Session is disconnected or unavailable. No task registered.' }
$name = "FlaUI-Fixture-$Session"
if (Get-ScheduledTask -TaskName $name -ErrorAction SilentlyContinue) { throw 'Existing task left untouched.' }
$principal = New-ScheduledTaskPrincipal -UserId $user -LogonType Interactive -RunLevel Limited
$action = New-ScheduledTaskAction -Execute $exe -Argument "serve $Mode $Machine $Session $InspectionProcess" -WorkingDirectory $root
$settings = New-ScheduledTaskSettingsSet -ExecutionTimeLimit (New-TimeSpan -Hours 1) -MultipleInstances IgnoreNew
Register-ScheduledTask -TaskName $name -Action $action -Principal $principal -Settings $settings | Out-Null
Start-ScheduledTask -TaskName $name
$run = [guid]::NewGuid().ToString('N')
$line = & $exe call $Mode $Machine $Session status $run
if ($LASTEXITCODE -or !$line) { throw "Task $name was registered but did not answer. Inspect before use." }
$reply = $line | ConvertFrom-Json
if ($reply.Status -cne 'idle' -or $reply.Mode -cne $Mode -or $reply.Session -ne $Session -or
    $reply.Protocol -ne 2 -or [guid]$reply.Run -ne [guid]$run) {
    throw "Task $name was registered but did not confirm the requested idle worker."
}
$reply
