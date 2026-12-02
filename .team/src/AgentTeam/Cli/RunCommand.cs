using AgentTeam.Board;
using AgentTeam.Common;
using AgentTeam.Infrastructure;
using AgentTeam.Pipeline;

namespace AgentTeam.Cli;

/// <summary>`team run [ID] [--yes] [--all]`: runs tasks through the pipeline.</summary>
public sealed class RunCommand(TeamServices services) : ICommand
{
    public string Name => "run";

    sealed record Options(string? TaskId, bool All, bool Approved)
    {
        public static Options Parse(IReadOnlyList<string> arguments)
        {
            string? taskId = null;
            bool all = false, approved = false;
            foreach (var argument in arguments)
            {
                switch (argument)
                {
                    case "--all": all = true; break;
                    case "--yes" or "-y": approved = true; break;
                    case var option when option.StartsWith('-'): throw new TeamException($"unknown option {option}");
                    default: taskId = argument; break;
                }
            }
            return new Options(taskId, all, approved);
        }
    }

    public async Task<int> ExecuteAsync(IReadOnlyList<string> arguments, CancellationToken ct)
    {
        var options = Options.Parse(arguments);
        foreach (var tool in new[] { "herdr", "git" })
            if (!Executable.Exists(tool)) throw new TeamException($"{tool} is not installed");
        if (Environment.GetEnvironmentVariable("HERDR_ENV") != "1")
            await Console.Error.WriteLineAsync("team: warning: not inside a herdr pane (HERDR_ENV != 1); herdr must be running");
        await services.Git.ExcludeAsync(services.Paths.Repository, TeamServices.ExcludedFromGit, ct);

        if (options.TaskId is not null) return await RunTaskAsync(options.TaskId, options.Approved, ct);

        while (true)
        {
            var next = services.Board.Read().Tasks
                .Where(t => t.Status == TaskState.Todo)
                .OrderBy(t => t.Priority ?? int.MaxValue)
                .FirstOrDefault();
            if (next is null)
            {
                Console.WriteLine("no todo tasks on the board");
                return ExitCodes.Success;
            }
            await RunTaskAsync(next.Id, options.Approved, ct);
            if (!options.All) return ExitCodes.Success;
        }
    }

    async Task<int> RunTaskAsync(string taskId, bool approved, CancellationToken ct)
    {
        using var pipeline = await TaskPipeline.CreateAsync(services, taskId, ct);
        return await pipeline.ExecuteAsync(approved, ct);
    }
}
