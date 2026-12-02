using System.Text.Json;
using System.Text.RegularExpressions;
using AgentTeam.Common;

namespace AgentTeam.Planning;

/// <summary>The outcome of reading plan.json: a plan, or what is wrong with the file.</summary>
public sealed record PlanReadResult(Plan? Plan, string? Problem)
{
    public bool IsValid => Plan is not null;
}

/// <summary>
/// Reads plan.json leniently and validates it. A problem is phrased as an instruction, because it is
/// sent back to the planner as a nudge.
/// </summary>
public static partial class PlanReader
{
    const string SchemaProblem =
        "The plan does not match the schema (ids s1,s2..., title, description, non-empty acceptance, depends_on).";

    public static PlanReadResult Read(string path, int maxSubtasks)
    {
        if (!Text.IsNonEmptyFile(path)) return Fail($"The plan file {Path.GetFileName(path)} does not exist.");

        RawPlan? raw;
        try
        {
            using (JsonDocument.Parse(File.ReadAllText(path))) { }
        }
        catch (JsonException) { return Fail("The plan file is not valid JSON."); }
        try { raw = JsonSerializer.Deserialize<RawPlan>(File.ReadAllText(path), JsonDefaults.Options); }
        catch (JsonException) { return Fail(SchemaProblem); }

        if (raw?.Subtasks is not { Count: > 0 } subtasks) return Fail(SchemaProblem);
        foreach (var s in subtasks)
        {
            if (s.Id is null || !SubtaskId().IsMatch(s.Id) || string.IsNullOrEmpty(s.Title)
                || s.Description is null || s.Acceptance is not { Count: > 0 })
                return Fail(SchemaProblem);
        }

        var ids = subtasks.Select(s => s.Id!).ToList();
        var badDependency = subtasks.Any(s => (s.DependsOn ?? []).Any(d => d == s.Id || !ids.Contains(d)));
        if (ids.Distinct().Count() != ids.Count || badDependency)
            return Fail("Subtask ids must be unique and depends_on may only name other subtasks in the plan.");
        if (subtasks.Count > maxSubtasks)
            return Fail($"The plan has {subtasks.Count} subtasks; the limit is {maxSubtasks}.");

        var plan = new Plan(raw.Summary ?? "", subtasks
            .Select(s => new PlannedSubtask(s.Id!, s.Title!, s.Description!, s.Acceptance!, s.Files ?? [], s.DependsOn ?? []))
            .ToList());
        return new PlanReadResult(plan, null);
    }

    /// <summary>Reads a plan that is known to be valid (it was checked when it was written).</summary>
    public static Plan Load(string path) =>
        Read(path, int.MaxValue).Plan ?? throw new TeamException($"{path} is not a valid plan");

    static PlanReadResult Fail(string problem) => new(null, problem);

    [GeneratedRegex("^s[0-9]+$")] private static partial Regex SubtaskId();

    // The file as written by an agent: everything optional, validated above.
    sealed class RawPlan
    {
        public string? Summary { get; set; }
        public List<RawSubtask>? Subtasks { get; set; }
    }

    sealed class RawSubtask
    {
        public string? Id { get; set; }
        public string? Title { get; set; }
        public string? Description { get; set; }
        public List<string>? Acceptance { get; set; }
        public List<string>? Files { get; set; }
        public List<string>? DependsOn { get; set; }
    }
}
