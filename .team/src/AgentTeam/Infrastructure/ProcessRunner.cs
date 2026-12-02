using System.ComponentModel;
using System.Diagnostics;

namespace AgentTeam.Infrastructure;

public sealed record ProcessResult(int ExitCode, string StandardOutput, string StandardError)
{
    public bool Succeeded => ExitCode == 0;

    public IReadOnlyList<string> OutputLines => StandardOutput.Split('\n', StringSplitOptions.RemoveEmptyEntries);
}

/// <summary>Runs external programs. An interface, so tests can replace git, herdr and gh.</summary>
public interface IProcessRunner
{
    Task<ProcessResult> RunAsync(string program, IEnumerable<string> arguments, string? workingDirectory = null,
                                 CancellationToken cancellationToken = default);
}

public sealed class ProcessRunner : IProcessRunner
{
    public async Task<ProcessResult> RunAsync(string program, IEnumerable<string> arguments, string? workingDirectory = null,
                                              CancellationToken cancellationToken = default)
    {
        var startInfo = new ProcessStartInfo(program)
        {
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        if (workingDirectory is not null) startInfo.WorkingDirectory = workingDirectory;
        foreach (var argument in arguments) startInfo.ArgumentList.Add(argument);   // passed as is, no shell quoting

        using var process = new Process { StartInfo = startInfo };
        try
        {
            process.Start();
        }
        catch (Win32Exception e)
        {
            return new ProcessResult(127, "", $"{program}: {e.Message}");   // 127: the shell's "command not found"
        }
        process.StandardInput.Close();
        var output = process.StandardOutput.ReadToEndAsync(cancellationToken);
        var error = process.StandardError.ReadToEndAsync(cancellationToken);
        try
        {
            await process.WaitForExitAsync(cancellationToken);
        }
        catch (OperationCanceledException)
        {
            try { process.Kill(entireProcessTree: true); } catch (InvalidOperationException) { /* already exited */ }
            throw;
        }
        return new ProcessResult(process.ExitCode, await output, await error);
    }
}

public static class Executable
{
    /// <summary>True when the command is on the PATH.</summary>
    public static bool Exists(string command) =>
        (Environment.GetEnvironmentVariable("PATH") ?? "")
            .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries)
            .Any(directory => File.Exists(Path.Combine(directory, command)));
}

public static class ShellScript
{
    /// <summary>Runs a shell command line (your TEST_CMD, SETUP_CMD) in a directory, all output into a file.</summary>
    public static async Task<bool> RunAsync(IProcessRunner runner, string command, string workingDirectory, string outputFile,
                                            CancellationToken cancellationToken)
    {
        var result = await runner.RunAsync("bash", ["-c", "bash -c \"$1\" >\"$2\" 2>&1", "team", command, outputFile],
                                           workingDirectory, cancellationToken);
        return result.Succeeded;
    }
}
