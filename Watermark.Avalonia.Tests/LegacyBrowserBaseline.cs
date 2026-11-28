using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.Json;
using Xunit;

namespace Watermark.Avalonia.Tests;

internal static class LegacyBrowserBaseline
{
    private const string SourceCommit = "34ac743c66845ca86897166227f26902a18698d6";

    internal static void AssertSourceHashes(JsonDocument baseline)
    {
        var repository = new DirectoryInfo(AppContext.BaseDirectory);
        while (repository is not null && !File.Exists(Path.Combine(repository.FullName, "Watermark.Avalonia.slnx")))
            repository = repository.Parent;
        Assert.NotNull(repository);

        foreach (var source in baseline.RootElement.GetProperty("sourceSha256").EnumerateObject())
        {
            var command = new ProcessStartInfo("git")
            {
                WorkingDirectory = repository.FullName,
                UseShellExecute = false,
                RedirectStandardOutput = true
            };
            // The browser baselines were captured from a Windows checkout.
            foreach (var argument in new[] { "-c", "core.autocrlf=true", "cat-file", "--filters", $"{SourceCommit}:{source.Name}" })
                command.ArgumentList.Add(argument);

            using var git = Process.Start(command)!;
            var hash = SHA256.HashData(git.StandardOutput.BaseStream);
            git.WaitForExit();
            Assert.True(git.ExitCode == 0, $"Unable to read {source.Name} from {SourceCommit}. Fetch the repository history.");
            Assert.Equal(source.Value.GetString(), Convert.ToHexStringLower(hash));
        }
    }
}
