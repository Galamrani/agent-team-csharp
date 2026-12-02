namespace AgentTeam.Configuration;

/// <summary>Where everything lives on disk. The only place that builds paths outside a worktree.</summary>
public sealed record TeamPaths(string TeamDirectory, string Repository, string WorktreeRoot)
{
    public static TeamPaths Create(string teamDirectory, string repository, TeamSettings settings)
    {
        var worktreeRoot = settings.WorktreeRoot.Length > 0
            ? settings.WorktreeRoot
            : Path.Combine(Path.GetDirectoryName(repository)!, Path.GetFileName(repository) + "-worktrees");
        return new TeamPaths(teamDirectory, repository, worktreeRoot);
    }

    public string BoardFile => Path.Combine(TeamDirectory, "tasks.json");
    public string ConfigFile => Path.Combine(TeamDirectory, "config.sh");
    public string GuidelinesFile => Path.Combine(TeamDirectory, "GUIDELINES.md");
    public string RoleFile(string role) => Path.Combine(TeamDirectory, "roles", role + ".md");
    public string RunDirectory(string slug) => Path.Combine(TeamDirectory, "runs", slug);

    /// <summary>The worktree of a task's integration branch (team/t1).</summary>
    public string TaskWorktree(string slug) => Path.Combine(WorktreeRoot, slug);

    /// <summary>The worktree of one subtask (team/t1-s1).</summary>
    public string SubtaskWorktree(string slug, string subtaskId) => Path.Combine(WorktreeRoot, $"{slug}-{subtaskId}");

    /// <summary>The team's working folder inside a worktree (assignments, notes, reports). Never committed.</summary>
    public static string WorktreeIo(string worktree) => Path.Combine(worktree, ".team", "io");

    /// <summary>The working folder of the main checkout (used by `team doctor`).</summary>
    public string RepositoryIo => WorktreeIo(Repository);
}
