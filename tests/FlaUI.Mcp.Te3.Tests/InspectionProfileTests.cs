using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.Json;
using Xunit;

namespace FlaUI.Mcp.Te3.Tests;

public sealed class InspectionProfileTests
{
    [Fact]
    public async Task ProfileReadsTheHostJournal()
    {
        var root = Directory.CreateTempSubdirectory("inspection-");
        try
        {
            const long ticks = 638765432101234567L;
            const string id = "fla_20261229_123456_1234abcd";
            const string title = id + ".bim - Tabular Editor 3";
            var repo = Directory.GetParent(DirectInputJournalTests.Sources())!.Parent!.FullName;
            var directory = root.CreateSubdirectory(id).FullName;
            var fixture = Path.Combine(directory, id + ".bim");
            await File.WriteAllTextAsync(fixture, "{}");
            var manifest = new RunManifest
            {
                RunId = id,
                Output = directory,
                ProcessId = 42,
                ProcessStartedTicks = ticks,
                LaunchRequestedTicks = ticks - 1,
                Te3Path = @"C:\Program Files\Tabular Editor 3\TabularEditor3.exe",
                SettingsRestored = false,
                NeedsRecovery = true,
                SourceHashes =
                {
                    ["fixture.bim"] = Convert.ToHexString(SHA256.HashData(await File.ReadAllBytesAsync(fixture))),
                },
            };
            AtomicJournal.Write(Path.Combine(directory, "manifest.json"), manifest, RunConfig.Json);
            var start = new ProcessStartInfo("pwsh")
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                WorkingDirectory = directory,
                ArgumentList =
                {
                    "-NoProfile",
                    "-NonInteractive",
                    "-Command",
                    "& $env:PROFILE_SCRIPT -RunDirectory $PWD.Path -Title $env:PROFILE_TITLE -Window 888 | ConvertTo-Json -Compress",
                },
            };
            start.Environment["PROFILE_SCRIPT"] = Path.Combine(repo, "scripts", "Get-InspectionProfile.ps1");
            start.Environment["PROFILE_TITLE"] = title;
            using var child = Process.Start(start)!;
            var output = child.StandardOutput.ReadToEndAsync();
            var errors = child.StandardError.ReadToEndAsync();
            try
            {
                await child.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(30));
            }
            catch (TimeoutException)
            {
                if (!child.HasExited)
                {
                    child.Kill(entireProcessTree: true);
                }

                throw;
            }

            Assert.True(child.ExitCode == 0, await errors);
            using var result = JsonDocument.Parse(await output);
            var profile = result.RootElement;
            Assert.Equal(fixture, profile.GetProperty("Fixture").GetString());
            Assert.Equal(title, profile.GetProperty("Title").GetString());
            Assert.Equal(42, profile.GetProperty("ProcessId").GetInt32());
            Assert.Equal(888, profile.GetProperty("Window").GetInt64());
            Assert.Equal(ticks, profile.GetProperty("StartedTicks").GetInt64());
        }
        finally
        {
            root.Delete(true);
        }
    }
}
