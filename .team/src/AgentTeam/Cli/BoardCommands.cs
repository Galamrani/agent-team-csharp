using AgentTeam.Board;
using AgentTeam.Common;

namespace AgentTeam.Cli;

/// <summary>`team board`: where every task and subtask stands.</summary>
public sealed class BoardCommand(BoardStore board) : ICommand
{
    public string Name => "board";

    public Task<int> ExecuteAsync(IReadOnlyList<string> arguments, CancellationToken ct)
    {
        foreach (var task in board.Read().Tasks)
        {
            var pr = task.Pr is null ? "" : "  → " + task.Pr;
            Console.WriteLine($"{Text.Pad(task.Id, 6)} {Text.Pad(JsonDefaults.NameOf(task.Status), 12)} {task.Title}{pr}");
            foreach (var subtask in task.Subtasks)
                Console.WriteLine($"   {Text.Pad(subtask.Id, 4)} {Text.Pad(JsonDefaults.NameOf(subtask.Status), 10)} {subtask.Title}");
        }
        return Task.FromResult(ExitCodes.Success);
    }
}

/// <summary>`team add "title" ["description"]`: a new todo task with the next free id.</summary>
public sealed class AddCommand(BoardStore board) : ICommand
{
    public string Name => "add";

    public Task<int> ExecuteAsync(IReadOnlyList<string> arguments, CancellationToken ct)
    {
        if (arguments.Count < 1) throw new TeamException("usage: team add \"title\" [\"description\"]");
        var id = "";
        board.Update(b =>
        {
            id = NextId(b);
            b.Tasks.Add(new BoardTask
            {
                Id = id,
                Title = arguments[0],
                Description = arguments.Count > 1 ? arguments[1] : "",
                Priority = b.Tasks.Count + 1,
            });
        });
        Console.WriteLine($"added {id} — edit .team/tasks.json to add acceptance criteria");
        return Task.FromResult(ExitCodes.Success);
    }

    static string NextId(TaskBoard board)
    {
        var highest = board.Tasks
            .Select(t => t.Id)
            .Where(id => id.Length > 1 && id[0] == 'T' && id[1..].All(char.IsAsciiDigit))
            .Select(id => int.Parse(id[1..], System.Globalization.CultureInfo.InvariantCulture))
            .DefaultIfEmpty(0)
            .Max();
        return $"T{highest + 1}";
    }
}
