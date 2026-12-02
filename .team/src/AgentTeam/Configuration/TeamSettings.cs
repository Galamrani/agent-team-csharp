namespace AgentTeam.Configuration;

/// <summary>Which agent plays a role (herdr "kind"), and the extra arguments for its CLI.</summary>
public sealed record RoleSettings(string Kind, string Arguments = "")
{
    public IReadOnlyList<string> ArgumentList => Arguments.Split(' ', StringSplitOptions.RemoveEmptyEntries);
}

/// <summary>Everything from .team/config.sh, with the defaults used when a value is not set there.</summary>
public sealed record TeamSettings
{
    // Project
    public string BaseBranch { get; init; } = "";
    public string SetupCommand { get; init; } = "";
    public string TestCommand { get; init; } = "";
    public string WorktreeRoot { get; init; } = "";
    public string ExtraGuidelineFiles { get; init; } = "AGENTS.md CLAUDE.md CONTRIBUTING.md";

    // Who plays each role
    public RoleSettings Planner { get; init; } = new("claude");
    public RoleSettings Developer { get; init; } = new("claude");
    public RoleSettings Tester { get; init; } = new("claude");
    public RoleSettings Reviewer { get; init; } = new("claude");

    // Limits
    public int MaxSubtasks { get; init; } = 5;
    public int MaxParallel { get; init; } = 2;
    public int MaxQaRounds { get; init; } = 3;
    public int MaxReviewRounds { get; init; } = 3;
    public int TurnTimeoutMinutes { get; init; } = 45;
    public int Nudges { get; init; } = 2;

    // Human gates
    public bool ApprovePlan { get; init; } = true;
    public bool OpenPullRequest { get; init; } = true;
    public bool DraftPullRequest { get; init; }
    public string Remote { get; init; } = "origin";
    public string NotifyCommand { get; init; } = "";

    // herdr timing
    public int AgentStartTimeoutMs { get; init; } = 60_000;
    public int BlockedPollSeconds { get; init; } = 15;

    public TimeSpan TurnTimeout => TimeSpan.FromMinutes(TurnTimeoutMinutes);
    public TimeSpan BlockedPoll => TimeSpan.FromSeconds(BlockedPollSeconds);
    public IEnumerable<string> ExtraGuidelines => ExtraGuidelineFiles.Split(' ', StringSplitOptions.RemoveEmptyEntries);
}
