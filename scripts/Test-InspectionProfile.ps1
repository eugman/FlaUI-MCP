# Synthetic host evidence only. Never start a product or inspect the desktop.
[CmdletBinding()]
param([string]$BindingScript,[string]$WorkerPackage)
$ErrorActionPreference = 'Stop'
$root = Join-Path $env:TEMP ('inspection-profile-'+[guid]::NewGuid().ToString('N'))
$scriptPath = Join-Path $PSScriptRoot 'Get-InspectionProfile.ps1'
$id = 'fla_20261229_123456_1234abcd'
$dir = Join-Path $root $id
$path = Join-Path $dir 'manifest.json'
$parameters = @{RunDirectory=$dir}
function Assert-Refused($manifest,$caption) {
    $manifest | ConvertTo-Json -Depth 6 | Set-Content -LiteralPath $path
    try { & $scriptPath @parameters -Title $caption | Out-Null }
    catch { if ($_.Exception.Message -notmatch '^(Expected |Missing or invalid|Host reported)') { throw }; return }
    throw 'Unsafe profile accepted.'
}
New-Item -ItemType Directory -Path (Join-Path $dir project) | Out-Null
try {
    $m = @{sessionId=$id;schemaVersion=3;processId=42;window=888;startedTicks=638765432101234567L;error=$null}

    $title = "$id - Tabular Editor 3"
    $fixture = Join-Path $dir "$id.bim"
    $parameters.Window = 888
    $m += @{settingsRestored=$false;needsRecovery=$true;cleanupError=$null;journalError=$null;runId=$id;output=$dir;database='';passed=$false;launchRequestedTicks=100;processStartedTicks=$m.startedTicks
        te3Path='C:\Program Files\Tabular Editor 3\TabularEditor3.exe'}

    Set-Content -LiteralPath $fixture 'synthetic'
    $hash = (Get-FileHash -LiteralPath $fixture).Hash
    $m.sourceHashes = @{'fixture.bim'=$hash}
    $m | ConvertTo-Json -Depth 6 | Set-Content -LiteralPath $path
    $profileData = & $scriptPath @parameters -Title $title
    if ($profileData.Window -ne 888 -or $profileData.Fixture -ne $fixture -or
        $profileData.ProcessId -ne 42 -or $profileData.StartedTicks -ne 638765432101234567L -or
        $profileData.ManifestHash -ne (Get-FileHash -LiteralPath $path).Hash) { throw 'Wrong target.' }
    if ($BindingScript) {
        $run = [guid]::NewGuid()
        $job = @{Package=$root;Mode='child';Session=2;Run=$run;Profile=$profileData;Fixture=$fixture;FixtureHash=$hash}
        $result = & $BindingScript @job
        $binding = Join-Path $root ('bindings/'+$run.ToString('N')+'.json')
        $record = Get-Content -LiteralPath $binding -Raw | ConvertFrom-Json
        if ($result.BindingHash -ne (Get-FileHash -LiteralPath $binding).Hash -or
            $record.StartedTicks -ne $profileData.StartedTicks -or $record.Title -cne $title -or
            $record.ProcessName -ne $profileData.ProcessName -or $record.Session -ne 2) { throw 'Binding changed.' }
        if ($WorkerPackage) {
            $exe = Join-Path $WorkerPackage 'Worker\Worker.exe'
            $job.Run = [guid]::NewGuid()
            $job.Package = $WorkerPackage
            $job.Workflow = 'offline-profile-v1'
            $job.HostBinary = Join-Path $root 'sample-host.dll'
            Set-Content -LiteralPath $job.HostBinary 'first-build'
            $test = & $BindingScript @job
            $arguments = @('validate','child','2',$job.Run.ToString('N'),$test.BindingHash,$profileData.ProcessName)
            & $exe @arguments
            if ($LASTEXITCODE) { throw 'Packaged worker rejected product binding.' }
            Set-Content -LiteralPath $job.HostBinary 'second-build'
            & $exe @arguments 2>$null
            if (!$LASTEXITCODE) { throw 'Changed host build accepted.' }
            Set-Content -LiteralPath $job.HostBinary 'first-build'
            & $exe @arguments
            if ($LASTEXITCODE) { throw 'Restored host binding rejected.' }
            $arguments[-1] = 'WrongApp'
            & $exe @arguments 2>$null
            if (!$LASTEXITCODE) { throw 'Unexpected process accepted.' }
            $global:LASTEXITCODE = 0
        }
        $job.Run = [guid]::NewGuid()
        $job.FixtureHash = '0'*64
        $blocked = $false
        try { & $BindingScript @job | Out-Null } catch { if ($_.Exception.Message -notlike 'Fixture or manifest*') { throw }; $blocked=$true }
        if (!$blocked) { throw 'Wrong fixture hash accepted.' }
    }
    Assert-Refused $m 'Unrelated document'
    Assert-Refused $m "other-$title"
    Assert-Refused $m "$id-copy - Tabular Editor 3"
    Assert-Refused $m "$title - backup"
    foreach ($change in @(@{processId=0},@{error='failed'},@{settingsRestored=$true},@{database='personal'},@{processStartedTicks=1},@{passed=$true},@{sourceHashes=@{'fixture.bim'='wrong'}})) {
        $bad = $m.Clone()
        foreach ($key in $change.Keys) { $bad[$key] = $change[$key] }
        Assert-Refused $bad $title
    }
    "Passed $($profileData.ProcessName) profile and refusal tests."
} finally {
    if ((Resolve-Path -LiteralPath $root).Path -eq $root -and (Split-Path $root -Parent) -eq $env:TEMP) {
        Remove-Item -LiteralPath $root -Recurse -Force
    }
}
