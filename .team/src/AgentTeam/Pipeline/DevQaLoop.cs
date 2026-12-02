using AgentTeam.Agents;
using AgentTeam.Board;
using AgentTeam.Common;

namespace AgentTeam.Pipeline;

/// <summary>One unit of dev ⇄ QA work: a subtask, a merge-conflict fix, or a fix after review.</summary>
/// <param name="Name">Prefix of its files and its log tag: s1, s2m (merge fix), fix1 (review fix).</param>
/// <param name="AgentSuffix">Agent names are dev-&lt;task&gt;-&lt;suffix&gt; and qa-&lt;task&gt;-&lt;suffix&gt;.</param>
/// <param name="Worktree">Where the work happens.</param>
/// <param name="Spec">What to build, as the agent should read it (a path relative to the worktree, maybe with a note).</param>
/// <param name="DiffBase">The work is compared against this ref.</param>
/// <param name="BoardSubtask">The subtask to update on the board, if any.</param>
/// <param name="MustContain">A ref the branch must contain when done (merge fixes).</param>
public sealed record DevQaJob(
    string Name, string AgentSuffix, string Worktree, string Spec, string DiffBase,
    string? BoardSubtask = null, string? MustContain = null);

/// <summary>
/// The core loop: a developer builds, the orchestrator runs the tests itself, an independent tester
/// checks. A failed test run or a FAIL report goes back to the developer, up to MAX_QA_ROUNDS.
/// </summary>
public sealed class DevQaLoop(PipelineServices p)
{
    public async Task<bool> RunAsync(DevQaJob job, CancellationToken ct)
    {
        var run = p.Run;
        var log = run.LogFor(job.Name);
        var developer = AgentNames.Developer(run.Slug, job.AgentSuffix);
        var tester = AgentNames.Tester(run.Slug, job.AgentSuffix);
        if (!await p.Agents.EnsureRunningAsync(log, developer, p.Settings.Developer, job.Worktree, ct)) return false;

        string? feedback = null;
        for (var round = 1; round <= p.Settings.MaxQaRounds; round++)
        {
            // -- developer
            SetBoard(job, SubtaskState.Dev);
            var outcome = await DevelopAsync(job, developer, round, feedback, ct);
            if (outcome != DevOutcome.Done) return false;

            // -- the orchestrator's own test run
            var gateLog = IoFiles.GateLog(job.Name, round);
            var testsPass = await p.Gate.PassesAsync(job.Worktree, IoFiles.In(job.Worktree, gateLog), ct);
            await p.Worktrees.DiscardChangesAsync(job.Worktree, "the test command", log, ct);
            if (!testsPass)
            {
                log.Info("test gate FAILED → back to dev");
                feedback = $"{IoFiles.Relative(gateLog)} (the output of '{p.Settings.TestCommand}', which failed)";
                continue;
            }

            // -- independent tester (read-only)
            SetBoard(job, SubtaskState.Qa);
            if (!await p.Agents.EnsureRunningAsync(log, tester, p.Settings.Tester, job.Worktree, ct)) return false;
            var verdict = await TestAsync(job, tester, round, ct);
            if (verdict is null) return false;
            if (verdict == Handoff.Pass)
            {
                log.Info($"QA PASS (round {round})");
                return true;
            }
            log.Info($"QA FAIL (round {round}) → back to dev");
            feedback = $"{IoFiles.Relative(IoFiles.QaReport(job.Name, round))} (the tester's bug report)";
        }

        await p.Notifier.NotifyAsync(log, $"{job.Name} did not pass after {p.Settings.MaxQaRounds} dev/QA rounds — reports are in {run.ReportsDirectory}/", ct);
        return false;
    }

    enum DevOutcome { Done, Blocked, Failed }

