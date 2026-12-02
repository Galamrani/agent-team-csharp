// team — run a planner / dev / QA / reviewer agent team on a task board, inside herdr.
// Started by .team/bin/team, which builds this project and sets TEAM_DIR.
//
// Layout (each folder depends only on the ones above it):
//   Common, Logging     shared helpers
//   Configuration       config.sh, paths
//   Board, Planning     tasks.json, plan.json
//   Infrastructure      git, herdr, gh, processes
//   Agents              tabs, turns, checks, assignments
//   Pipeline            the stages of one task run
//   Cli                 the commands
using AgentTeam;
using AgentTeam.Cli;
using AgentTeam.Common;

using var cancellation = new CancellationTokenSource();
Console.CancelKeyPress += (_, e) =>
{
    e.Cancel = true;   // stop cleanly instead of being killed mid-write
    cancellation.Cancel();
};

try
{
    var teamDirectory = Environment.GetEnvironmentVariable("TEAM_DIR")
        ?? throw new TeamException("TEAM_DIR is not set; start the orchestrator with .team/bin/team");

    var name = args.Length > 0 ? args[0] : "board";
    if (name is "help" or "-h" or "--help") return PrintHelp();

    var services = await TeamServices.CreateAsync(teamDirectory, cancellation.Token);
    var commands = Commands(services);
    var command = commands.FirstOrDefault(c => c.Name == name || (name == "status" && c.Name == "board"))
        ?? throw new TeamException($"unknown command '{name}' (try: team help)");
    return await command.ExecuteAsync(args.Skip(1).ToArray(), cancellation.Token);
}
catch (TeamException e)
{
    Console.WriteLine($"[{DateTime.Now:HH:mm:ss}] ERROR: {e.Message}");
    return ExitCodes.Failure;
}
catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
{
    await Console.Error.WriteLineAsync("\nteam: stopped (agents keep running in herdr; run the same command again to continue)");
    return ExitCodes.Cancelled;
}

static ICommand[] Commands(TeamServices services) =>
[
    new BoardCommand(services.Board),
    new AddCommand(services.Board),
    new RunCommand(services),
    new CleanCommand(services),
    new DoctorCommand(services),
];

// Help works anywhere, even outside a repository, so it does not build the services.
static int PrintHelp()
{
    Console.WriteLine("""
        team board                 show the board
        team add "title" ["desc"]  add a task
        team run [ID] [--yes]      run the next todo task (or task ID) through the whole pipeline
        team run --all [--yes]     run every todo task, one after another
        team clean ID [--reset]    close its herdr workspace and remove its worktrees
        team doctor                one-minute check against your real herdr and agents
        """);
    return ExitCodes.Success;
}
