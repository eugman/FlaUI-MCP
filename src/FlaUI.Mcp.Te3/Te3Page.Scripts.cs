using System.Diagnostics;
using System.Text.Json;
using FlaUI.Core.AutomationElements;
using FlaUI.Core.Definitions;
using FlaUI.Mcp.Core;

public sealed partial class Te3Page
{
    public async Task OpenCSharpScriptFile(string file, string script)
    {
        // Leave transient property editors before invoking an application command.
        await WaitForMainWindowReady();
        await Click(ExpressionTabTarget());
        await Keys("Ctrl+O");
        await Expect(OpenFileDialogTarget());
        await Fill(OpenFileNameTarget(), file);
        await Keys("Enter", OpenFileNameTarget());
        await Absent(OpenFileDialogTarget());
        await Expect(CsharpTextTarget(), script);
    }

    public async Task CloseCSharpDocument()
    {
        await Keys("Ctrl+W", CsharpInputTarget());
        await Absent(CsharpTextTarget());
    }

    public async Task CloseOptionalDocument(string title)
    {
        var target = DocumentTabTarget(title);
        reportStep?.Invoke($"Check optional document: {title}");
        var present = await Task.Run(() =>
                query.IsPresent(handle, target.Selector, budget: new SearchBudget(3000, TimeSpan.FromSeconds(2)))
            )
            .WaitAsync(TimeSpan.FromSeconds(5));
        if (!present)
        {
            return;
        }

        await Click(target);
        await Keys("Ctrl+W");
        await Absent(target);
    }

    public async Task AssertTwoOutputRows()
    {
        await Expect(ScriptOutputTarget());
        await Count(ScriptOutputRowsTarget(), 2);
    }

    public async Task AssertOutputCell(string row, string value)
    {
        await Expect(ScriptOutputCellTarget(row), value);
    }

    public async Task AssertNoOutputObjectName(string property)
    {
        await Absent(ScriptOutputPropertyTarget(property));
    }

    public async Task AssertOutputProperty(string property, string value)
    {
        await Expect(ScriptOutputPropertyTarget(property), value);
    }

    public async Task AssertScalarOutput(string value)
    {
        await Expect(ScriptOutputTarget());
        await Expect(ScriptOutputTextTarget(), value);
    }

    public async Task CloseScriptOutput()
    {
        await Click(ScriptOutputCloseTarget());
    }

    public async Task AssertOutputClosed()
    {
        // Closing a modal and returning control to its owner are separate transitions.
        // Require the owner to be enabled before querying the disappearing dialog.
        await WaitForMainWindowReady();
        await Absent(ScriptOutputTarget());
    }

    private async Task WaitForMainWindowReady()
    {
        reportStep?.Invoke("Wait for main window to be enabled after modal transition");
        var owner = host.Sessions.GetInputTarget(handle);
        await WaitForAbsence(() =>
        {
            owner.EnsureAlive();
            return !Win32Desktop.IsWindowEnabled(owner.Hwnd);
        });
    }

    public async Task UndoModelChange()
    {
        await Keys("CTRL+Z", TomExplorerTarget());
        // What the undo restored is the recipe's next assertion; the key itself has no read-back.
        Unverified("Undo model change (Ctrl+Z)");
    }

    public async Task ShowPreviewDescription(string measure, string before, string after)
    {
        await Click(PreviewSalesRowTarget());
        await Keys("Right", PreviewTreeTarget());
        await Keys("Right", PreviewTreeTarget());
        await Expect(PreviewMeasuresRowTarget());
        await Click(PreviewMeasuresRowTarget());
        await Keys("Right", PreviewTreeTarget());
        await Keys("Right", PreviewTreeTarget());
        await Expect(PreviewMeasureRowTarget(measure));
        await Click(PreviewMeasureRowTarget(measure));
        await Keys("Right", PreviewTreeTarget());
        await Keys("Right", PreviewTreeTarget());
        await Expect(PreviewDescriptionRowTarget(before, after), null);
    }

    public async Task SelectDocument(string tab)
    {
        await Click(DocumentTabTarget(tab));
    }

    public async Task RefreshBpa()
    {
        await Click(BpaRefreshTarget());
    }

    public async Task ShowBpaBottom()
    {
        await Keys("Ctrl+End", BpaTreeTarget());
        // The tree's scroll position is not read; the rule assertion that follows is the read-back.
        Unverified("Show BPA bottom (Ctrl+End)");
    }

    public async Task AssertBpaViolation(string rule)
    {
        await Expect(BpaRuleTarget(rule));
    }

    public async Task AssertBpaClear(string rule)
    {
        await Absent(BpaRuleTarget(rule));
    }

