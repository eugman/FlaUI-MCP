[CmdletBinding()]
param([Parameter(Mandatory)][string]$Destination)
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$target = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($Destination)
if (Test-Path -LiteralPath $target) { throw 'Choose a new package folder.' }
Push-Location -LiteralPath $root
try {
    $version = dotnet --version
    if ($LASTEXITCODE -or $version -notlike '10.*') { throw 'Install the .NET 10 SDK before packaging.' }
    foreach ($project in 'automation/Worker/Worker.csproj','tests/TestApps/WinFormsTestApp/WinFormsTestApp.csproj') {
        $name = [IO.Path]::GetFileNameWithoutExtension($project)
        dotnet publish (Join-Path $root $project) -r win-x64 -c Release --self-contained true -o (Join-Path $target $name) -m:2 -nr:false
        if ($LASTEXITCODE) { throw "Publish failed for $name" }
    }
    Get-ChildItem -LiteralPath $target -Force -Recurse -File | ForEach-Object {
        [pscustomobject]@{file=[IO.Path]::GetRelativePath($target,$_.FullName);sha256=(Get-FileHash -LiteralPath $_.FullName).Hash}
    } | ConvertTo-Json -AsArray | Set-Content -LiteralPath (Join-Path $target 'manifest.json') -Encoding utf8
} finally { Pop-Location }
