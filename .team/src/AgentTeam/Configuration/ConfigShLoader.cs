using System.Globalization;
using AgentTeam.Common;
using AgentTeam.Infrastructure;

namespace AgentTeam.Configuration;

/// <summary>
/// Reads .team/config.sh. The file stays plain bash, so bash itself evaluates it (quotes, variables,
/// comments all behave as you expect) and prints each known variable it set.
/// </summary>
public static class ConfigShLoader
{
    static readonly string[] Keys =
    [
        "BASE_BRANCH", "SETUP_CMD", "TEST_CMD", "WORKTREE_ROOT", "GUIDELINES",
        "PLANNER_KIND", "PLANNER_ARGS", "DEV_KIND", "DEV_ARGS", "QA_KIND", "QA_ARGS", "REVIEWER_KIND", "REVIEWER_ARGS",
        "MAX_SUBTASKS", "MAX_PARALLEL", "MAX_QA_ROUNDS", "MAX_REVIEW_ROUNDS", "TURN_TIMEOUT_MIN", "NUDGES",
        "APPROVE_PLAN", "OPEN_PR", "PR_DRAFT", "REMOTE", "NOTIFY_CMD", "START_TIMEOUT_MS", "BLOCK_POLL_S",
    ];

    public static async Task<TeamSettings> LoadAsync(string path, IProcessRunner runner, CancellationToken cancellationToken)
    {
        var defaults = new TeamSettings();
        if (!File.Exists(path)) return defaults;

        var script = ". \"$1\" >/dev/null || exit 1\n" +
                     $"for k in {string.Join(' ', Keys)}; do eval \"v=\\${{$k-__unset__}}\"; " +
                     "[ \"$v\" = __unset__ ] || printf '%s=%s\\0' \"$k\" \"$v\"; done";
        var result = await runner.RunAsync("bash", ["-c", script, "config", path], cancellationToken: cancellationToken);
        if (!result.Succeeded) throw new TeamException($"could not read {path}: {result.StandardError.Trim()}");

        var values = result.StandardOutput.Split('\0', StringSplitOptions.RemoveEmptyEntries)
            .Select(pair => pair.Split('=', 2))
            .ToDictionary(pair => pair[0], pair => pair[1]);
        return Map(new ConfigValues(values), defaults);
    }

    static TeamSettings Map(ConfigValues v, TeamSettings d) => new()
    {
        BaseBranch = v.Text("BASE_BRANCH", d.BaseBranch),
        SetupCommand = v.Text("SETUP_CMD", d.SetupCommand),
        TestCommand = v.Text("TEST_CMD", d.TestCommand),
        WorktreeRoot = v.Text("WORKTREE_ROOT", d.WorktreeRoot),
        ExtraGuidelineFiles = v.Text("GUIDELINES", d.ExtraGuidelineFiles),
        Planner = v.Role("PLANNER", d.Planner),
        Developer = v.Role("DEV", d.Developer),
        Tester = v.Role("QA", d.Tester),
        Reviewer = v.Role("REVIEWER", d.Reviewer),
        MaxSubtasks = v.Number("MAX_SUBTASKS", d.MaxSubtasks),
        MaxParallel = Math.Max(1, v.Number("MAX_PARALLEL", d.MaxParallel)),
        MaxQaRounds = v.Number("MAX_QA_ROUNDS", d.MaxQaRounds),
        MaxReviewRounds = v.Number("MAX_REVIEW_ROUNDS", d.MaxReviewRounds),
        TurnTimeoutMinutes = v.Number("TURN_TIMEOUT_MIN", d.TurnTimeoutMinutes),
        Nudges = v.Number("NUDGES", d.Nudges),
        ApprovePlan = v.Flag("APPROVE_PLAN", d.ApprovePlan),
        OpenPullRequest = v.Flag("OPEN_PR", d.OpenPullRequest),
        DraftPullRequest = v.Flag("PR_DRAFT", d.DraftPullRequest),
        Remote = v.Text("REMOTE", d.Remote),
        NotifyCommand = v.Text("NOTIFY_CMD", d.NotifyCommand),
        AgentStartTimeoutMs = v.Number("START_TIMEOUT_MS", d.AgentStartTimeoutMs),
        BlockedPollSeconds = v.Number("BLOCK_POLL_S", d.BlockedPollSeconds),
    };

    sealed class ConfigValues(Dictionary<string, string> values)
    {
        public string Text(string key, string fallback) => values.GetValueOrDefault(key, fallback);

        public int Number(string key, int fallback) =>
            values.TryGetValue(key, out var raw) && int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) ? n : fallback;

        public bool Flag(string key, bool fallback) => values.TryGetValue(key, out var raw) ? raw == "1" : fallback;

        public RoleSettings Role(string prefix, RoleSettings fallback) =>
            new(Text(prefix + "_KIND", fallback.Kind), Text(prefix + "_ARGS", fallback.Arguments));
    }
}
