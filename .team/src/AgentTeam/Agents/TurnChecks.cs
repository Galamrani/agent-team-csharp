using AgentTeam.Common;
using AgentTeam.Infrastructure;

namespace AgentTeam.Agents;

/// <summary>The checks that decide whether an agent really finished its turn.</summary>
public sealed class TurnChecks(GitClient git)
{
    public static TurnCheck FileWritten(string path) => _ =>
        Task.FromResult(Text.IsNonEmptyFile(path) ? null : $"The file {Path.GetFileName(path)} does not exist.");

    /// <summary>A QA or review report whose first line is "VERDICT: A" or "VERDICT: B".</summary>
    public static TurnCheck Verdict(string report, string accept, string reject, string? requiredWhenAccepted = null) => _ =>
    {
        var name = Path.GetFileName(report);
        if (!Text.IsNonEmptyFile(report)) return Task.FromResult<string?>($"The report {name} does not exist.");
        var line = Text.FirstLine(report);
        string? problem;
        if (line == Handoff.Verdict(accept))
            problem = requiredWhenAccepted is null || Text.IsNonEmptyFile(requiredWhenAccepted)
                ? null
                : $"You approved but did not write {Path.GetFileName(requiredWhenAccepted)}.";
        else if (line == Handoff.Verdict(reject))
            problem = null;
        else
            problem = $"The first line of {name} must be exactly '{Handoff.Verdict(accept)}' or '{Handoff.Verdict(reject)}'.";
        return Task.FromResult(problem);
    };

    /// <summary>A developer turn: a handoff note with a status line, everything committed, and new commits.</summary>
    public TurnCheck DeveloperDone(string worktree, string noteRelative, string headBefore, string baseRef, int round,
                                   string? mustContain) => async ct =>
    {
        var note = Path.Combine(worktree, noteRelative);
        if (!Text.IsNonEmptyFile(note)) return $"The handoff note {noteRelative} does not exist.";
        switch (Text.FirstLine(note))
        {
            case Handoff.Blocked: return null;   // a valid answer: the pipeline calls you
            case Handoff.Done: break;
            default: return $"The first line of {noteRelative} must be exactly '{Handoff.Done}' or '{Handoff.Blocked}'.";
        }

        var changed = await git.ChangedPathsAsync(worktree, ct);
        if (changed.Count > 0)
            return $"The working tree has uncommitted changes ({string.Join(" ", changed.Take(5))} ). " +
                   "Commit what belongs to the work; delete or gitignore the rest.";

        if (round > 1)
        {
            if (await git.HeadAsync(worktree, ct) == headBefore) return "There is no new commit since the last round.";
        }
        else if (await git.CommitsSinceAsync(worktree, baseRef, ct) == 0)
        {
            return "There are no commits for this work yet.";
        }

        if (mustContain is not null && !await git.ContainsAsync(worktree, mustContain, ct))
            return $"Branch {mustContain} is not merged into this branch yet.";
        return null;
    };
}
