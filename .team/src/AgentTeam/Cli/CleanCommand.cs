using AgentTeam.Agents;
using AgentTeam.Board;
using AgentTeam.Common;
using AgentTeam.Infrastructure;
using AgentTeam.Logging;

namespace AgentTeam.Cli;

/// <summary>
/// `team clean ID [--reset]`: closes the task's herdr workspace and removes its worktrees and subtask
/// branches. Keeps the task branch and the reports, unless --reset, which also puts the task back to todo.
/// </summary>
public sealed class CleanCommand(TeamServices services) : ICommand
{
    public string Name => "clean";

    public async Task<int> ExecuteAsync(IReadOnlyList<string> arguments, CancellationToken ct)
    {
        if (arguments.Count < 1) throw new TeamException("usage: team clean ID [--reset]");
        var taskId = arguments[0];
        var reset = arguments.Count > 1 && arguments[1] == "--reset";
        var slug = Text.Slug(taskId);
        var runDirectory = services.Paths.RunDirectory(slug);
        var (git, repository) = (services.Git, services.Paths.Repository);

        var panes = Path.Combine(runDirectory, "panes");
        await HerdrWorkspace.CloseAllAsync(new HerdrClient(services.Runner, new RunLog()), panes, ct);
        if (Directory.Exists(panes)) Directory.Delete(panes, recursive: true);

        foreach (var worktree in WorktreesOf(slug))
            if (await git.RemoveWorktreeAsync(repository, worktree, ct)) Console.WriteLine($"removed worktree {worktree}");
        await git.PruneWorktreesAsync(repository, ct);
        foreach (var branch in await git.BranchesAsync(repository, $"team/{slug}-*", ct))
            await git.DeleteBranchAsync(repository, branch, ct);

        if (!reset)
        {
            Console.WriteLine($"kept branch team/{slug} and reports in {runDirectory}/reports/");
            return ExitCodes.Success;
        }
        await git.DeleteBranchAsync(repository, $"team/{slug}", ct);
        if (Directory.Exists(runDirectory)) Directory.Delete(runDirectory, recursive: true);
        services.Board.UpdateTask(taskId, t =>
        {
            t.Status = TaskState.Todo;
            t.Subtasks = [];
            t.Branch = null;
            t.Pr = null;
        });
        Console.WriteLine($"{taskId} reset to todo");
        return ExitCodes.Success;
    }

    IEnumerable<string> WorktreesOf(string slug)
    {
        var root = services.Paths.WorktreeRoot;
        var main = services.Paths.TaskWorktree(slug);
        if (Directory.Exists(main)) yield return main;
        if (!Directory.Exists(root)) yield break;
        foreach (var subtask in Directory.GetDirectories(root, slug + "-*")) yield return subtask;
    }
}
