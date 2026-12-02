using AgentTeam.Configuration;

namespace AgentTeam.Agents;

/// <summary>
/// Writes an agent's assignment for one turn: its role file, then this turn's instructions.
/// The agent is then told to read that file, so its identity comes with every turn.
/// </summary>
public sealed class AssignmentWriter(TeamPaths paths)
{
    public const string GuidelinesLine = "Project guidelines (read them first): .team/io/GUIDELINES.md";

    public void Write(AgentRole role, string worktree, string fileName, IEnumerable<string> instructions)
    {
        var roleText = File.ReadAllText(paths.RoleFile(role.ToString().ToLowerInvariant()));
        var content = roleText
            + "\n\n---\n\n# Your assignment\n\n"
            + string.Join("\n", instructions)
            + "\n" + GuidelinesLine + "\n";
        File.WriteAllText(Path.Combine(TeamPaths.WorktreeIo(worktree), fileName), content);
    }
}
