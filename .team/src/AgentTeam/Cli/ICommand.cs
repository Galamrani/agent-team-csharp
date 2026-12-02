namespace AgentTeam.Cli;

/// <summary>One `team` subcommand.</summary>
public interface ICommand
{
    /// <summary>The word you type after `team`.</summary>
    string Name { get; }

    Task<int> ExecuteAsync(IReadOnlyList<string> arguments, CancellationToken ct);
}
