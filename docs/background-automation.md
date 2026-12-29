# Background automation audit

## What can run while someone uses the computer?

| Host | Quiet operation on an already identified target | Leave blocked |
| --- | --- | --- |
| Core | Start an inspection-only worker as described in the [README](../README.md). Inspect an explicit window and save native evidence. | Input, foreground fallback, window management and launch |
| Power BI | Use pbi_windows and pbi_capture with desktop-window in an owned session. Review the PNG, hash and captureMetadata. | Page navigation, bridge rendering, reload and actions that require a grant |
| Tabular Editor | Inspect a verified window and request strict native capture. Failed runs retain available evidence even after revocation. | Pane navigation, placement, scene composition and menu capture |
| Camtasia | Use cam_capture with native-window in an owned session. It skips playhead inspection. | Screen-based canvas reads, launch and timeline interaction |

The standalone quiet switch is process-local. Product servers continue to apply their own ownership, grant and recovery rules. A blocked step must not trigger a request for control during quiet work. Continue independent steps and give one summary listing completed, blocked and unverified items. Do not replay a pending operation.

A strict handle capture checks the registered process start, PID and HWND before and after PrintWindow and rejects blank or low-detail samples. Sampling cannot establish that a frame is current. Always compare it with the expected application state. A native image may omit separate popups. Desktop membership is an observation at capture time and may be unknown. Task View discovery is experimental and standalone only.

## Architectural decisions

The [decoherence essay](https://maevyn.codes/decoherence) highlights the cost of maintaining multiple interpretations of the same operation. The concrete example here was the difference between requesting background capture and forbidding fallback after a grant ended. All three hosts now share ScreenshotTool.QuietWindow for saved whole-window evidence. The Core registry enforces its inspection policy at dispatch as well as discovery. App-specific ownership, journals, approvals and recovery stay in the product hosts. Their semantics differ, especially for adopted reports, recorder processes and disposable editor runs.

Preserve the shared file manifest and merge Core first. The default Power BI scoped snapshot limits remain product-specific. Core maxDepth applies to windows_snapshot and ordinary windows_batch snapshot rows.

## Test audit

The offline scan covered tracked C# test sources in Core and the three product unit suites, excluding generated output and duplicated Core suites. Literal assertions of true, false and simple same-variable equality yielded no hits. Searches for common Moq and NSubstitute constructions also yielded no hits. This cannot rule out handwritten doubles that reproduce the implementation or assertions that pass on empty input.

| Suite | Positive control or behavior exercised | Deliberate defect caught in an isolated copy |
| --- | --- | --- |
| Core | Registry refuses pointer parking and accepts a later independent strict capture through a recording tool | Remove the quiet pointer check |
| Power BI | Assert expected public tools and scoped snapshot membership | Remove snapshot from the scoped registry |
| TE3 | Retain evidence after tree inspection fails, assert companion membership and parse JSON notifications | Discard failure capture metadata |
| Camtasia | Run actual setup, expansion and menu wait logic against recorded reads and clicks | Bypass the unreadable-toggle check |

The tests exercise production dispatch and workflow functions. A recording dependency demonstrates call order and refusal, not real Windows behavior. Public schema fixtures and source-level safety boundaries still provide independent contract checks. A follow-up scan for C# filename literals and RepositorySource.Host identified 5 Core, 2 Power BI, 6 TE3 and 9 Camtasia files for review. These counts are candidates, not confirmed failures. Later changes replaced source assertions in the Camtasia tool panel, recorder, fill and TE3 run grant tests. The original candidate counts predate these changes. This was a targeted audit, not a full mutation campaign.

## Live validation still required

Run only in an explicitly approved desktop test window. Start with a synthetic Power BI report, then an expendable TE3 model, then a copied Camtasia project. Use a changing marker inside each target. Cover, minimize and move the window across Task View desktops. Exercise a blocked provider and a closed target. Record foreground HWND, keyboard focus, cursor, clipboard sequence and desktop before and during each attempt. Require correct fresh pixels or a refusal. Check that the automation never activates, restores, types, clicks, or captures unrelated foreground pixels. Do not promote an action based on one successful capture.

Run `pwsh scripts/test-child-session.ps1` for a read-only Windows capability check. The [Windows child-session API](https://learn.microsoft.com/en-us/windows/win32/termserv/child-sessions) requires system enablement and a local RDP ActiveX connection. Registration alone does not prove usability. With separate approval, test a worker and synthetic app inside the child session, verify independent foreground input, isolate clipboard and settings, then measure rendering under disconnect and reconnect. Do not authorize product actions in the parent as a fallback. See [Microsoft picture-in-picture](https://learn.microsoft.com/en-us/power-automate/desktop-flows/run-desktop-flows-pip) and [FanaticalTest's deployment experience](https://fanaticaltest.com/articles/flaui-mcp-episode-1-taking-it-remote/).

See the [isolated worker runbook](isolated-worker.md) for packaging, permission boundaries, acceptance tests and rollback.
