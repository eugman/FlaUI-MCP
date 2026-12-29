# Isolated worker validation

The worker accepts one bundled WinForms exercise. It launches that fixture, invokes a control, checks the counter and captures a PNG for review. It cannot run a user command or operate Power BI, TE3 or Camtasia. The shared execution policy can select an eligible location and block dependent steps while independent quiet work continues. The product hosts do not yet dispatch jobs to this worker.

Windows Task View desktops share input. The local experiment uses a Windows child session with its own interactive desktop. Enabling it changes a machine setting. The remote experiment uses the existing SSH connection to eugene-gaming and its interactive console. Anyone sitting there could be interrupted. SSH alone cannot establish that the console is clear. No public listener is needed.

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

* For a local test, record the probe result. If disabled, run `./scripts/set-child-session.ps1 -Enabled $true -SetupApproved` with the required privileges. Launch the packaged Worker/Worker.exe with argument `viewer` in the parent. Recheck the probe for ChildSessionId. Inside the child, verify the session ID, assign $package to the same absolute path there and run `& (Join-Path $package 'Worker\Worker.exe') serve child $env:COMPUTERNAME $sessionId` from the same package. Stop if the viewer, login or UI isolation fails.
* For the remote test, verify the SSH host key and reserve the console. Copy the fresh package over the existing private connection to an absent `$HOME\FlaUI-Worker` on eugene-gaming. Transfer the installer separately. From that account on the destination run `./install-interactive-worker.ps1 -Package "$HOME\FlaUI-Worker" -Session $sessionId -ManifestHash $trustedHash -SetupApproved` using the confirmed interactive console ID and the local manifest hash. The task runs once with limited privileges and a one-hour time limit. An existing task is left untouched.

## Dispatch and recovery

From the parent set $sessionId to the verified target ID. For a child use Mode child and add ChildPackage = $package to the parameters. Use a fresh GUID for each new exercise and retain it across recovery.

~~~powershell
$job = @{ Mode = 'remote'; Session = $sessionId; Run = [guid]::NewGuid() }
$job.Run
./scripts/invoke-worker.ps1 @job -Operation status
# Only when idle, approved and supervised
./scripts/invoke-worker.ps1 @job -Operation fixture -TestApproved -EvidenceDirectory $evidence
~~~

Set $evidence to a private review directory before dispatch. Use the same parameters with -Operation cancel or -Operation result to recover. A transport failure or pending result means the action may have happened. Inspect the original run before taking further action. Cancellation is cooperative and cannot preempt a stuck native call. Keep incomplete transfers separate. Verify the pixels and app state manually even when hashes match.

Stop the worker after the run. For remote tests verify the task action and ownership, stop and unregister only the newly created FlaUI-Fixture-<session> task, then remove the staged package after retaining required evidence. For child tests exit the fixture and worker and log off only the test child. Close the viewer, verify no child remains and restore the recorded setting with set-child-session.ps1 if changed. Remove the temporary package.

## Promotion criteria

The local focus harness in scripts/test-isolation.ps1 takes foreground during setup. Use -MachineClear only in an approved window and add -RequireTyping for the typing trial. Require the expected fresh test result for each phase. Exercise disconnect, lock, stale identity, cancellation, contention and lost replies. Record any foreground, keyboard focus, pointer, clipboard or typing disturbance. Stop on disturbance or unrelated pixels.

After synthetic validation, implement narrowly scoped product adapters in order of Power BI, TE3 and Camtasia. Use owned disposable fixtures and verify postconditions and fresh captures. Start with five report pages, a model inspection and a copied timeline. Require ten consecutive clean trials per workflow and location before enabling unattended operation there. Never fall back to local foreground. No product/location pair has passed this gate yet.
