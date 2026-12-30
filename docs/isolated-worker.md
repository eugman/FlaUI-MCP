# Isolated worker validation

Protocol 2 supports a bundled WinForms exercise and optional strict inspection of one already running, owned synthetic application. The exercise launches the fixture, invokes a control, checks the counter and captures a PNG for review. Product inspection sends no input. There is no general command, product launch, navigation or editing operation. The shared execution policy can select an eligible location and block dependent steps while independent quiet work continues. The product hosts do not yet dispatch jobs to this worker.

Windows Task View desktops share input. The local experiment uses a Windows child session with its own interactive desktop. Enabling it changes a machine setting. The remote experiment uses an existing SSH connection to a second machine and its interactive console. Anyone sitting there could be interrupted. SSH alone cannot establish that the console is clear. No public listener is needed.

## Offline checks

Use Windows x64, PowerShell 7 and .NET SDK 10. From Core, finish the normal build before publishing to avoid concurrent restores to the same project.

~~~powershell
./scripts/check.ps1
$package = Join-Path $env:TEMP "flaui-validation/worker"
./scripts/package-worker.ps1 -Destination $package
./scripts/test-worker-offline.ps1 -Package $package
(Get-FileHash (Join-Path $package manifest.json)).Hash
./scripts/test-child-session.ps1
~~~

Use a fresh package directory. Only run this against a trusted local build. The self-test checks a local pipe and the refusal path. It provides no evidence of desktop isolation. Run scripts/review-upstream.ps1 to compare the reviewed revisions in scripts/upstreams.json. The weekly workflow reports changes without merging them. Advance a baseline only after reviewing the diff and tests.

## Supervised setup

Obtain separate machine setup and foreground approval before changing settings, opening a viewer or using an interactive console. Keep both packages under the control of the intended Windows user. The approval flags are operator acknowledgments. The worker trusts that user and cannot protect against arbitrary programs already running as that user.

* For a local test, record the probe result. If disabled, run `./scripts/set-child-session.ps1 -Enabled $true -SetupApproved` with the required privileges. Launch the packaged Worker/Worker.exe with argument `viewer` in the parent. Recheck the probe for ChildSessionId. The viewer reports the observed session ID in its title. A zero exit code establishes only that an ID appeared. If Windows requests credentials, stop unattended setup and leave authentication to the operator. Inside the child, verify the session ID, assign $package to the same absolute path there and run `& (Join-Path $package 'Worker\Worker.exe') serve child $env:COMPUTERNAME $sessionId` from the same package. Stop if the viewer, login or UI isolation fails.
* For the remote test, verify the SSH host key and reserve the console. Copy the fresh package over the existing private connection to an absent `$HOME\FlaUI-Worker` on that machine. Transfer the installer separately. From that account on the destination type the intended machine name into $machine and run `./install-interactive-worker.ps1 -Package "$HOME\FlaUI-Worker" -Machine $machine -Session $sessionId -ManifestHash $trustedHash -SetupApproved` using the confirmed interactive console ID and the local manifest hash. The task runs once with limited privileges and a one-hour time limit. An existing task is left untouched. The installer checks for an active console before registration. A disconnected session fails this check. Confirm availability with the operator and verify worker status afterward.

