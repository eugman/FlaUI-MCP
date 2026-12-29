---
name: te3-ui
description: Navigate Tabular Editor 3 through the FlaUI MCP tools and capture screenshots. Use for TE3 desktop UI tasks, not DAX or model authoring.
---

# Before any input

## When asked to work without interruption

Use `windows_list_windows` and verify the intended TE3 process and window. Use an explicit handle with `windows_find` or `windows_snapshot`. For a saved screenshot use `windows_screenshot` with the handle, `strictNative: true`, `includeMetadata: true` and `includeImage: true`. Skip menu and scene capture, pane changes, layout and navigation requiring input.

Skip steps that could activate a window, move the pointer, send input or read screen pixels. Continue independent safe steps without asking for a grant. Report completed, blocked and unverified items together. Check the PNG before claiming visual success. These limits override interactive instructions below for quiet runs.

## Interactive workflow


In the TE3 server, desktop input needs an active `te3_interaction_begin` grant. That covers `windows_click`, `windows_type`, `windows_fill`, `windows_send_keys`, `windows_paste`, `windows_mouse`, `windows_place_window`, `windows_set_window_state`, `windows_focus`, `windows_close`, `windows_launch`, `te3_navigate` and pane/document actions of `te3_layout`. Plain reads need no grant: `windows_list_windows`, `windows_find`, `windows_snapshot`, `windows_screenshot` without `parkPointer`, `windows_get_text`, `windows_get_clipboard`, `windows_wait`, `windows_operation_status`, `te3_model_state`, `te3_native_preflight`, `te3_env_check` and `te3_layout_read` (`list`, `plan-preset`, `show-pane`). `windows_screenshot` with `parkPointer: true` moves the pointer and needs the grant. Direct TE3-host `te3_layout snapshot`/`restore` are file-only and do not take the desktop grant. The unattended broker conservatively requires a runtime machine grant for every `te3_layout` call and every `windows_batch` call, even file-only or read-only steps; direct-host batches need the grant when a step sends input.

1. Describe the batch of input to the user and wait until they say the machine is clear.
2. Call `te3_interaction_begin` with that description and `userApproved: true`. `userApproved` is the caller's own statement. When a machine-grant broker approves the run, its approval stands for the user's, and the broker owns that decision.
3. Do the batch, then call `te3_interaction_end`.

Any keyboard or mouse input from the user ends the grant, and a refused call says so. Ask the user again before resuming. An active machine-grant broker approval covers subsequent described batches until revocation; check its state before input.

- Open a menu with one click, then confirm it with a plain screenshot or windows_find with includeOwned:true before clicking again; match entries by name only, since they may be Buttons.

- Use background:true only for the final saved capture, on the handle of the window that holds the requirements (dialogs have their own handle in windows_list_windows), saving it once with includeImage:true and checking that image before claiming success, except for an open menu, which background captures leave out: capture menus with a plain screenshot.

# TE3 map

The steps below were observed on TE3 3.26.3. The [UI map](../../UI-MAP.md) records later 3.27.0 and 3.27.1 observations, including changed menu entries and dialog behavior. Check the installed version and the relevant UI-map section, then confirm each target in the current UI before input. Read only the topic for your task, plus `capture` for screenshots.

| Topic | Use for |
|---|---|
| `preferences-auto-formatting` | Preferences > DAX Editor > Auto Formatting |
| `preferences-code-actions` | Preferences > DAX Editor > Code Actions |
| `objects` | Selecting or expanding a table, column or measure |
| `scripts` | Opening and running a C# script |
| `capture` | Saving and checking a screenshot |

- Get handles from `windows_list_windows`. Dialogs have their own handle. A handle (`w1`) is not a ref (`w1e5`).
- `rootOnly: true` searches only the root, never its descendants.
- A selected row doesn't prove its pane is showing. Check the pane's controls.
- After a timeout, observe again before any input. Never replay input blindly.

# Preferences: Auto Formatting

With a grant active (see "Before any input"):

