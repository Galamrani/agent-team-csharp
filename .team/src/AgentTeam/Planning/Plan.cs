using AgentTeam.Common;

namespace AgentTeam.Planning;

/// <summary>A validated plan.json: the subtasks the planner split a task into.</summary>
public sealed record Plan(string Summary, IReadOnlyList<PlannedSubtask> Subtasks)
{
    /// <summary>A subtask titled "BLOCKED: ..." means the planner needs answers from you first.</summary>
    public PlannedSubtask? Question => Subtasks.FirstOrDefault(s => s.Title.StartsWith("BLOCKED:", StringComparison.Ordinal));

    public PlannedSubtask Subtask(string id) => Subtasks.First(s => s.Id == id);
}

public sealed record PlannedSubtask(
    string Id,
    string Title,
    string Description,
    IReadOnlyList<string> Acceptance,
    IReadOnlyList<string> Files,
    IReadOnlyList<string> DependsOn)
{
    /// <summary>The spec a developer and tester get for this subtask (.team/io/s1-spec.md).</summary>
    public string ToMarkdown() =>
        $"# Subtask {Id}: {Title}\n\n{Description}\n\n" +
        $"## Acceptance criteria\n{Text.Bullets(Acceptance)}\n\n" +
        $"## Expected files\n{Text.Bullets(Files)}\n";

    public string Outline() =>
        $"   {Id}  {Title}" + (DependsOn.Count > 0 ? $"   (after {string.Join(", ", DependsOn)})" : "");
}