The probe reports ChildAbsent when Windows supplies the [no-child sentinel](https://learn.microsoft.com/en-us/windows/win32/api/wtsapi32/nf-wtsapi32-wtsgetchildsessionid) with success or error 1168. The local Windows build returned the latter combination. Other failures prevent setup. Successful activation and desktop isolation still need live testing.

## Remote Desktop sessions

Use mode `rdp` explicitly for an active RDP session on the remote machine. The default remote mode requires a physical console. Reserve the remote session for testing, leave the client connected, unlocked and restored, and disable clipboard and drive redirection in the client before connecting. The worker cannot guarantee which redirections a client has negotiated. Use private synthetic files only.

Run quser on the destination and verify the session ID and user before deployment. Pass the same mode and ID to the installer, status, binding, trial and review scripts. For example, after staging a fresh verified package run on the destination

~~~powershell
./install-interactive-worker.ps1 -Package "$HOME\FlaUI-Worker" -Machine $machine -Session $sessionId -Mode rdp -ManifestHash $trustedHash -SetupApproved
~~~

The installer checks the active transport, user and RDP lock state. It registers a limited interactive task and verifies an idle response. A registration followed by a startup failure can leave a task to inspect and remove. The worker checks the session again at dispatch and during work. An unlocked RDP desktop can have no foreground window. In RDP mode the worker requires the Default input and thread desktops and an unlocked Windows session. A transition to the console invalidates the RDP route even if Windows keeps the session ID.

SSH runs in session 0. A short-lived SSH caller whose token has a different default owner allows its own user SID limited process queries on that caller only. This lets the limited worker verify the client image. The client checks the pipe owner against its user SID, the server process and its session before sending any job. Do not elevate the worker.

## Dispatch and recovery

The following examples use physical console mode. For RDP replace every mode value of remote with rdp in dispatch, recovery, binding creation, trials and series validation. Never switch an existing run between transports.

From the parent set $sessionId to the verified target ID and $machine to the Windows name of the remote machine. SSH must reach it by that name, with its host key saved in known_hosts as that name plus `.local`. For a child use Mode child, replace Machine with ChildPackage = $package. Use a fresh GUID for each new exercise and retain it across recovery.

~~~powershell
$job = @{ Mode = 'remote'; Machine = $machine; Session = $sessionId; Run = [guid]::NewGuid() }
$job.Run
./scripts/invoke-worker.ps1 @job -Operation status
# Only when idle, approved and supervised
./scripts/invoke-worker.ps1 @job -Operation fixture -TestApproved -EvidenceDirectory $evidence
~~~

Set $evidence to a private review directory before dispatch. Use the same parameters with -Operation cancel or -Operation result to recover. Check Status even on normal script return. The worker CLI returns exit 2 for blocked, failed or pending results. A transport failure or pending result means the action may have happened. Inspect the original run before taking further action. Cancellation is cooperative and cannot preempt a stuck native call. Keep incomplete transfers separate. Verify the pixels and app state manually even when hashes match.

A heartbeat gap of ten seconds cancels the run permanently. A stalled UI Automation call can keep the worker busy even after its owned fixture terminates. Preserve the run and owner.json, inspect the recorded identity and result, and stop only the matching test worker before provisioning a fresh worker. Never replay an uncertain operation.

Stop the worker after the run. For remote tests verify the task action and ownership, stop and unregister only the newly created FlaUI-Fixture-<session> task, then remove the staged package after retaining required evidence. For child tests exit the fixture and worker and log off only the test child. Close the viewer, verify no child remains and restore the recorded setting with set-child-session.ps1 if changed. Remove the temporary package.

## Inspect an owned product window

The trusted operator selects one process name at worker startup. For a remote task add -InspectionProcess to the installer. For a child append the name after the session ID in the serve command. Omit it for a fixture-only worker. A process name grants no authority to use other windows. Binding creation belongs on the target machine, under the same trusted account, after package verification and installation. Use PowerShell 7.

| Priority | Process name | Profile checks |
| --- | --- | --- |
| 1 | PBIDesktop | Open generated report, permitted capture, completed startup and local report and model references |
| 2 | TabularEditor3 | Active offline run, local model hash and title marker, explicit native HWND from the owned window |
| 3 | CamtasiaStudio | Host-launched copied project with completed launch, no load errors and matching document title |

Use a trusted run folder, an independent trusted fixture path and SHA-256 from preparation, and the exact expected native title. Never derive authorization from a newly discovered document or arbitrary manifest. The profile and binding scripts are trusted local code. Verify the selected host binary is the build that produced the run. Its digest alone cannot establish that relationship. Hashes establish consistency with the supplied inputs, not ownership or loaded document contents. Power BI also pins definition.pbir and definition.pbism. Other data files and media can change independently. The editor may hold unsaved state. Do not interrupt an active host or bypass its desktop lease to take a capture.

~~~powershell
# On the worker, $product and $core point to the respective trusted checkouts.
$params = @{RunDirectory=$ownedRun; Title=$expectedTitle}
# For TE3 only, set $params.Window to the verified native HWND.
$target = & "$product/scripts/Get-InspectionProfile.ps1" @params
$request = & "$core/scripts/New-InspectionBinding.ps1" -Package $package -Mode remote -Session $sessionId -Run ([guid]::NewGuid()) -Profile $target -Fixture $trustedPath -FixtureHash $trustedHash -Workflow $workflow -HostBinary $hostDll
$request
~~~

Return only the run ID and binding hash through the private connection. Use them within five minutes, exactly once. Both sides must use the same mode. For child trials the parent and child must have the same absolute package path. Run the following on the parent under supervision with the local copy of the same build.

~~~powershell
$job = @{Mode='remote'; Machine=$machine; Session=$sessionId; Run=$request.Run; BindingHash=$request.BindingHash}
./scripts/Invoke-InspectionTrial.ps1 @job -Operation inspect -LocalPackage $package -EvidenceDirectory $evidence -TestApproved
~~~

The parent observer records changes to foreground, focus, cursor, clipboard sequence and desktop membership. It rejects unreliable samples and gaps over 250 ms. It checks retrospectively. A short disturbance can escape sampling, deliberate pointer movement counts as instability, and a disconnected request can outlive the monitor. Keep the pointer stationary during this supervised test and check typing independently. Stop on any failed trial. Preserve its observation file and query the same run for recovery. Never treat an empty observation, clean samples alone, or an unreviewed image as a pass.

For qualification, choose a versioned workflow identifier such as pbi-five-pages-v1 before starting. Supply the actual product host assembly path in HostBinary. Its hash is checked when the binding is read and at capture. Use the trusted original package manifest hash and host assembly hash from deployment when checking a series. The capture records the worker machine, workflow, host assembly hash and package manifest hash. Ad hoc bindings remain usable for diagnostics only. Keep separate private directories for each workflow, machine, build and session. Review fixture.png and capture.json in each run folder against a unique expected visual marker. Only after checking typing and image freshness, write review.json there with Run, Hash from the result, Marker, Verdict ("accepted") and TypingUnaffected (boolean true). Run the following to check the most recent ten logs in modification-time order.

~~~powershell
./scripts/Test-InspectionSeries.ps1 -EvidenceDirectory $evidence -Mode remote -Session $sessionId -ProcessName $targetProcess -Machine $machine -Workflow $workflow -PackageHash $manifestHash -HostHash $hostHash
~~~

This local consistency check trusts the review records and directory history. It never enables automation. Keep trial evidence private. The same product profile scripts can be tested offline with scripts/Test-InspectionProfile.ps1 in each product repo. To exercise a disposable packaged worker too, supply -BindingScript pointing to Core's New-InspectionBinding.ps1 and -WorkerPackage pointing to a scratch package. These tests add synthetic bindings, so use a separate fresh package for deployment.

## Promotion criteria

The local focus harness in scripts/test-isolation.ps1 takes foreground during setup. Use -MachineClear only in an approved window and add -RequireTyping for the typing trial. During setup click the blank sentinel textbox if Windows keeps another application in front. Leave the pointer still and wait for the Ready title before typing. Require the expected fresh test result for each phase. Exercise disconnect, lock, stale identity, cancellation, contention and lost replies. Record any foreground, keyboard focus, pointer, clipboard or typing disturbance. Stop on disturbance or unrelated pixels.

After synthetic validation, exercise the read-only profiles in order of Power BI, TE3 and Camtasia. Keep actions blocked until each has a separate verified adapter. Use owned disposable fixtures and verify postconditions and fresh captures. Start with five report pages, a model inspection and a copied timeline. Require ten consecutive clean trials per workflow and location before enabling unattended operation there. Never fall back to local foreground. No product/location pair has passed this gate yet.
