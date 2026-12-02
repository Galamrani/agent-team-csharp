using AgentTeam.Common;
using AgentTeam.Configuration;
using AgentTeam.Infrastructure;
using AgentTeam.Logging;

namespace AgentTeam.Agents;

/// <summary>
/// Decides whether a turn is complete, from files and git state. Returns null when it is,
/// otherwise one sentence saying what is missing; that sentence is sent to the agent as a nudge.
/// </summary>
public delegate Task<string?> TurnCheck(CancellationToken cancellationToken);

public enum SettleOutcome { Ready, TimedOut, Gone }

/// <summary>Starts agents in their herdr tabs and runs their turns.</summary>
public sealed class AgentSupervisor(
    TeamSettings settings, HerdrClient herdr, HerdrWorkspace workspace, Notifier notifier, string runDirectory)
{
    static readonly string[] SettledStates = ["idle", "done", "blocked", "unknown"];
    const int WaitSliceMs = 60_000;
    const int UnknownTolerance = 3;

    string StatusWarnedFile => Path.Combine(runDirectory, "state", "status-warned");

    /// <summary>Starts the agent in a new tab in <paramref name="directory"/>, unless it is already running.</summary>
    public async Task<bool> EnsureRunningAsync(ILog log, string agent, RoleSettings role, string directory, CancellationToken ct)
    {
        if (await herdr.IsRunningAsync(agent, ct)) return true;

        var pane = await workspace.OpenTabAsync(directory, agent, ct);
        if (pane is null)
        {
            log.Info($"!! could not open a herdr tab for {agent}");
            return false;
        }

        var start = await herdr.StartAsync(agent, role, pane, settings.AgentStartTimeoutMs, ct);
        await File.WriteAllTextAsync(Path.Combine(runDirectory, "logs", agent + ".start"), start.StandardError, ct);
        if (start.Succeeded) return true;

        // It started but sits on a screen herdr does not treat as ready (trust this folder? login?).
        if (await herdr.IsRunningAsync(agent, ct))
        {
            await notifier.NotifyAsync(log, $"{agent} opened on a startup screen (trust this folder? login?) — answer it in herdr", ct);
            if (await SettleAsync(log, agent, TimeSpan.FromMinutes(15), ct) == SettleOutcome.Ready) return true;
        }
        log.Info($"!! {agent} ({role.Kind}) did not start: {Text.OneLine(start.StandardError)}");
        return false;
    }

    /// <summary>
    /// One turn: tell the agent to read its assignment file, wait until it settles, then run the check.
    /// The check decides whether the turn is done; the agent's status never does. An agent that stopped
    /// early is nudged with what is missing, up to NUDGES times.
    /// </summary>
    public async Task<bool> RunTurnAsync(ILog log, string agent, string assignment, TurnCheck check, CancellationToken ct)
    {
        var message = $"Read the file {assignment} and follow it exactly. It contains your role and your assignment.";
        var nudges = 0;
        while (true)
        {
            var prompt = await herdr.PromptAsync(agent, message, ct);
            if (!prompt.Succeeded && prompt.StandardError.Contains(HerdrClient.BlockedErrorCode, StringComparison.Ordinal))
            {
                await notifier.NotifyAsync(log, $"{agent} is waiting for an answer before it can take new work — open its tab in herdr", ct);
                var unblocked = await herdr.WaitAsync(agent, 900_000, ["idle", "done", "working"], ct);
                if (!unblocked.Matched)
                {
                    log.Info($"!! {agent} stayed blocked");
                    return false;
                }
                continue;
            }

            var settled = await SettleAsync(log, agent, settings.TurnTimeout, ct);
            if (settled == SettleOutcome.Gone)
            {
                log.Info($"!! {agent} is no longer running");
                return false;
            }

            var missing = await check(ct);
            if (missing is null) return true;
            if (settled == SettleOutcome.TimedOut)
            {
                log.Info($"!! {agent} ran out of time ({settings.TurnTimeoutMinutes}m)");
                return false;
            }
            if (++nudges > settings.Nudges)
            {
                log.Info($"!! {agent} stopped without finishing: {missing}");
                return false;
            }
            log.Info($"{agent} stopped early ({missing}) — nudging ({nudges}/{settings.Nudges})");
            message = $"You stopped before the assignment in {assignment} was complete: {missing} Finish it now.";
        }
    }

    /// <summary>Waits until the agent is ready for input, has gone, or the time is up.</summary>
    public async Task<SettleOutcome> SettleAsync(ILog log, string agent, TimeSpan maximum, CancellationToken ct)
    {
        var deadline = DateTime.UtcNow + maximum;
        var warned = false;
        var unknownCount = 0;
        while (true)
        {
            var wait = await herdr.WaitAsync(agent, WaitSliceMs, SettledStates, ct);
            switch (wait.State)
            {
                case AgentState.Idle or AgentState.Done:
                    return SettleOutcome.Ready;

                case AgentState.Unrecognized:
                    // herdr answered but names its status field differently: let the file checks decide.
                    if (!File.Exists(StatusWarnedFile))
                        log.Info($"!! could not read the agent status in herdr's reply (treating it as idle): {wait.RawReply}");
                    await File.WriteAllTextAsync(StatusWarnedFile, "", ct);
                    return SettleOutcome.Ready;

                case AgentState.Blocked:
                    if (!warned)
                        await notifier.NotifyAsync(log, $"{agent} is waiting for an answer (permission or question) — open its tab in herdr", ct);
                    warned = true;
                    deadline += settings.BlockedPoll;   // time spent waiting for you does not count
                    await Task.Delay(settings.BlockedPoll, ct);
                    break;

                case AgentState.Unknown:
                    // herdr cannot classify the screen; if it stays that way, go check the files.
                    if (++unknownCount >= UnknownTolerance) return SettleOutcome.Ready;
                    await Task.Delay(settings.BlockedPoll, ct);
                    break;

                default:
                    if (!await herdr.IsRunningAsync(agent, ct)) return SettleOutcome.Gone;
                    warned = false;
                    unknownCount = 0;
                    await Task.Delay(TimeSpan.FromSeconds(1), ct);
                    break;
            }
            if (DateTime.UtcNow >= deadline) return SettleOutcome.TimedOut;
        }
    }

    /// <summary>True when herdr's replies could not be read during this run (doctor reports it).</summary>
    public bool StatusFieldUnrecognized => File.Exists(StatusWarnedFile);
}
