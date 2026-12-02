namespace AgentTeam.Agents;

/// <summary>The four identities. Each maps to a role file in .team/roles/.</summary>
public enum AgentRole { Planner, Dev, Qa, Reviewer }

/// <summary>Agent names, as they appear on the herdr tabs. Unique per task.</summary>
public static class AgentNames
{
    public static string Planner(string slug) => $"plan-{slug}";
    public static string Reviewer(string slug) => $"rev-{slug}";
    public static string Developer(string slug, string suffix) => $"dev-{slug}-{suffix}";
    public static string Tester(string slug, string suffix) => $"qa-{slug}-{suffix}";
}

/// <summary>
/// The first-line protocol agents answer with. The orchestrator only ever reads these lines,
/// never the agent's chat output.
/// </summary>
public static class Handoff
{
    public const string Done = "STATUS: DONE";
    public const string Blocked = "STATUS: BLOCKED";
    public const string Pass = "PASS", Fail = "FAIL", Approve = "APPROVE", Changes = "CHANGES";

    public static string Verdict(string word) => "VERDICT: " + word;
}
