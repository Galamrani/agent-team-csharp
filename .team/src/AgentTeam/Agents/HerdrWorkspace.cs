using AgentTeam.Infrastructure;

namespace AgentTeam.Agents;

/// <summary>
/// One herdr workspace per task, one tab per agent. Remembers its workspace in the run folder
/// (panes/task.cur) so a later `team run` reuses it, and every workspace it opened (panes/task.ws)
/// so `team clean` can close them. If you close the workspace by hand, the next tab opens a new one.
/// </summary>
public sealed class HerdrWorkspace(HerdrClient herdr, string panesDirectory, string directory, string label) : IDisposable
{
    readonly SemaphoreSlim _gate = new(1, 1);   // agents start in parallel; only one may create the workspace

    string CurrentFile => Path.Combine(panesDirectory, "task.cur");
    string HistoryFile => Path.Combine(panesDirectory, "task.ws");

    string? Current => File.Exists(CurrentFile) && File.ReadAllText(CurrentFile).Trim() is { Length: > 0 } id ? id : null;

    /// <summary>Opens a labelled tab in the given directory and returns the pane id of its shell.</summary>
    public async Task<string?> OpenTabAsync(string tabDirectory, string tabLabel, CancellationToken ct = default)
    {
        if (Current is null && !await EnsureWorkspaceAsync(replacing: null, ct)) return null;
        for (var attempt = 0; attempt < 2; attempt++)
        {
            var workspace = Current!;
            var pane = await herdr.CreateTabAsync(workspace, tabDirectory, tabLabel, ct);
            if (pane is not null) return pane;
            if (!await EnsureWorkspaceAsync(replacing: workspace, ct)) return null;   // closed by hand: open a new one, retry once
        }
        return null;
    }

    async Task<bool> EnsureWorkspaceAsync(string? replacing, CancellationToken ct)
    {
        await _gate.WaitAsync(ct);
        try
        {
            if (Current is null || Current == replacing)
            {
                var workspace = await herdr.CreateWorkspaceAsync(directory, label, ct);
                if (workspace is not null)
                {
                    await File.WriteAllTextAsync(CurrentFile, workspace + "\n", ct);
                    await File.AppendAllTextAsync(HistoryFile, workspace + "\n", ct);
                }
            }
            return Current is not null;
        }
        finally
        {
            _gate.Release();
        }
    }

    public void Dispose() => _gate.Dispose();

    /// <summary>Closes every workspace opened for a run folder.</summary>
    public static async Task CloseAllAsync(HerdrClient herdr, string panesDirectory, CancellationToken ct = default)
    {
        if (!Directory.Exists(panesDirectory)) return;
        foreach (var file in Directory.GetFiles(panesDirectory, "*.ws"))
            foreach (var workspace in File.ReadAllLines(file).Where(l => l.Length > 0))
                await herdr.CloseWorkspaceAsync(workspace, ct);
    }
}
