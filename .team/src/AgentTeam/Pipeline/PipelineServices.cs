using AgentTeam.Agents;
using AgentTeam.Board;
using AgentTeam.Configuration;
using AgentTeam.Infrastructure;

namespace AgentTeam.Pipeline;

/// <summary>Everything the stages of one task run share. Created once per run by <see cref="Create"/>.</summary>
public sealed class PipelineServices : IDisposable
{
    public required HerdrWorkspace Workspace { get; init; }
    public required TeamServices Team { get; init; }
    public required TaskRun Run { get; init; }
    public required AgentSupervisor Agents { get; init; }
    public required Notifier Notifier { get; init; }
    public required AssignmentWriter Assignments { get; init; }
    public required TurnChecks Checks { get; init; }
    public required Worktrees Worktrees { get; init; }
    public required TestGate Gate { get; init; }

    public TeamSettings Settings => Team.Settings;
    public BoardStore Board => Team.Board;
    public GitClient Git => Team.Git;

    public void Dispose() => Workspace.Dispose();

    public static PipelineServices Create(TeamServices team, TaskRun run)
    {
        var herdr = new HerdrClient(team.Runner, run.Log);
        var notifier = new Notifier(team.Settings, team.Runner);
        var workspace = new HerdrWorkspace(herdr, run.PanesDirectory, run.IntegrationWorktree, $"team {run.Slug}");
        return new PipelineServices
        {
            Team = team,
            Run = run,
            Workspace = workspace,
            Agents = new AgentSupervisor(team.Settings, herdr, workspace, notifier, run.RunDirectory),
            Notifier = notifier,
            Assignments = new AssignmentWriter(team.Paths),
            Checks = new TurnChecks(team.Git),
            Worktrees = new Worktrees(team, run),
            Gate = new TestGate(team.Settings, team.Runner),
        };
    }
}
