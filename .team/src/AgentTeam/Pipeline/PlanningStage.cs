using AgentTeam.Agents;
using AgentTeam.Board;
using AgentTeam.Planning;

namespace AgentTeam.Pipeline;

/// <summary>Stage 1: the planner splits the task into subtasks. A valid plan from an earlier run is reused.</summary>
public sealed class PlanningStage(PipelineServices p)
{
    /// <summary>Returns the plan, or null when the task cannot go on (planner failed, or it needs your answers).</summary>
    public async Task<Plan?> RunAsync(CancellationToken ct)
    {
        var run = p.Run;
        if (!PlanReader.Read(run.PlanFile, p.Settings.MaxSubtasks).IsValid && !await AskPlannerAsync(ct)) return null;

        File.Copy(run.PlanFile, IoFiles.In(run.IntegrationWorktree, IoFiles.Plan), overwrite: true);
        var plan = PlanReader.Load(run.PlanFile);
        if (plan.Question is { } question)
        {
            await p.Notifier.NotifyAsync(run.Log, $"the planner needs answers before it can plan {run.TaskId}: {question.Description}", ct);
            File.Move(run.PlanFile, Path.Combine(run.RunDirectory, "plan.blocked.json"), overwrite: true);
            return null;
        }

        PutOnBoard(plan);
        run.Log.Info($"plan: {plan.Summary}");
        foreach (var subtask in plan.Subtasks)
        {
            Console.WriteLine(subtask.Outline());
            run.Log.Raw(subtask.Outline());
        }
        return plan;
    }

    async Task<bool> AskPlannerAsync(CancellationToken ct)
    {
        var run = p.Run;
        p.Board.SetStatus(run.TaskId, TaskState.Planning);
        var planner = AgentNames.Planner(run.Slug);
        if (!await p.Agents.EnsureRunningAsync(run.Log, planner, p.Settings.Planner, run.IntegrationWorktree, ct)) return false;

        var output = IoFiles.In(run.IntegrationWorktree, IoFiles.Plan);
        File.Delete(output);
        p.Assignments.Write(AgentRole.Planner, run.IntegrationWorktree, IoFiles.PlanAssignment,
        [
            $"The task to plan: {IoFiles.Relative(IoFiles.Task)}",
            $"At most {p.Settings.MaxSubtasks} subtasks. Up to {p.Settings.MaxParallel} developers work in parallel.",
            $"Write the plan to: {IoFiles.Relative(IoFiles.Plan)}",
        ]);

        run.Log.Info($"planning → {planner}");
        TurnCheck planIsValid = _ => Task.FromResult(PlanReader.Read(output, p.Settings.MaxSubtasks).Problem);
        if (!await p.Agents.RunTurnAsync(run.Log, planner, IoFiles.Relative(IoFiles.PlanAssignment), planIsValid, ct)) return false;

        File.Copy(output, run.PlanFile, overwrite: true);
        await p.Worktrees.DiscardChangesAsync(run.IntegrationWorktree, planner, run.Log, ct);   // the planner writes no code
        return true;
    }

    /// <summary>Loads the subtasks onto the board, unless work on them already started (a resumed run).</summary>
    void PutOnBoard(Plan plan) => p.Board.UpdateTask(p.Run.TaskId, task =>
    {
        if (task.Subtasks.All(s => s.Status == SubtaskState.Todo))
        {
            task.Subtasks = plan.Subtasks
                .Select(s => new BoardSubtask { Id = s.Id, Title = s.Title, DependsOn = [.. s.DependsOn] })
                .ToList();
        }
        foreach (var subtask in task.Subtasks.Where(s => s.Status != SubtaskState.Merged))
            subtask.Status = SubtaskState.Todo;   // retry anything that was not finished
    });
}
