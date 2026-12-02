using AgentTeam.Agents;
using AgentTeam.Common;

namespace AgentTeam.Pipeline;

/// <summary>
/// Stage 3: the merged task branch must pass the tests, then the reviewer (read-only) checks the whole
/// change against the guidelines. CHANGES sends a fix through dev ⇄ QA and back to review, up to
/// MAX_REVIEW_ROUNDS. On APPROVE the reviewer has also written the pull request text.
/// </summary>
public sealed class ReviewStage(PipelineServices p)
{
    readonly DevQaLoop _loop = new(p);

    public async Task<bool> RunAsync(CancellationToken ct) =>
        await MergedBranchPassesAsync(ct) && await ReviewAsync(ct);

    async Task<bool> MergedBranchPassesAsync(CancellationToken ct)
    {
        var run = p.Run;
        var gateLog = IoFiles.In(run.IntegrationWorktree, IoFiles.IntegrationGateLog);
        if (await p.Gate.PassesAsync(run.IntegrationWorktree, gateLog, ct)) return true;

        run.Log.Info("tests fail on the merged branch → fix round");
        var spec = IoFiles.Spec("fix0");
        await File.WriteAllTextAsync(IoFiles.In(run.IntegrationWorktree, spec),
            $"# Tests fail after merging the subtasks\n\nThe output of `{p.Settings.TestCommand}` on branch {run.IntegrationBranch} " +
            $"is in {IoFiles.Relative(IoFiles.IntegrationGateLog)}. Make it pass without weakening tests.\n", ct);
        return await _loop.RunAsync(await FixJobAsync("fix0", IoFiles.Relative(spec), ct), ct);
    }

    async Task<bool> ReviewAsync(CancellationToken ct)
    {
        var run = p.Run;
        var reviewer = AgentNames.Reviewer(run.Slug);
        if (!await p.Agents.EnsureRunningAsync(run.Log, reviewer, p.Settings.Reviewer, run.IntegrationWorktree, ct)) return false;

        for (var round = 1; round <= p.Settings.MaxReviewRounds; round++)
        {
            var reportFile = IoFiles.ReviewReport(round);
            var report = IoFiles.In(run.IntegrationWorktree, reportFile);
            var prText = IoFiles.In(run.IntegrationWorktree, IoFiles.PullRequestText);
            File.Delete(report);
            File.Delete(prText);

            var instructions = new List<string>
            {
                $"The task: {IoFiles.Relative(IoFiles.Task)}      The plan: {IoFiles.Relative(IoFiles.Plan)}",
                $"Review round {round}. The change to review: git diff {run.BaseBranch}...HEAD   (you are on branch {run.IntegrationBranch})",
            };
            if (round > 1)
                instructions.Add($"Your previous review: {IoFiles.Relative(IoFiles.ReviewReport(round - 1))} — check each blocking item was resolved, then re-review what changed.");
            instructions.Add($"Write your review to: {IoFiles.Relative(reportFile)}");
            instructions.Add($"If you approve, write the pull request text to: {IoFiles.Relative(IoFiles.PullRequestText)}");
            var assignment = IoFiles.ReviewAssignment(round);
            p.Assignments.Write(AgentRole.Reviewer, run.IntegrationWorktree, assignment, instructions);

            run.Log.Info($"review round {round} → {reviewer}");
            var check = TurnChecks.Verdict(report, Handoff.Approve, Handoff.Changes, prText);
            if (!await p.Agents.RunTurnAsync(run.Log, reviewer, IoFiles.Relative(assignment), check, ct)) return false;
            run.SaveReport(report);

            var approved = Text.FirstLine(report) == Handoff.Verdict(Handoff.Approve);
            if (approved) File.Copy(prText, Path.Combine(run.ReportsDirectory, IoFiles.PullRequestText), overwrite: true);
            await p.Worktrees.DiscardChangesAsync(run.IntegrationWorktree, reviewer, run.Log, ct);   // the reviewer is read-only
            if (approved) return true;

            run.Log.Info($"reviewer asked for changes → fix round {round}");
            var fix = await FixJobAsync($"fix{round}", $"{IoFiles.Relative(reportFile)} (fix every item under Blocking)", ct);
            if (!await _loop.RunAsync(fix, ct)) return false;
        }

        await p.Notifier.NotifyAsync(run.Log, $"{run.TaskId} was not approved after {p.Settings.MaxReviewRounds} review rounds — see {run.ReportsDirectory}/", ct);
        return false;
    }

    /// <summary>Fixes happen directly on the task branch, compared against where it is now.</summary>
    async Task<DevQaJob> FixJobAsync(string name, string spec, CancellationToken ct) =>
        new(name, "fix", p.Run.IntegrationWorktree, spec, await p.Git.HeadAsync(p.Run.IntegrationWorktree, ct));
}
