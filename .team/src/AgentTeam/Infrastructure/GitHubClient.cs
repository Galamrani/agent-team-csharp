namespace AgentTeam.Infrastructure;

public sealed record PullRequest(string BaseBranch, string HeadBranch, string Title, string BodyFile, bool Draft);

/// <summary>The GitHub CLI (gh).</summary>
public sealed class GitHubClient(IProcessRunner runner)
{
    public static bool IsInstalled => Executable.Exists("gh");

    public async Task<bool> IsLoggedInAsync(CancellationToken ct = default) =>
        (await runner.RunAsync("gh", ["auth", "status"], cancellationToken: ct)).Succeeded;

    /// <summary>Opens the pull request. On success the last output line is its URL.</summary>
    public Task<ProcessResult> CreatePullRequestAsync(string repository, PullRequest pr, CancellationToken ct = default)
    {
        List<string> arguments = ["pr", "create", "--base", pr.BaseBranch, "--head", pr.HeadBranch,
                                  "--title", pr.Title, "--body-file", pr.BodyFile];
        if (pr.Draft) arguments.Add("--draft");
        return runner.RunAsync("gh", arguments, repository, ct);
    }
}
