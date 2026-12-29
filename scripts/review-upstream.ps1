[CmdletBinding()]
param([string]$OutputPath, [switch]$Offline)
$ErrorActionPreference = 'Stop'
$baselines = Get-Content -Raw (Join-Path $PSScriptRoot 'upstreams.json') | ConvertFrom-Json -AsHashtable
$headers = @{ 'User-Agent' = 'FlaUI-Core-review' }
if ($env:GITHUB_TOKEN) { $headers.Authorization = "Bearer $env:GITHUB_TOKEN" }
$lines = [Collections.Generic.List[string]]::new()
$lines.Add('# Upstream changes')
foreach ($entry in $baselines.GetEnumerator()) {
    $repo = $entry.Key
    $base = $entry.Value
    if ($repo -notmatch '^[a-zA-Z0-9-]+/FlaUI-MCP$' -or $base -notmatch '^[0-9a-f]{40}$') { throw 'Invalid reviewed revision' }
    $url = "https://github.com/$repo/compare/$base...main"
    $lines.Add("## [$repo]($url)")
    if ($Offline) { continue }
    $comparison = Invoke-RestMethod -Headers $headers -Uri "https://api.github.com/repos/$repo/compare/$base...main?per_page=100"
    $lines.Add("Status $($comparison.status), $($comparison.ahead_by) commits ahead. Review the linked comparison for full history.")
    if ($comparison.ahead_by -gt 100 -or $comparison.files.Count -ge 300) {
        $lines.Add('Partial listing. GitHub limits this view to 100 commits and 300 files. Review the full comparison.')
    }
    foreach ($commit in $comparison.commits) {
        $title = ($commit.commit.message -split '[\r\n]')[0] -replace '[^a-zA-Z0-9 .#_/-]', ''
        $lines.Add("- [$($commit.sha.Substring(0,8))]($($commit.html_url)) $title")
    }
    foreach ($item in $comparison.files) {
        $file = $item.filename -replace '[^a-zA-Z0-9 ._/-]', ''
        $action = switch -Regex ($file) {
            'test' { 'Compare against offline and live suites. Port missing regressions.'; break }
            'snapshot|screenshot|capture' { 'Compare strict native evidence and snapshot budgets. Check for screen fallback.'; break }
            'grant|input|click|modal|batch' { 'Review against guarded dispatch and pending-operation protections.'; break }
            'csproj|global.json|workflows' { 'Check runtime and packaging compatibility.'; break }
            default { 'Inspect local equivalents before porting.' }
        }
        $lines.Add("- $file - $action")
    }
}
if (-not $Offline) {
    $lines.Add('## Servicing checks')
    $release = Invoke-RestMethod 'https://dotnetcli.blob.core.windows.net/dotnet/release-metadata/10.0/releases.json'
    $lines.Add("- .NET 10 SDK $($release.'latest-sdk'), runtime $($release.'latest-runtime')")
    [xml]$project = Get-Content -Raw (Join-Path $PSScriptRoot '../src/FlaUI.Mcp/FlaUI.Mcp.csproj')
    foreach ($dep in $project.Project.ItemGroup.PackageReference) {
        if ($dep.Include -notlike 'FlaUI.*') { continue }
        $latest = (Invoke-RestMethod "https://api.nuget.org/v3-flatcontainer/$($dep.Include.ToLowerInvariant())/index.json").versions |
            Where-Object { $_ -match '^\d+\.\d+\.\d+$' } | Sort-Object { [version]$_ } | Select-Object -Last 1
        $lines.Add("- $($dep.Include) pinned $($dep.Version), latest stable $latest")
    }
}
if ($OutputPath) { $lines | Out-File -LiteralPath $OutputPath -NoClobber -Encoding utf8 }
else { $lines }
