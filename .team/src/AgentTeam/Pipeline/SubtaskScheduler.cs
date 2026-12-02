using AgentTeam.Board;
using AgentTeam.Planning;

namespace AgentTeam.Pipeline;

/// <summary>
/// Stage 2: runs the subtasks in waves. A wave is every subtask whose dependencies are merged (up to
/// MAX_PARALLEL); each runs its own dev ⇄ QA loop in its own worktree, at the same time. Passed
/// subtasks are merged into the task branch; a conflict goes back to that subtask's developer.
/// </summary>
public sealed class SubtaskScheduler(PipelineServices p)
{
    readonly DevQaLoop _loop = new(p);

    public async Task<bool> RunAsync(Plan plan, CancellationToken ct)
    {
        var run = p.Run;
        while (true)
        {
            var subtasks = p.Board.Get(run.TaskId).Subtasks;
            var pending = subtasks.Where(s => s.Status != SubtaskState.Merged).Select(s => s.Id).ToList();
            if (pending.Count == 0) return true;

            var ready = subtasks
                .Where(s => s.Status == SubtaskState.Todo
                            && s.DependsOn.All(d => subtasks.Any(x => x.Id == d && x.Status == SubtaskState.Merged)))
                .Select(s => s.Id)
                .ToList();
            if (ready.Count == 0)
            {
                await p.Notifier.NotifyAsync(run.Log, $"{run.TaskId} cannot continue: subtasks {string.Join(" ", pending)} are blocked or wait on blocked work", ct);
                return false;
            }

            var wave = ready.Take(p.Settings.MaxParallel).ToList();
            run.Log.Info("wave: " + string.Join(" ", wave));
            await RunWaveAsync(plan, wave, ct);
        }
    }

    async Task RunWaveAsync(Plan plan, IReadOnlyList<string> wave, CancellationToken ct)
    {
        var started = new List<string>();
        foreach (var id in wave)
        {
            if (await PrepareAsync(plan.Subtask(id), ct)) started.Add(id);
            else p.Board.SetSubtaskStatus(p.Run.TaskId, id, SubtaskState.Blocked);
        }

        var results = await Task.WhenAll(started.Select(id => _loop.RunAsync(JobFor(id), ct)));

        // Merge one at a time, in plan order, so conflicts are handled one by one.
        for (var i = 0; i < started.Count; i++)
        {
            if (!results[i] || !await MergeAsync(started[i], ct))
                p.Board.SetSubtaskStatus(p.Run.TaskId, started[i], SubtaskState.Blocked);
        }
    }

    string WorktreeOf(string subtaskId) => p.Team.Paths.SubtaskWorktree(p.Run.Slug, subtaskId);

    DevQaJob JobFor(string id) =>
        new(id, id, WorktreeOf(id), IoFiles.Relative(IoFiles.Spec(id)), p.Run.IntegrationBranch, BoardSubtask: id);

    async Task<bool> PrepareAsync(PlannedSubtask subtask, CancellationToken ct)
    {
        var worktree = WorktreeOf(subtask.Id);
        if (!await p.Worktrees.EnsureAsync(worktree, p.Run.SubtaskBranch(subtask.Id), p.Run.IntegrationBranch, ct)) return false;
        await File.WriteAllTextAsync(IoFiles.In(worktree, IoFiles.Spec(subtask.Id)), subtask.ToMarkdown(), ct);
        return true;
    }

    async Task<bool> MergeAsync(string id, CancellationToken ct)
    {
        if (await TryMergeAsync(id, ct)) return true;

        var run = p.Run;
        run.LogFor(id).Info($"merge conflict with {run.IntegrationBranch} → back to dev");
        var spec = IoFiles.Spec(id + "m");
        await File.WriteAllTextAsync(IoFiles.In(WorktreeOf(id), spec), $"""
            # Merge conflict on subtask {id}

            Other subtasks were merged into `{run.IntegrationBranch}` while you worked, and your branch now conflicts with it.

            1. Run `git merge {run.IntegrationBranch}` in this worktree.
            2. Resolve every conflict so that BOTH your subtask ({IoFiles.Relative(IoFiles.Spec(id))}) and the work already on `{run.IntegrationBranch}` keep working.
            3. Run the tests, then commit the merge.

            """, ct);
        var fix = new DevQaJob(id + "m", id, WorktreeOf(id), IoFiles.Relative(spec), run.IntegrationBranch,
                               BoardSubtask: id, MustContain: run.IntegrationBranch);
        return await _loop.RunAsync(fix, ct) && await TryMergeAsync(id, ct);
    }

    async Task<bool> TryMergeAsync(string id, CancellationToken ct)
    {
        var run = p.Run;
        var title = p.Board.Get(run.TaskId).Subtasks.First(s => s.Id == id).Title;
        var merge = await p.Git.MergeAsync(run.IntegrationWorktree, run.SubtaskBranch(id), $"Merge {id}: {title}", ct);
        run.Log.Raw(merge.StandardOutput + merge.StandardError);
        if (merge.Succeeded)
        {
            p.Board.SetSubtaskStatus(run.TaskId, id, SubtaskState.Merged);
            run.LogFor(id).Info($"merged into {run.IntegrationBranch}");
            return true;
        }
        await p.Git.AbortMergeAsync(run.IntegrationWorktree, ct);
        return false;
    }
}
