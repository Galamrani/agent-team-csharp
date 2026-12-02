using AgentTeam.Board;
using AgentTeam.Common;
using AgentTeam.Configuration;
using AgentTeam.Infrastructure;

namespace AgentTeam;

/// <summary>
/// The composition root: the shared objects every command uses, created once per `team` invocation.
/// Built by hand (no DI container), so there are no NuGet packages to restore.
/// </summary>
public sealed record TeamServices(
    TeamPaths Paths,
    TeamSettings Settings,
    BoardStore Board,
    IProcessRunner Runner,
    GitClient Git,
    GitHubClient GitHub)
{
    /// <summary>Files the team writes in every worktree that must never be committed.</summary>
    public static readonly string[] ExcludedFromGit = [".team/io/", ".team/runs/"];

    public static async Task<TeamServices> CreateAsync(string teamDirectory, CancellationToken ct)
    {
        var runner = new ProcessRunner();
        var git = new GitClient(runner);
        var repository = await git.TopLevelAsync(teamDirectory, ct);
        if (repository.Length == 0) throw new TeamException($"{teamDirectory} is not inside a git repository");

        var settings = await ConfigShLoader.LoadAsync(Path.Combine(teamDirectory, "config.sh"), runner, ct);
        var paths = TeamPaths.Create(teamDirectory, repository, settings);
        return new TeamServices(paths, settings, new BoardStore(paths.BoardFile), runner, git, new GitHubClient(runner));
    }
}
