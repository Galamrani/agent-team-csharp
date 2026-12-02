using AgentTeam.Common;
using AgentTeam.Infrastructure;

namespace AgentTeam.Pipeline;

public enum PublishStatus { Opened, Skipped, Failed }

public sealed record PublishResult(PublishStatus Status, string? Url = null);

/// <summary>
/// Stage 4: pushes the task branch and opens the pull request with the reviewer's text. Works from
/// the main checkout, so it can be retried after the worktrees are gone (`team run` on an approved task).
/// </summary>
public sealed class PullRequestPublisher(PipelineServices p)
{
    public async Task<PublishResult> PublishAsync(CancellationToken ct)
    {
        var run = p.Run;
        var repository = p.Team.Paths.Repository;
        var branch = run.IntegrationBranch;

        if (!p.Settings.OpenPullRequest) return Skip($"OPEN_PR=0 — branch {branch} is ready, not pushed");
        if (!await p.Git.HasRemoteAsync(repository, p.Settings.Remote, ct)) return Skip($"no git remote '{p.Settings.Remote}' — branch {branch} is ready, not pushed");
        if (!GitHubClient.IsInstalled) return Skip($"gh is not installed — branch {branch} is ready, not pushed");

        var push = await p.Git.PushAsync(repository, p.Settings.Remote, branch, ct);
        run.Log.Raw(push.StandardError);
        if (!push.Succeeded) return Fail($"!! git push failed (see {run.Log.FilePath})");

        var (title, bodyFile) = await WritePullRequestTextAsync(ct);
        var created = await p.Team.GitHub.CreatePullRequestAsync(repository,
            new PullRequest(run.BaseBranch, branch, title, bodyFile, p.Settings.DraftPullRequest), ct);
        run.Log.Raw(created.StandardError);
        var url = created.OutputLines is [.., var last] ? last : null;
        if (!created.Succeeded || string.IsNullOrEmpty(url)) return Fail($"!! gh pr create failed (see {run.Log.FilePath}) — the branch is pushed");
        return new PublishResult(PublishStatus.Opened, url);
    }

    /// <summary>The reviewer's pr.md: first line is the title, the rest is the body.</summary>
    async Task<(string Title, string BodyFile)> WritePullRequestTextAsync(CancellationToken ct)
    {
        var run = p.Run;
        var text = Path.Combine(run.ReportsDirectory, IoFiles.PullRequestText);
        var title = Text.FirstLine(text).TrimStart('#', ' ');
        if (title.Length == 0) title = $"{run.TaskId}: {run.Title}";
        var bodyFile = Path.Combine(run.ReportsDirectory, "pr-body.md");
        await File.WriteAllLinesAsync(bodyFile, File.ReadLines(text).Skip(1), ct);
        return (title, bodyFile);
    }

    PublishResult Skip(string message)
    {
        p.Run.Log.Info(message);
        return new PublishResult(PublishStatus.Skipped);
    }

    PublishResult Fail(string message)
    {
        p.Run.Log.Info(message);
        return new PublishResult(PublishStatus.Failed);
    }
}
