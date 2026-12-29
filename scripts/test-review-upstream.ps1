$ErrorActionPreference = 'Stop'
function Invoke-RestMethod {
    param($Uri, $Headers)
    if ($Uri -like '*api.github.com*') {
        return @{status='ahead';ahead_by=101;commits=@();files=@(@{filename='src/ScreenshotTool.cs'},@{filename='tests/foo.cs'})}
    }
    if ($Uri -like '*nuget*') { return @{versions=@('5.1.0','6.0.0-preview')} }
    return @{'latest-sdk'='10.0.100';'latest-runtime'='10.0.0'}
}
$report = (& (Join-Path $PSScriptRoot 'review-upstream.ps1')) -join [Environment]::NewLine
foreach ($item in 'Partial listing','strict native','Port missing regressions','latest stable 5.1.0') {
    if (-not $report.Contains($item)) { throw "Missing report evidence for $item" }
}
