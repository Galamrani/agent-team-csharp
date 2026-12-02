using AgentTeam.Configuration;
using AgentTeam.Infrastructure;
using AgentTeam.Logging;

namespace AgentTeam.Pipeline;

/// <summary>Creates the git worktrees agents work in, and cleans up after read-only roles.</summary>
public sealed class Worktrees(TeamServices team, TaskRun run)
{
    /// <summary>
    /// Makes sure <paramref name="path"/> is a worktree on <paramref name="branch"/> (created from
    /// <paramref name="startPoint"/> if new), set up with SETUP_CMD, with a fresh copy of the guidelines.
    /// </summary>
    public async Task<bool> EnsureAsync(string path, string branch, string startPoint, CancellationToken ct)
    {
        if (!Directory.Exists(path))
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            var add = await team.Git.AddWorktreeAsync(team.Paths.Repository, path, branch, startPoint, ct);
            run.Log.Raw(add.StandardError);
            if (!add.Succeeded)
            {
                run.Log.Info($"!! git worktree add failed for {branch}");
                return false;
            }
            if (!await SetUpAsync(path, ct)) return false;
        }
        Directory.CreateDirectory(IoFiles.In(path, IoFiles.Scratch));
        await WriteGuidelinesAsync(path, ct);
        return true;
    }

    /// <summary>Read-only roles (and the test command) may not leave changes behind: anything they touched is reset.</summary>
    public async Task DiscardChangesAsync(string path, string who, ILog log, CancellationToken ct)
    {
        if ((await team.Git.ChangedPathsAsync(path, ct)).Count == 0) return;
        log.Info($"{who} left changes in the worktree — discarded");
        await team.Git.DiscardChangesAsync(path, ct);
    }

    async Task<bool> SetUpAsync(string path, CancellationToken ct)
    {
        var command = team.Settings.SetupCommand;
        if (command.Length == 0) return true;
        var output = Path.Combine(run.LogsDirectory, $"setup-{Path.GetFileName(path)}.log");
        run.Log.Info($"setup in {Path.GetFileName(path)}: {command}");
        if (await ShellScript.RunAsync(team.Runner, command, path, output, ct)) return true;
        run.Log.Info($"!! setup failed, see {output}");
        return false;
    }

    /// <summary>Every agent reads .team/io/GUIDELINES.md: the team's rules plus pointers to the repo's own rule files.</summary>
    async Task WriteGuidelinesAsync(string path, CancellationToken ct)
    {
        var text = File.Exists(team.Paths.GuidelinesFile) ? await File.ReadAllTextAsync(team.Paths.GuidelinesFile, ct) : "";
        foreach (var file in team.Settings.ExtraGuidelines.Where(f => File.Exists(Path.Combine(path, f))))
            text += $"\nAlso read and follow: {file} (in this repository)\n";
        await File.WriteAllTextAsync(IoFiles.In(path, IoFiles.Guidelines), text, ct);
    }
}

/// <summary>The orchestrator's own test run (TEST_CMD). It never trusts an agent's word that tests pass.</summary>
public sealed class TestGate(TeamSettings settings, IProcessRunner runner)
{
    public bool IsConfigured => settings.TestCommand.Length > 0;

    /// <summary>True when the tests pass, or when no TEST_CMD is set. Output goes to <paramref name="outputFile"/>.</summary>
    public Task<bool> PassesAsync(string worktree, string outputFile, CancellationToken ct) =>
        IsConfigured ? ShellScript.RunAsync(runner, settings.TestCommand, worktree, outputFile, ct) : Task.FromResult(true);
}
