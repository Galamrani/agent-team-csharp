using AgentTeam.Configuration;
using AgentTeam.Infrastructure;
using AgentTeam.Logging;

namespace AgentTeam.Agents;

/// <summary>Calls you: a "!! NEEDS YOU" line, the terminal bell, and NOTIFY_CMD if you set one.</summary>
public sealed class Notifier(TeamSettings settings, IProcessRunner runner)
{
    public async Task NotifyAsync(ILog log, string message, CancellationToken ct = default)
    {
        log.Info("!! NEEDS YOU: " + message);
        if (log.IsInteractive) Console.Write('\a');
        if (settings.NotifyCommand.Length > 0)
            await runner.RunAsync("bash", ["-c", settings.NotifyCommand + " \"$1\"", "notify", message], cancellationToken: ct);
    }
}