1. Click `MenuItem "Tools"` in `MenuBar "Main menu"` with `physical: true`, then `Button "Preferences..."` with `physical: true`. Don't Invoke it: UIA blocks until the dialog closes. Get the Preferences handle from `windows_list_windows`; if it isn't listed yet, list again.
2. Fill `Edit automationId="searchPreferences"` with `Auto Formatting`. Click `TreeItem value="Auto Formatting"` in `automationId="treePreferences"` with `physical: true`.
3. Clear the search and check for `CheckBox "Auto format code as you type"` in `automationId="DAX Editor.Auto Formatting"`. In TE3 3.26.3, clearing search blanked the settings pane even while the category stayed selected. If the pane is blank, page down the tree until the row is visible, click it again with `physical: true`, and check the control again. Recheck this behavior on other builds.
4. Size the dialog to 1155 × 714 with `windows_place_window`.

Don't change settings. Don't click a pane's center to focus it; it can toggle a checkbox.

# Preferences: Code Actions

With a grant active (see "Before any input"):

1. Click `MenuItem "Tools"` in `MenuBar "Main menu"` with `physical: true`, then `Button "Preferences..."` with `physical: true`. Don't Invoke it: UIA blocks until the dialog closes. Get the Preferences handle from `windows_list_windows`; if it isn't listed yet, list again.
2. Fill `Edit automationId="searchPreferences"` with `Code Actions`. Click `TreeItem value="Code Actions"` in `automationId="treePreferences"` with `physical: true`, not the Pane with the same label.
3. Clear the search and check for `CheckBox "Show code actions"` in `automationId="DAX Editor.Code Actions"`. In TE3 3.26.3, clearing search blanked the settings pane even while the category stayed selected. If the pane is blank, page down the tree until the row is visible, click it again with `physical: true`, and check the control again. Recheck this behavior on other builds.

Don't change settings.

# Select a model object

With a grant active (see "Before any input"):

1. Click `TabItem "TOM Explorer"`. In `automationId="TabularExplorerView"`, clear `searchControl1` if it has text.
2. In `automationId="treeList"`, rows expose names as Value, usually on DataItem. Find the row with `windows_find` by value. If it isn't there, expand its table or display folder (such as `Smoke tests`) by sending Right to that row, then find again.
3. Click the row with `physical: true`. Don't Invoke rows; it starts inline editing.
4. In `automationId="PropertyGridView"`, check the DataItems `Name`, `Object Type` and `DAX identifier`. The DAX identifier must name the table, e.g. `'Comparison'[Amount]`: a name alone can't tell Sales[Amount] from Comparison[Amount].

Don't edit Properties.

# Open and run a C# script

With a grant active (see "Before any input"):

1. Click `TabItem "Expression Editor"` and send `Ctrl+O`. Get the `Window "Open File"` handle from `windows_list_windows`.
2. Fill `Edit automationId="1148"` with the absolute `.csx` path (a ComboBox shares that ID). Send `Enter` to it with `verifyFocus: true`. Don't use the address bar or `Ctrl+L`; that opened Windows' app chooser.
3. Check the source in `automationId="cSharpEditor1"`. Run only when the task allows it: click `Button "Run script"` with `physical: true`.
4. Output is `automationId="ScriptOutputForm"`: text in `Edit automationId="dataTextBox"`, close with `Button automationId="btnClose"`.

Don't change file associations or dismiss other apps' dialogs.

# Capture and check

1. Save the dialog or main window once by handle with `background: true`, an absolute `savePath` and `includeImage: true`. Plain capture can omit the title bar.
2. Look at the returned image. A successful tool result doesn't mean the screenshot is complete.
3. Check the task's required content is visible and unclipped. For Auto Formatting: title and OK/Cancel readable, Auto Formatting selected, search empty, and every control visible including `Use default formatting settings`.
4. If clipped, resize the window, capture to a new path, and look again. Don't change settings or display scaling to fix framing.

- Use te3_navigate for its destinations instead of the manual steps above, including `object` with table, objectName and objectType. It needs the grant too.
