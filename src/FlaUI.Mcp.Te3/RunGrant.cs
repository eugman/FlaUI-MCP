using FlaUI.Mcp.Core;

/// <summary>
/// The run command's grant. Starting <c>run</c> is the operator's approval for that batch of recipes; the user's own
/// keyboard or mouse input revokes it, as in the MCP server, and the recipe fails at its next input. Core's mutation
/// grant declares the host interactive (MutationGuard.HookRequired), so input on a path without the grant installed
/// is refused, and each run path that sends input checks that first (MutationGuard.CheckPermission), before it
/// journals anything. One thing does not ask the grant: closing (or, failing that, killing) the TE3 the run launched,
/// once it is verified as the run's own (RunSafety.CloseOwned), because that is how the run restores the user's
/// preferences after a revocation.
/// </summary>
internal static class RunGrant
{
    /// <summary>Keep one revocable interaction across every approved recipe and repetition.</summary>
    internal static async Task<int> ExecuteBatch(
        Te3Interaction grant,
        IReadOnlyList<Recipe> recipes,
        int repeat,
        bool continueOnFailure,
        Func<Recipe, Te3Interaction, Task<RunManifest>> execute
    )
    {
        using var interaction = Begin(grant, recipes.Select(r => r.Id));
        var failed = false;
        foreach (var recipe in recipes)
        {
            for (var n = 0; n < repeat; n++)
            {
                interaction.Require();
                var result = await execute(recipe, interaction);
                if (result.Passed)
                {
                    continue;
                }

                failed = true;
                if (!continueOnFailure || !RunOptions.SafeToContinue(result))
                {
                    return 1;
                }
            }
        }

        return failed ? 1 : 0;
    }

    /// <summary>Begins the grant for the recipes the operator named; disposes it if the observer cannot start.</summary>
    public static Te3Interaction Begin(Te3Interaction interaction, IEnumerable<string> recipes)
    {
        try
        {
            interaction.Begin("FlaUI.Mcp.Te3 run " + string.Join(", ", recipes), userApproved: true);
            return interaction;
        }
        catch
        {
            interaction.Dispose();
            throw;
        }
    }
}
