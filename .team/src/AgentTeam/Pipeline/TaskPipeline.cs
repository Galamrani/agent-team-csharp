using AgentTeam.Board;
using AgentTeam.Common;

namespace AgentTeam.Pipeline;

/// <summary>
/// The whole pipeline for one task:
/// plan → (you approve) → dev ⇄ QA in waves → merge → review → push and PR.
/// Every stage records its progress, so running the same task again resumes where it stopped.
/// </summary>
public sealed class TaskPipeline(PipelineServices p) : IDisposable
{
    TaskRun Run => p.Run;

    public static async Task<TaskPipeline> CreateAsync(TeamServices team, string taskId, CancellationToken ct)
    {
        var run = await TaskRun.StartAsync(team, taskId, ct);
        return new TaskPipeline(PipelineServices.Create(team, run));
    }

    public void Dispose() => p.Dispose();

    public async Task<int> ExecuteAsync(bool approved, CancellationToken ct)
    {
        var task = p.Board.Get(Run.TaskId);
        if (task.Status == TaskState.PrOpen)
        {
            Console.WriteLine($"{Run.TaskId} already has a PR: {task.Pr}   (start over with: team clean {Run.TaskId} --reset)");
            return ExitCodes.Success;
        }
        if (task.Status == TaskState.Approved && await CanRetryPublishAsync(ct))
        {
            Run.Log.Info($"{Run.TaskId} is already approved — retrying the push and PR only");
            return await FinishAsync(ct);
        }

        Run.Log.Info($"=== {Run.TaskId}: {Run.Title}  (base {Run.BaseBranch} → branch {Run.IntegrationBranch}) ===");
        if (!await p.Worktrees.EnsureAsync(Run.IntegrationWorktree, Run.IntegrationBranch, Run.BaseBranch, ct)) return Blocked();
        p.Board.UpdateTask(Run.TaskId, t => t.Branch = Run.IntegrationBranch);
        await File.WriteAllTextAsync(IoFiles.In(Run.IntegrationWorktree, IoFiles.Task), task.ToMarkdown(), ct);

        // 1 ── plan
        var plan = await new PlanningStage(p).RunAsync(ct);
        if (plan is null) return Blocked();
        if (!ConfirmPlan(approved))
        {
            Run.Log.Info($"stopped for plan review. Edit {Run.PlanFile} if you like, then: team run {Run.TaskId} --yes");
            p.Board.SetStatus(Run.TaskId, TaskState.Planned);
            return ExitCodes.Success;
        }

        // 2 ── dev ⇄ QA in waves
        p.Board.SetStatus(Run.TaskId, TaskState.InProgress);
        if (!await new SubtaskScheduler(p).RunAsync(plan, ct)) return Blocked();

        // 3 ── review
        p.Board.SetStatus(Run.TaskId, TaskState.Review);
        if (!await new ReviewStage(p).RunAsync(ct)) return Blocked();
        Run.Log.Info("reviewer APPROVED");

        // 4 ── push and PR
        return await FinishAsync(ct);
    }

    /// <summary>Asks you to approve the plan once (APPROVE_PLAN=1), unless --yes was given.</summary>
    bool ConfirmPlan(bool approved)
    {
        var flag = Run.StateFile("plan-approved");
        if (p.Settings.ApprovePlan && !approved && !File.Exists(flag))
        {
            if (Console.IsInputRedirected) return false;   // nobody to ask: stop and let you review
            Console.Write("Start the developers on this plan? [y/N] ");
            if (Console.ReadLine()?.Trim() is not ("y" or "Y" or "yes")) return false;
        }
        File.WriteAllText(flag, "");
        return true;
    }

    async Task<bool> CanRetryPublishAsync(CancellationToken ct) =>
        Text.IsNonEmptyFile(Path.Combine(Run.ReportsDirectory, IoFiles.PullRequestText))
        && await p.Git.BranchExistsAsync(p.Team.Paths.Repository, Run.IntegrationBranch, ct);

    async Task<int> FinishAsync(CancellationToken ct)
    {
        var result = await new PullRequestPublisher(p).PublishAsync(ct);
        if (result.Status == PublishStatus.Opened)
        {
            p.Board.UpdateTask(Run.TaskId, t => { t.Pr = result.Url; t.Status = TaskState.PrOpen; });
            Run.Log.Info($"PR opened: {result.Url}");
        }
        else
        {
            p.Board.SetStatus(Run.TaskId, TaskState.Approved);
            if (result.Status == PublishStatus.Failed)
                Run.Log.Info($"fix the problem, then run: team run {Run.TaskId}   (only the push and PR are retried)");
        }
        Run.Log.Info($"=== {Run.TaskId} finished. Reports: {Run.ReportsDirectory}/   Clean up with: team clean {Run.TaskId} ===");
        return result.Status == PublishStatus.Failed ? ExitCodes.Failure : ExitCodes.Success;
    }

    int Blocked()
    {
        p.Board.SetStatus(Run.TaskId, TaskState.Blocked);
        return ExitCodes.Failure;
    }
}