    async Task<DevOutcome> DevelopAsync(DevQaJob job, string developer, int round, string? feedback, CancellationToken ct)
    {
        var log = p.Run.LogFor(job.Name);
        var noteRelative = IoFiles.Relative(IoFiles.DevNote(job.Name, round));
        var note = IoFiles.In(job.Worktree, IoFiles.DevNote(job.Name, round));
        File.Delete(note);
        var headBefore = await p.Git.HeadAsync(job.Worktree, ct);
        var branch = await p.Git.CurrentBranchAsync(job.Worktree, ct);

        var instructions = new List<string>
        {
            $"Task {p.Run.TaskId}: {p.Run.Title}",
            $"Your work item: {job.Spec}   (round {round})",
            $"You are in a git worktree on branch {branch}. Your work is compared against {job.DiffBase}.",
        };
        if (p.Gate.IsConfigured) instructions.Add($"Project test command: {p.Settings.TestCommand}");
        if (feedback is not null) instructions.Add($"This work came back to you. Read {feedback} and deal with every item in it.");
        instructions.Add($"When you are finished, write your handoff note to: {noteRelative}");
        var assignment = IoFiles.DevAssignment(job.Name, round);
        p.Assignments.Write(AgentRole.Dev, job.Worktree, assignment, instructions);

        log.Info($"dev round {round} → {developer}");
        var check = p.Checks.DeveloperDone(job.Worktree, noteRelative, headBefore, job.DiffBase, round, job.MustContain);
        if (!await p.Agents.RunTurnAsync(log, developer, IoFiles.Relative(assignment), check, ct)) return DevOutcome.Failed;

        p.Run.SaveReport(note);
        if (Text.FirstLine(note) != Handoff.Blocked) return DevOutcome.Done;
        var reason = string.Join(" ", File.ReadLines(note).Skip(1).Take(5));
        await p.Notifier.NotifyAsync(log, $"{developer} is blocked: {reason}", ct);
        return DevOutcome.Blocked;
    }

    /// <summary>Returns the verdict word (PASS or FAIL), or null when the tester did not finish.</summary>
    async Task<string?> TestAsync(DevQaJob job, string tester, int round, CancellationToken ct)
    {
        var log = p.Run.LogFor(job.Name);
        var reportFile = IoFiles.QaReport(job.Name, round);
        var report = IoFiles.In(job.Worktree, reportFile);
        File.Delete(report);

        var instructions = new List<string>
        {
            $"Task {p.Run.TaskId}: {p.Run.Title}",
            $"Under test: {job.Spec}   (QA round {round})",
            $"The change is: git diff {job.DiffBase}...HEAD",
            $"Developer's handoff note (context only): {IoFiles.Relative(IoFiles.DevNote(job.Name, round))}",
        };
        if (p.Gate.IsConfigured) instructions.Add($"Project test command: {p.Settings.TestCommand}");
        var previous = IoFiles.QaReport(job.Name, round - 1);
        if (round > 1 && File.Exists(IoFiles.In(job.Worktree, previous)))
            instructions.Add($"Your previous report: {IoFiles.Relative(previous)} — verify each bug is fixed, then look for regressions.");
        instructions.Add($"Scratch directory for throwaway files: {IoFiles.Relative(IoFiles.Scratch)}/");
        instructions.Add($"Write your report to: {IoFiles.Relative(reportFile)}");
        var assignment = IoFiles.QaAssignment(job.Name, round);
        p.Assignments.Write(AgentRole.Qa, job.Worktree, assignment, instructions);

        log.Info($"QA round {round} → {tester}");
        var check = TurnChecks.Verdict(report, Handoff.Pass, Handoff.Fail);
        if (!await p.Agents.RunTurnAsync(log, tester, IoFiles.Relative(assignment), check, ct)) return null;

        p.Run.SaveReport(report);
        await p.Worktrees.DiscardChangesAsync(job.Worktree, tester, log, ct);
        return Text.FirstLine(report) == Handoff.Verdict(Handoff.Pass) ? Handoff.Pass : Handoff.Fail;
    }

    void SetBoard(DevQaJob job, SubtaskState state)
    {
        if (job.BoardSubtask is not null) p.Board.SetSubtaskStatus(p.Run.TaskId, job.BoardSubtask, state);
    }
}
