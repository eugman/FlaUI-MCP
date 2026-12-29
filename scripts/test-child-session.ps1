# Read-only preflight. This never enables a session, connects, or changes the desktop.
$ErrorActionPreference = 'Stop'
if (-not $IsWindows) { throw 'Requires PowerShell 7 on Windows.' }
if (-not ('FlaUI.Probe.ChildSession' -as [type])) {
    Add-Type -TypeDefinition @"
using System.Runtime.InteropServices;
namespace FlaUI.Probe {
    public static class ChildSession {
        [DllImport("wtsapi32.dll", SetLastError=true)]
        public static extern bool WTSIsChildSessionsEnabled(out bool enabled);

        [DllImport("wtsapi32.dll", SetLastError=true)]
        public static extern bool WTSGetChildSessionId(out uint id);
    }
}
"@
}
$enabled = $false
$known = [FlaUI.Probe.ChildSession]::WTSIsChildSessionsEnabled([ref]$enabled)
$errorCode = [Runtime.InteropServices.Marshal]::GetLastWin32Error()
[uint32]$childId = 0
$found = [FlaUI.Probe.ChildSession]::WTSGetChildSessionId([ref]$childId)
$childError = [Runtime.InteropServices.Marshal]::GetLastWin32Error()
$current = [Diagnostics.Process]::GetCurrentProcess().SessionId
[pscustomobject]@{
    WindowsVersion = [Environment]::OSVersion.Version.ToString()
    SessionId = $current
    Enabled = if ($known) { $enabled }
    QueryError = if (-not $known) { $errorCode }
    ChildQuerySucceeded = $found
    ChildQueryError = if (!$found) { $childError }
    # Some builds return ERROR_NOT_FOUND alongside the documented no-child sentinel.
    ChildAbsent = $childId -eq [uint32]::MaxValue -and ($found -or $childError -eq 1168)
    ChildSessionId = if ($found -and $childId -ne [uint32]::MaxValue) { $childId }
    RdpControlRegistered = $null -ne [type]::GetTypeFromProgID('MsTscAx.MsTscAx')
}
