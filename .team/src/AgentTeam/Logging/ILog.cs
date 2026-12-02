namespace AgentTeam.Logging;

/// <summary>Where the orchestrator reports what it is doing.</summary>
public interface ILog
{
    /// <summary>True when lines also go to the terminal (false for `team doctor`, which prints its own summary).</summary>
    bool IsInteractive { get; }

    /// <summary>The run.log file, if any.</summary>
    string? FilePath { get; }

    /// <summary>A timestamped line, e.g. "[10:36:39] [t1/s1] QA PASS (round 1)".</summary>
    void Info(string message);

    /// <summary>Raw command output (git or herdr errors), to the log file only.</summary>
    void Raw(string? text);

    /// <summary>The same log, with a different tag in front of every line.</summary>
    ILog WithTag(string tag);
}
