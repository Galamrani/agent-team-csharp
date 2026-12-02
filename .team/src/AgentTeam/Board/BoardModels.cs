using System.Text.Json;
using System.Text.Json.Serialization;
using AgentTeam.Common;

namespace AgentTeam.Board;

// tasks.json. Fields this code does not know about are kept as they are (JsonExtensionData),
// so you can add your own fields to the board.

public enum TaskState { Todo, Planning, Planned, InProgress, Review, Approved, PrOpen, Blocked }

public enum SubtaskState { Todo, Dev, Qa, Merged, Blocked }

public sealed class TaskBoard
{
    public List<BoardTask> Tasks { get; set; } = [];
    [JsonExtensionData] public Dictionary<string, JsonElement>? Extra { get; set; }
}

public sealed class BoardTask
{
    public string Id { get; set; } = "";
    public string Title { get; set; } = "";
    public string? Description { get; set; } = "";
    public List<string> Acceptance { get; set; } = [];
    public int? Priority { get; set; }
    public TaskState Status { get; set; } = TaskState.Todo;
    public List<BoardSubtask> Subtasks { get; set; } = [];
    public string? Branch { get; set; }
    public string? Pr { get; set; }
    [JsonExtensionData] public Dictionary<string, JsonElement>? Extra { get; set; }

    /// <summary>The task as the planner and reviewer read it (.team/io/task.md).</summary>
    public string ToMarkdown() =>
        $"# Task {Id}: {Title}\n\n{Description}\n\n## Acceptance criteria\n{Text.Bullets(Acceptance)}\n";
}

public sealed class BoardSubtask
{
    public string Id { get; set; } = "";
    public string Title { get; set; } = "";
    public List<string> DependsOn { get; set; } = [];
    public SubtaskState Status { get; set; } = SubtaskState.Todo;
    [JsonExtensionData] public Dictionary<string, JsonElement>? Extra { get; set; }
}
