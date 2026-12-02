using AgentTeam.Configuration;

namespace AgentTeam.Pipeline;

/// <summary>
/// Names of the files in a worktree's .team/io folder: assignments the orchestrator writes and
/// answers the agents write. One place, so the naming scheme is visible at a glance.
/// </summary>
public static class IoFiles
{
    public const string Folder = ".team/io";

    public const string Task = "task.md";
    public const string Plan = "plan.json";
    public const string PlanAssignment = "plan-task.md";
    public const string Guidelines = "GUIDELINES.md";
    public const string PullRequestText = "pr.md";
    public const string Scratch = "scratch";
    public const string IntegrationGateLog = "int-gate.log";

    public static string Spec(string sub) => $"{sub}-spec.md";
    public static string DevAssignment(string sub, int round) => $"{sub}-dev-r{round}-task.md";
    public static string DevNote(string sub, int round) => $"{sub}-dev-r{round}.md";
    public static string GateLog(string sub, int round) => $"{sub}-gate-r{round}.log";
    public static string QaAssignment(string sub, int round) => $"{sub}-qa-r{round}-task.md";
    public static string QaReport(string sub, int round) => $"{sub}-qa-r{round}.md";
    public static string ReviewAssignment(int round) => $"review-r{round}-task.md";
    public static string ReviewReport(int round) => $"review-r{round}.md";

    /// <summary>The path an agent sees, relative to its worktree (".team/io/s1-spec.md").</summary>
    public static string Relative(string file) => $"{Folder}/{file}";

    /// <summary>The same file as an absolute path.</summary>
    public static string In(string worktree, string file) => Path.Combine(TeamPaths.WorktreeIo(worktree), file);
}
