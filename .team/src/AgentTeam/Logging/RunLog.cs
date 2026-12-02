namespace AgentTeam.Logging;

/// <summary>Writes to the terminal and to a task's run.log. Safe to use from parallel subtasks.</summary>
public sealed class RunLog : ILog
{
    readonly Sink _sink;
    readonly string _tag;

    public RunLog(string? filePath = null, bool interactive = true) : this(new Sink(filePath, interactive), "") { }

    RunLog(Sink sink, string tag) => (_sink, _tag) = (sink, tag);

    public bool IsInteractive => _sink.Interactive;
    public string? FilePath => _sink.FilePath;

    public void Info(string message)
    {
        var tag = _tag.Length == 0 ? "" : $" [{_tag}]";
        _sink.Line($"[{DateTime.Now:HH:mm:ss}]{tag} {message}");
    }

    public void Raw(string? text)
    {
        if (!string.IsNullOrWhiteSpace(text)) _sink.FileOnly(text.EndsWith('\n') ? text : text + "\n");
    }

    public ILog WithTag(string tag) => new RunLog(_sink, tag);

    /// <summary>The shared destination of all tagged views of one log.</summary>
    sealed class Sink(string? filePath, bool interactive)
    {
        readonly object _gate = new();
        public string? FilePath { get; } = filePath;
        public bool Interactive { get; } = interactive;

        public void Line(string line)
        {
            lock (_gate)
            {
                if (Interactive) Console.WriteLine(line);
                if (FilePath is not null) File.AppendAllText(FilePath, line + "\n");
            }
        }

        public void FileOnly(string text)
        {
            if (FilePath is null) return;
            lock (_gate) File.AppendAllText(FilePath, text);
        }
    }
}