    public async Task CollapseObjectTree()
    {
        await Click(CollapseTomTarget(), false);
    }

    public Task OpenTom() =>
        TomPaneOpen.Ensure(
            () => TargetVisible(TomTreeTarget()),
            FindTomTab,
            title => Click(TomTabTarget(title)),
            async () =>
            {
                reportStep?.Invoke("Reopen TOM Explorer from View menu");
                await LayoutSteps.Reopen(
                    host,
                    handle,
                    host.Sessions.GetWindow(handle)
                        ?? throw new InvalidOperationException("TE3 window not readable for TOM Explorer reopen."),
                    Inputs,
                    "TOM Explorer"
                );
            }
        );

    // The Show changes filter retitles the inactive tab as "TOM Explorer (Changed)" (3.27.1).
    // Try both exact UIA names before treating the pane as closed and opening View.
    private Task<string?> FindTomTab() => TomPaneOpen.FindTab(title => TargetExists(TomTabTarget(title)));

    private async Task<bool> TargetVisible(Target target) =>
        await TargetExists(target) && await IsOnScreen(target) == true;

    private async Task<bool> TargetExists(Target target)
    {
        try
        {
            return await Task.Run(() =>
                    query.IsPresent(
                        handle,
                        target.Selector,
                        target.Within,
                        target.IncludeOwned,
                        new SearchBudget(3000, TimeSpan.FromSeconds(2))
                    )
                )
                .WaitAsync(TimeSpan.FromSeconds(5));
        }
        catch (ElementNotFoundException)
        {
            // IsPresent throws when the target's container is missing; then the target is missing too.
            return false;
        }
    }

    public async Task SetProperty(string property, string value)
    {
        await Click(PropertyTarget(property));
        await Fill(PropertyInputTarget(), value);
        await Keys("Enter", PropertyInputTarget());
        await Expect(PropertyTarget(property), value);
    }

    public async Task PreviewCSharpScript()
    {
        await Click(RunPreviewTarget());
        await Expect(ScriptPreviewTarget());
    }

    public async Task AcceptScriptPreview()
    {
        await Click(PreviewAcceptTarget());
        await Absent(ScriptPreviewTarget());
    }

    public async Task CancelScriptPreview()
    {
        await Click(PreviewRevertTarget());
        await Absent(ScriptPreviewTarget());
    }

    public async Task RunCSharpScript()
    {
        await Click(RunScriptTarget());
        // The script's effect is the recipe's next assertion; the click itself has no read-back.
        Unverified("Run C# script");
    }

    public async Task OpenBpa()
    {
        await Click(BpaTabTarget());
        await RequireSelectedTab(BpaTabTarget());
    }

    public async Task AssertProperty(string property, string value)
    {
        await Expect(PropertyTarget(property), value);
    }

    public async Task ResetSearch()
    {
        await Fill(SearchTarget(), "");
    }

    public async Task SelectObject(string objectName)
    {
        await Click(ObjectTarget(objectName));
    }

    public async Task SelectTable(string table)
    {
        await SelectObjectPath(table, table, "Table");
    }

    public async Task ExpandSelected()
    {
        await Keys("Right", TomExplorerTarget());
        // Whether the row opened is not read here; the next step's object read is the read-back.
        Unverified("Expand selected row (Right)");
    }

    public async Task SetExpression(string expression)
    {
        await Click(ExpressionTabTarget());
        // Scintilla: UIA may report focus on a child of the daxscilla control, so focus on it or inside it counts.
        await Fill(ExpressionInputTarget(), expression);
        await Expect(ExpressionTarget(), expression);
        await Keys("F5");
        // The evaluation's effect is the recipe's next assertion (errors, no errors); F5 itself has no read-back.
        Unverified("Evaluate expression (F5)");
    }

    public async Task AssertMissingMeasureError()
    {
        await Expect(MissingMeasureDiagnosticTarget());
    }

    public async Task AssertNoErrors()
    {
        await Absent(ErrorsTarget());
    }

    public async Task Save()
    {
        await Keys("Ctrl+S");
        Unverified("Save (Ctrl+S)");
    }

    public async Task NewQuery()
    {
        await Click(NewQueryTarget());
        // Several query editors can be open, so the new one cannot be told apart by its locator.
        Unverified("New DAX query");
    }

    public async Task RunQuery(string query)
    {
        // Scintilla, as for the expression editor.
        await Fill(QueryInputTarget(), query);
        await Expect(QueryTextTarget(), query);
        await Keys("F5", QueryInputTarget());
        // The result is the recipe's next assertion (AssertQueryResult); F5 itself has no read-back.
        Unverified("Run query (F5)");
    }

    public async Task AssertQueryResult(string result)
    {
        await Expect(QueryResultTarget(), result);
    }
}
