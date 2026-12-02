using AgentTeam.Agents;
using AgentTeam.Common;
using AgentTeam.Configuration;
using AgentTeam.Infrastructure;
using AgentTeam.Logging;

namespace AgentTeam.Cli;

/// <summary>
/// `team doctor`: checks the tools, then proves the herdr plumbing with your real agents: each distinct
/// agent setup is started in a tab and given a one-line file assignment.
/// </summary>
public sealed class DoctorCommand(TeamServices services) : ICommand
{
    public string Name => "doctor";

    bool _failed;

    void Say(string level, string message)
    {
        Console.WriteLine($"  {level,-5} {message}");
        if (level == "FAIL") _failed = true;
    }

    public async Task<int> ExecuteAsync(IReadOnlyList<string> arguments, CancellationToken ct)
    {
        if (!await CheckToolsAsync(ct)) return ExitCodes.Failure;

        var runDirectory = services.Paths.RunDirectory("doctor");
        if (Directory.Exists(runDirectory)) Directory.Delete(runDirectory, recursive: true);
        foreach (var folder in new[] { "panes", "logs", "state" }) Directory.CreateDirectory(Path.Combine(runDirectory, folder));
        var log = new RunLog(Path.Combine(runDirectory, "run.log"), interactive: false);

        var herdr = new HerdrClient(services.Runner, log);
        if (!await herdr.AnswersAsync(ct))
        {
            Say("FAIL", "herdr does not answer — start herdr and run this from one of its panes");
            return ExitCodes.Failure;
        }
        Say("ok", "herdr answers");
        await services.Git.ExcludeAsync(services.Paths.Repository, TeamServices.ExcludedFromGit, ct);

        var quick = services.Settings with { TurnTimeoutMinutes = 3, Nudges = 1 };   // a one-line job
        var notifier = new Notifier(quick, services.Runner);
        using var workspace = new HerdrWorkspace(herdr, Path.Combine(runDirectory, "panes"), services.Paths.Repository, "team doctor");
        var agents = new AgentSupervisor(quick, herdr, workspace, notifier, runDirectory);
        await CheckAgentsAsync(agents, log, ct);

        if (agents.StatusFieldUnrecognized)
            Say("warn", $"herdr's status field was not recognised; runs still work, on file checks alone (see {log.FilePath})");
        await HerdrWorkspace.CloseAllAsync(herdr, Path.Combine(runDirectory, "panes"), ct);
        foreach (var file in Directory.GetFiles(services.Paths.RepositoryIo, "doctor-*")) File.Delete(file);

        if (_failed)
        {
            Console.WriteLine($"doctor: problems found — details in {log.FilePath} and {runDirectory}/logs/");
            return ExitCodes.Failure;
        }
        Console.WriteLine("doctor: all good");
        if (!agents.StatusFieldUnrecognized) Directory.Delete(runDirectory, recursive: true);
        return ExitCodes.Success;
    }

    async Task<bool> CheckToolsAsync(CancellationToken ct)
    {
        foreach (var tool in new[] { "git", "herdr" })
        {
            if (Executable.Exists(tool)) Say("ok", $"{tool} installed");
            else Say("FAIL", $"{tool} is not installed");
        }
        if (!GitHubClient.IsInstalled) Say("warn", "gh is not installed: PRs will not be opened");
        else if (await services.GitHub.IsLoggedInAsync(ct)) Say("ok", "gh is logged in");
        else Say("warn", "gh is not logged in (gh auth login): PRs will not be opened");
        if (!await services.Git.HasRemoteAsync(services.Paths.Repository, services.Settings.Remote, ct))
            Say("warn", $"no git remote '{services.Settings.Remote}': PRs will not be opened");
        if (services.Settings.TestCommand.Length == 0) Say("warn", "TEST_CMD is empty in config.sh: there is no test gate");
        return !_failed;
    }

    /// <summary>One check per distinct agent setup among the four roles.</summary>
    async Task CheckAgentsAsync(AgentSupervisor agents, ILog log, CancellationToken ct)
    {
        var settings = services.Settings;
        var io = services.Paths.RepositoryIo;
        Directory.CreateDirectory(io);
        var roles = new[] { settings.Planner, settings.Developer, settings.Tester, settings.Reviewer }.Distinct().ToList();
        for (var n = 1; n <= roles.Count; n++)
        {
            var role = roles[n - 1];
            var agent = $"doctor-{n}-{Environment.ProcessId}";
            var answer = Path.Combine(io, $"doctor-{n}.txt");
            var assignment = $"doctor-{n}-task.md";
            await File.WriteAllTextAsync(Path.Combine(io, assignment),
                $"Create the file .team/io/doctor-{n}.txt containing the single word OK. Change nothing else, then stop.\n", ct);

            Console.WriteLine($"  ...   starting {role.Kind} {role.Arguments} — if it shows a prompt in herdr, answer it");
            if (!await agents.EnsureRunningAsync(log, agent, role, services.Paths.Repository, ct))
            {
                Say("FAIL", $"{role.Kind} {role.Arguments} did not start");
                continue;
            }
            Say("ok", $"{role.Kind} started in a new tab");
            if (await agents.RunTurnAsync(log, agent, $".team/io/{assignment}", TurnChecks.FileWritten(answer), ct))
                Say("ok", $"{role.Kind} took a file assignment and wrote its answer");
            else
                Say("FAIL", $"{role.Kind} did not complete a file assignment");
        }
    }
}
