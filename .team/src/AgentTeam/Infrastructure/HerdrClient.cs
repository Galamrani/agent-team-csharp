using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using AgentTeam.Configuration;
using AgentTeam.Logging;

namespace AgentTeam.Infrastructure;

/// <summary>What herdr says an agent is doing.</summary>
public enum AgentState
{
    NoReply,        // herdr printed nothing (the wait timed out, or herdr is gone)
    Unrecognized,   // herdr replied, but without a status field this code knows
    Idle, Done, Working, Blocked, Unknown,
    Other,
}

public sealed record AgentWaitResult(bool Matched, string RawReply, AgentState State);

/// <summary>The herdr CLI calls the orchestrator uses. herdr answers every call with JSON.</summary>
public sealed class HerdrClient(IProcessRunner runner, ILog log)
{
    public const string BlockedErrorCode = "agent_blocked";

    Task<ProcessResult> RunAsync(IEnumerable<string> arguments, CancellationToken ct) =>
        runner.RunAsync("herdr", arguments, cancellationToken: ct);

    public async Task<bool> AnswersAsync(CancellationToken ct = default) =>
        (await RunAsync(["agent", "list"], ct)).Succeeded;

    // ---- workspaces and tabs -----------------------------------------------------------------
    public async Task<string?> CreateWorkspaceAsync(string directory, string label, CancellationToken ct = default)
    {
        var result = await RunAsync(["workspace", "create", "--cwd", directory, "--label", label, "--no-focus"], ct);
        log.Raw(result.StandardError);
        return Field(result.StandardOutput, "result", "workspace", "workspace_id");
    }

    /// <summary>Opens a tab and returns the pane id of the shell in it.</summary>
    public async Task<string?> CreateTabAsync(string workspace, string directory, string label, CancellationToken ct = default)
    {
        var result = await RunAsync(["tab", "create", "--workspace", workspace, "--cwd", directory, "--label", label, "--no-focus"], ct);
        log.Raw(result.StandardError);
        return Field(result.StandardOutput, "result", "root_pane", "pane_id");
    }

    public Task CloseWorkspaceAsync(string workspace, CancellationToken ct = default) =>
        RunAsync(["workspace", "close", workspace], ct);

    // ---- agents ------------------------------------------------------------------------------
    public async Task<bool> IsRunningAsync(string agent, CancellationToken ct = default) =>
        (await RunAsync(["agent", "get", agent], ct)).Succeeded;

    public Task<ProcessResult> StartAsync(string agent, RoleSettings role, string pane, int timeoutMs, CancellationToken ct = default)
    {
        string[] arguments = ["agent", "start", agent, "--kind", role.Kind, "--pane", pane, "--timeout", Ms(timeoutMs)];
        return RunAsync(role.ArgumentList.Count > 0 ? [.. arguments, "--", .. role.ArgumentList] : arguments, ct);
    }

    /// <summary>Types a message into the agent and waits until it is no longer working on it.</summary>
    public Task<ProcessResult> PromptAsync(string agent, string message, CancellationToken ct = default) =>
        RunAsync(["agent", "prompt", agent, message, "--wait", "--until", "idle", "--until", "done", "--until", "blocked",
                  "--timeout", "120000"], ct);

    public async Task<AgentWaitResult> WaitAsync(string agent, int timeoutMs, IEnumerable<string> states, CancellationToken ct = default)
    {
        var arguments = new List<string> { "agent", "wait", agent };
        foreach (var state in states) arguments.AddRange(["--until", state]);
        arguments.AddRange(["--timeout", Ms(timeoutMs)]);
        var result = await RunAsync(arguments, ct);
        var reply = result.StandardOutput.Trim();
        return new AgentWaitResult(result.Succeeded, reply, ParseState(reply));
    }

    static AgentState ParseState(string reply)
    {
        if (reply.Length == 0) return AgentState.NoReply;
        try
        {
            var result = JsonNode.Parse(reply)?["result"];
            var agent = result is JsonObject r && r["agent"] is JsonObject a ? a : result as JsonObject;
            var status = (agent?["agent_status"] ?? agent?["status"] ?? agent?["state"])?.GetValue<string>();
            return status switch
            {
                null => AgentState.Unrecognized,
                "idle" => AgentState.Idle,
                "done" => AgentState.Done,
                "working" => AgentState.Working,
                "blocked" => AgentState.Blocked,
                "unknown" => AgentState.Unknown,
                _ => AgentState.Other,
            };
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException) { return AgentState.NoReply; }
    }

    static string? Field(string json, params string[] path)
    {
        try
        {
            var node = JsonNode.Parse(json);
            foreach (var key in path) node = node?[key];
            var value = node?.GetValue<string>();
            return string.IsNullOrEmpty(value) ? null : value;
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException) { return null; }
    }

    static string Ms(int milliseconds) => milliseconds.ToString(CultureInfo.InvariantCulture);
}
