# Run from the parent with a trusted local package during a supervised trial.
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$LocalPackage,
    [Parameter(Mandatory)][ValidateSet('remote','rdp','child')][string]$Mode,
    [Parameter(Mandatory)][ValidateRange(1,65535)][int]$Session,
    [Parameter(Mandatory)][guid]$Run,
    [ValidatePattern('^[a-zA-Z0-9][a-zA-Z0-9-]*$')][string]$Machine,
    [Parameter(Mandatory)][string]$EvidenceDirectory,
    [Parameter(Mandatory)][ValidateSet('fixture','inspect')][string]$Operation,
    [ValidatePattern('^[0-9a-fA-F]{64}$')][string]$BindingHash,
    [switch]$TestApproved
)
$ErrorActionPreference = 'Stop'
if (!$TestApproved) { throw 'Requires a supervised desktop trial.' }
if (($Operation -eq 'inspect') -ne [bool]$BindingHash) { throw 'Supply a binding only for inspection.' }
$local = (Resolve-Path -LiteralPath $LocalPackage).ProviderPath
$directory = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($EvidenceDirectory)
$log = Join-Path $directory ($Run.ToString('N')+'.observation.json')
[IO.Directory]::CreateDirectory($directory) | Out-Null
$job = @{Mode=$Mode; Session=$Session; Run=$Run; Operation=$Operation; ChildPackage=$local; EvidenceDirectory=$directory}
if ($BindingHash) { $job.BindingHash=$BindingHash }
if ($Machine) { $job.Machine=$Machine }
$packageHash = (Get-FileHash -LiteralPath (Join-Path $local 'manifest.json')).Hash
$start = [Diagnostics.ProcessStartInfo]::new((Join-Path $local 'Worker\Worker.exe'),"observe $Run")
$start.UseShellExecute = $false
$start.CreateNoWindow = $true
$start.RedirectStandardInput = $true
$start.RedirectStandardOutput = $true
$stream = [IO.File]::Open($log,[IO.FileMode]::CreateNew)
$observer = $null
try {
    $observer = [Diagnostics.Process]::Start($start)
    $ready = $observer.StandardOutput.ReadLineAsync()
    if (!$ready.Wait(10000) -or $ready.Result -cne 'ready') { throw 'No reliable baseline. Nothing dispatched.' }
    $result = & (Join-Path $PSScriptRoot 'invoke-worker.ps1') @job -TestApproved
} finally {
    try {
        if ($observer -and !$observer.HasExited) {
            $observer.StandardInput.WriteLine('stop')
            if (!$observer.WaitForExit(10000)) { throw 'Parent observation timed out. Inspect the run without replay.' }
            $line = $observer.StandardOutput.ReadLine()
            if ($line) {
                $observed = $line | ConvertFrom-Json -AsHashtable
                $observed.PackageHash = $packageHash
                $stream.Write([Text.Encoding]::UTF8.GetBytes(($observed | ConvertTo-Json -Compress)))
            }
        }
    } finally {
        $stream.Dispose()
        if ($observer) {
            if (!$observer.HasExited) { $observer.Kill() }
            $observer.Dispose()
        }
    }
}
$sample = Get-Content -LiteralPath $log -Raw | ConvertFrom-Json
if (!$sample -or [guid]$sample.Run -ne $Run -or !$sample.Stable) { throw "Unstable or incomplete trial. Inspect $log and run $Run without replay." }
$receipt = Join-Path $directory ($Run.ToString('N')+'/result.json')
if ($result.Status -cne 'unverified' -or !$result.Hash -or !$result.MetadataHash -or !(Test-Path -LiteralPath $receipt -PathType Leaf)) {
    throw "Trial produced no complete evidence. Inspect run $Run and its $($result.Status) result without replay."
}
if ($Operation -eq 'inspect') {
    $capture = Get-Content -LiteralPath (Join-Path (Split-Path $receipt -Parent) 'capture.json') -Raw | ConvertFrom-Json
    if ($capture.PackageHash -cne $packageHash) {
        throw "Worker and observer packages differ. Inspect run $Run without replay."
    }
}
[pscustomobject]@{Result=$result;Observation=$sample;ReviewRequired=$true}
