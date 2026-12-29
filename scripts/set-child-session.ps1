[CmdletBinding()]
param([Parameter(Mandatory)][bool]$Enabled, [switch]$SetupApproved)
$ErrorActionPreference = 'Stop'
if (-not $SetupApproved) { throw 'Changing child sessions requires explicit machine setup approval.' }
$previous = & (Join-Path $PSScriptRoot 'test-child-session.ps1')
if (-not $previous.ChildQuerySucceeded -or $null -eq $previous.Enabled -or $null -ne $previous.ChildSessionId) { throw 'Cannot safely change the setting.' }
if ($previous.Enabled -eq $Enabled) { return $previous }
if (-not ('FlaUI.Setup.ChildSession' -as [type])) {
    Add-Type -TypeDefinition @"
using System.Runtime.InteropServices;
namespace FlaUI.Setup {
    public static class ChildSession {
        [DllImport("wtsapi32.dll", SetLastError=true)]
        public static extern bool WTSEnableChildSessions(bool enabled);
    }
}
"@
}
if (-not [FlaUI.Setup.ChildSession]::WTSEnableChildSessions($Enabled)) {
    throw [ComponentModel.Win32Exception]::new([Runtime.InteropServices.Marshal]::GetLastWin32Error())
}
$after = & (Join-Path $PSScriptRoot 'test-child-session.ps1')
if ($after.Enabled -ne $Enabled) { throw 'Child-session state did not change as requested.' }
[pscustomobject]@{ Previous = $previous.Enabled; Enabled = $after.Enabled }
