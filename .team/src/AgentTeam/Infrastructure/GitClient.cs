using System.Globalization;

namespace AgentTeam.Infrastructure;

/// <summary>The git operations the team needs, named after what they mean rather than their flags.</summary>
public sealed class GitClient(IProcessRunner runner)
{
    public Task<ProcessResult> RunAsync(string directory, IEnumerable<string> arguments, CancellationToken cancellationToken = default) =>
        runner.RunAsync("git", ["-C", directory, .. arguments], cancellationToken: cancellationToken);

    async Task<string> OutputAsync(string directory, CancellationToken cancellationToken, params string[] arguments) =>
        (await RunAsync(directory, arguments, cancellationToken)).StandardOutput.Trim();

    async Task<bool> SucceedsAsync(string directory, CancellationToken cancellationToken, params string[] arguments) =>
        (await RunAsync(directory, arguments, cancellationToken)).Succeeded;

    // ---- repository --------------------------------------------------------------------------
    public Task<string> TopLevelAsync(string directory, CancellationToken ct = default) =>
        OutputAsync(directory, ct, "rev-parse", "--show-toplevel");

    public Task<string> CurrentBranchAsync(string directory, CancellationToken ct = default) =>
        OutputAsync(directory, ct, "rev-parse", "--abbrev-ref", "HEAD");

    public Task<string> HeadAsync(string directory, CancellationToken ct = default) =>
        OutputAsync(directory, ct, "rev-parse", "HEAD");

    public Task<bool> HasRemoteAsync(string repository, string remote, CancellationToken ct = default) =>
        SucceedsAsync(repository, ct, "remote", "get-url", remote);

    /// <summary>Adds entries to .git/info/exclude: ignored in every worktree, without touching .gitignore.</summary>
    public async Task ExcludeAsync(string repository, IEnumerable<string> entries, CancellationToken ct = default)
    {
        var common = await OutputAsync(repository, ct, "rev-parse", "--git-common-dir");
        if (!Path.IsPathRooted(common)) common = Path.Combine(repository, common);
        var exclude = Path.Combine(common, "info", "exclude");
        Directory.CreateDirectory(Path.GetDirectoryName(exclude)!);
        var existing = File.Exists(exclude) ? File.ReadAllLines(exclude) : [];
        foreach (var entry in entries.Where(e => !existing.Contains(e)))
            await File.AppendAllTextAsync(exclude, entry + "\n", ct);
    }

    // ---- branches ----------------------------------------------------------------------------
    public Task<bool> BranchExistsAsync(string repository, string branch, CancellationToken ct = default) =>
        SucceedsAsync(repository, ct, "show-ref", "--verify", "-q", "refs/heads/" + branch);

    public async Task<IReadOnlyList<string>> BranchesAsync(string repository, string pattern, CancellationToken ct = default) =>
        (await RunAsync(repository, ["for-each-ref", "--format=%(refname:short)", "refs/heads/" + pattern], ct)).OutputLines;

    public Task<ProcessResult> DeleteBranchAsync(string repository, string branch, CancellationToken ct = default) =>
        RunAsync(repository, ["branch", "-q", "-D", branch], ct);

    public Task<ProcessResult> PushAsync(string repository, string remote, string branch, CancellationToken ct = default) =>
        RunAsync(repository, ["push", "-q", "-u", remote, branch], ct);

    // ---- worktrees ---------------------------------------------------------------------------
    /// <summary>Checks out <paramref name="branch"/> in a new folder; creates the branch from <paramref name="startPoint"/> if needed.</summary>
    public async Task<ProcessResult> AddWorktreeAsync(string repository, string path, string branch, string startPoint, CancellationToken ct = default) =>
        await BranchExistsAsync(repository, branch, ct)
            ? await RunAsync(repository, ["worktree", "add", "-q", path, branch], ct)
            : await RunAsync(repository, ["worktree", "add", "-q", "-b", branch, path, startPoint], ct);

    public Task<bool> RemoveWorktreeAsync(string repository, string path, CancellationToken ct = default) =>
        SucceedsAsync(repository, ct, "worktree", "remove", "--force", path);

    public Task<ProcessResult> PruneWorktreesAsync(string repository, CancellationToken ct = default) =>
        RunAsync(repository, ["worktree", "prune"], ct);

    // ---- working tree ------------------------------------------------------------------------
    /// <summary>Changed or untracked paths (ignored files do not count).</summary>
    public async Task<IReadOnlyList<string>> ChangedPathsAsync(string directory, CancellationToken ct = default) =>
        (await RunAsync(directory, ["status", "--porcelain"], ct)).OutputLines
            .Select(line => line.Length > 3 ? line[3..] : line)
            .ToList();

    /// <summary>Throws away every uncommitted change and untracked file (ignored files stay).</summary>
    public async Task DiscardChangesAsync(string directory, CancellationToken ct = default)
    {
        await RunAsync(directory, ["reset", "-q", "--hard", "HEAD"], ct);
        await RunAsync(directory, ["clean", "-fdq"], ct);
    }

    public async Task<int> CommitsSinceAsync(string directory, string baseRef, CancellationToken ct = default) =>
        int.TryParse(await OutputAsync(directory, ct, "rev-list", "--count", $"{baseRef}..HEAD"),
                     NumberStyles.Integer, CultureInfo.InvariantCulture, out var count) ? count : 0;

    /// <summary>True when HEAD already contains <paramref name="reference"/>.</summary>
    public Task<bool> ContainsAsync(string directory, string reference, CancellationToken ct = default) =>
        SucceedsAsync(directory, ct, "merge-base", "--is-ancestor", reference, "HEAD");

    public Task<ProcessResult> MergeAsync(string directory, string branch, string message, CancellationToken ct = default) =>
        RunAsync(directory, ["merge", "--no-ff", "-q", "-m", message, branch], ct);

    public Task<ProcessResult> AbortMergeAsync(string directory, CancellationToken ct = default) =>
        RunAsync(directory, ["merge", "--abort"], ct);
}
