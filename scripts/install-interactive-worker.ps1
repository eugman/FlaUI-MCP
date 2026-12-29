# Run on the approved destination as the intended user, with a fresh verified package.
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$Package,
    [Parameter(Mandatory)][ValidateRange(1,65535)][int]$Session,
    [Parameter(Mandatory)][ValidatePattern('^[0-9a-fA-F]{64}$')][string]$ManifestHash,
    [ValidatePattern('^[a-zA-Z0-9_-]+$')][string]$InspectionProcess,
    [switch]$SetupApproved
)
$ErrorActionPreference = 'Stop'
if (-not $SetupApproved) { throw 'Requires explicit setup approval.' }
if ($env:COMPUTERNAME -ne 'eugene-gaming') { throw 'Wrong worker machine.' }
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
& $exe probe remote eugene-gaming $Session
if ($LASTEXITCODE) { throw 'Console is disconnected or unavailable. No task registered.' }
$name = "FlaUI-Fixture-$Session"
if (Get-ScheduledTask -TaskName $name -ErrorAction SilentlyContinue) { throw 'Existing task left untouched.' }
$principal = New-ScheduledTaskPrincipal -UserId $user -LogonType Interactive -RunLevel Limited
$action = New-ScheduledTaskAction -Execute $exe -Argument "serve remote eugene-gaming $Session $InspectionProcess" -WorkingDirectory $root
$settings = New-ScheduledTaskSettingsSet -ExecutionTimeLimit (New-TimeSpan -Hours 1) -MultipleInstances IgnoreNew
Register-ScheduledTask -TaskName $name -Action $action -Principal $principal -Settings $settings | Out-Null
Start-ScheduledTask -TaskName $name
