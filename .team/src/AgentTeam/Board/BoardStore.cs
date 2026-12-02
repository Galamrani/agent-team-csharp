using System.Text.Json;
using AgentTeam.Common;

namespace AgentTeam.Board;

/// <summary>
/// Reads and writes tasks.json. Every change is read-modify-write under one lock (subtasks run in
/// parallel) and lands atomically, so a crash never leaves half a board.
/// </summary>
public sealed class BoardStore(string path)
{
    readonly object _gate = new();

    public string FilePath { get; } = path;

    public TaskBoard Read()
    {
        lock (_gate)
        {
            try
            {
                return JsonSerializer.Deserialize<TaskBoard>(File.ReadAllText(FilePath), JsonDefaults.Options) ?? new TaskBoard();
            }
            catch (Exception e) when (e is JsonException or IOException)
            {
                throw new TeamException($"cannot read {FilePath}: {e.Message}");
            }
        }
    }

    public void Update(Action<TaskBoard> change)
    {
        lock (_gate)
        {
            var board = Read();
            change(board);
            var temporary = $"{FilePath}.tmp.{Environment.ProcessId}";
            File.WriteAllText(temporary, JsonSerializer.Serialize(board, JsonDefaults.Options) + "\n");
            File.Move(temporary, FilePath, overwrite: true);
        }
    }

    public BoardTask? Find(string taskId) => Read().Tasks.FirstOrDefault(t => t.Id == taskId);

    public BoardTask Get(string taskId) => Find(taskId) ?? throw new TeamException($"no task {taskId} on the board");

    public void UpdateTask(string taskId, Action<BoardTask> change) =>
        Update(board => { foreach (var task in board.Tasks.Where(t => t.Id == taskId)) change(task); });

    public void SetStatus(string taskId, TaskState status) => UpdateTask(taskId, t => t.Status = status);

    public void SetSubtaskStatus(string taskId, string subtaskId, SubtaskState status) =>
        UpdateTask(taskId, t => { foreach (var s in t.Subtasks.Where(s => s.Id == subtaskId)) s.Status = status; });
}
