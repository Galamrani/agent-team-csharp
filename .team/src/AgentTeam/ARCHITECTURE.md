# How the orchestrator is built

A small C# console app. `.team/bin/team` builds it (into a cache folder outside the
repo) and starts it. No NuGet packages: only the .NET base library.

## Folders

Each folder uses only the folders above it, never the ones below.

| Folder | What it holds |
|---|---|
| `Common/` | `TeamException`, exit codes, text helpers, the JSON style |
| `Logging/` | `ILog` and `RunLog`: timestamped lines to the terminal and `run.log` |
| `Configuration/` | `TeamSettings` (typed `config.sh`), `ConfigShLoader`, `TeamPaths` (every path outside a worktree) |
| `Board/` | `tasks.json`: models, the `TaskState` and `SubtaskState` enums, `BoardStore` |
| `Planning/` | `plan.json`: the `Plan` record and `PlanReader`, which validates it |
| `Infrastructure/` | External programs: `ProcessRunner`, `GitClient`, `HerdrClient`, `GitHubClient` |
| `Agents/` | Agent names, the handoff protocol, assignments, herdr tabs, `AgentSupervisor` (turns), `TurnChecks` |
| `Pipeline/` | One task run: `TaskPipeline` and its stages |
| `Cli/` | The commands: `board`, `add`, `run`, `clean`, `doctor` |

`Program.cs` parses the command line and handles Ctrl+C. `TeamServices.cs` is the
composition root: it creates the shared objects once, by hand, without a DI container.

## The pipeline

`TaskPipeline.ExecuteAsync` reads top to bottom like the diagram in `.team/flow/`:

1. `PlanningStage`: the planner writes `plan.json`; you approve it.
2. `SubtaskScheduler`: waves of subtasks, each through `DevQaLoop`, then merged.
3. `ReviewStage`: tests on the merged branch, then the reviewer, with fixes through `DevQaLoop`.
4. `PullRequestPublisher`: push and `gh pr create`.

`DevQaLoop` is the core: developer turn, the orchestrator's own test run (`TestGate`),
then the tester's turn, repeated until PASS or `MAX_QA_ROUNDS`.

## Rules the code follows

- **Files and git decide, never the agent's words.** A turn is finished only when a
  `TurnCheck` says so. A check returns `null` when done, or one sentence saying what is
  missing, and that sentence is sent back to the agent as the nudge.
- **All file names live in one place.** `IoFiles` for files inside a worktree's
  `.team/io/`, `TeamPaths` for everything else, `AgentNames` for agent and tab names.
- **Async all the way.** Everything that runs a program or waits is `async` and takes
  a `CancellationToken`. Ctrl+C cancels it, and `ProcessRunner` kills the running
  child process.
- **Parallel-safe state.** Subtasks run at the same time, so `BoardStore` and
  `RunLog` lock, and the board is written atomically (write to a temp file, then move).
- **Expected failures are `TeamException`.** They are printed as `ERROR: ...` with
  exit code 1. Anything else is a bug and shows a stack trace.
- **Strict build.** Nullable reference types, the "Recommended" .NET analyzers, and
  warnings as errors.

## Testing

`.team/test/selftest.sh` runs every command end to end against a fake herdr and a
fake gh, with 55 checks. Run it after any change. `IProcessRunner` is an interface, so
unit tests can replace git, herdr and gh. That needs an xUnit project, which needs
NuGet, so none is included yet.
