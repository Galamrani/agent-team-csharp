using AgentTeam.Common;
using AgentTeam.Logging;

namespace AgentTeam.Pipeline;

/// <summary>
/// One run of one task: its identity, branches, folders and log. The run folder
/// (.team/runs/&lt;task&gt;) holds the plan, run.log, reports and the state that lets a run resume.
/// </summary>
public sealed class TaskRun
{
    public required string TaskId { get; init; }
    public required string Title { get; init; }
    public required string Slug { get; init; }
    public required string BaseBranch { get; init; }
    public required string RunDirectory { get; init; }
    public required string IntegrationWorktree { get; init; }
    public required ILog Log { get; init; }

    public string IntegrationBranch => $"team/{Slug}";
    public string SubtaskBranch(string subtaskId) => $"team/{Slug}-{subtaskId}";

    public string PlanFile => Path.Combine(RunDirectory, "plan.json");
    public string ReportsDirectory => Path.Combine(RunDirectory, "reports");
    public string LogsDirectory => Path.Combine(RunDirectory, "logs");
    public string PanesDirectory => Path.Combine(RunDirectory, "panes");
    public string StateFile(string name) => Path.Combine(RunDirectory, "state", name);

    /// <summary>The log, tagged with a subtask or fix ("t1/s1").</summary>
    public ILog LogFor(string scope) => Log.WithTag($"{Slug}/{scope}");

    /// <summary>Keeps a copy of an agent's note or report in the run folder.</summary>
    public void SaveReport(string file)
    {
        if (File.Exists(file)) File.Copy(file, Path.Combine(ReportsDirectory, Path.GetFileName(file)), overwrite: true);
    }

    /// <summary>Prepares the run folder and works out the base branch (remembered, so a resumed run keeps it).</summary>
    public static async Task<TaskRun> StartAsync(TeamServices services, string taskId, CancellationToken ct)
    {
        var task = services.Board.Get(taskId);
        var slug = Text.Slug(taskId);
        if (slug.Length == 0) throw new TeamException($"task id '{taskId}' has no letters or digits");

        var runDirectory = services.Paths.RunDirectory(slug);
        foreach (var folder in new[] { "panes", "logs", "reports", "state" })
            Directory.CreateDirectory(Path.Combine(runDirectory, folder));

        var baseFile = Path.Combine(runDirectory, "state", "base");
        var baseBranch = services.Settings.BaseBranch.Length > 0 ? services.Settings.BaseBranch
            : File.Exists(baseFile) ? (await File.ReadAllTextAsync(baseFile, ct)).Trim()
            : await services.Git.CurrentBranchAsync(services.Paths.Repository, ct);
        if (baseBranch == "HEAD")
            throw new TeamException("the repository is on a detached HEAD; set BASE_BRANCH in .team/config.sh");
        await File.WriteAllTextAsync(baseFile, baseBranch + "\n", ct);

        return new TaskRun
        {
            TaskId = taskId,
            Title = task.Title,
            Slug = slug,
            BaseBranch = baseBranch,
            RunDirectory = runDirectory,
            IntegrationWorktree = services.Paths.TaskWorktree(slug),
            Log = new RunLog(Path.Combine(runDirectory, "run.log")).WithTag(slug),
        };
    }
}
