# Agent Team v2: architecture (Ports & Adapters)

> This is a close look at **option B** from [PLAN.md](PLAN.md). It covers what each part is, why we need it, and how the main flows move through the parts. It's a working document: we refine it until the structure is settled, and only then write code.
>
> **Diagrams.** The diagrams are Mermaid. They render on GitHub, in JetBrains IDEs, and in VS Code with the *Markdown Preview Mermaid Support* extension. The big picture is also drawn in plain text (§1) so it can be read anywhere.

**Contents**
1. [The idea in one picture](#1-the-idea-in-one-picture)
2. [Why ports: turning one dependency around](#2-why-ports-turning-one-dependency-around)
3. [The parts: what each one is and why we need it](#3-the-parts-what-each-one-is-and-why-we-need-it)
4. [Who may talk to whom](#4-who-may-talk-to-whom)
5. [Flows](#5-flows)
6. [Code layout](#6-code-layout)
7. [Errors and outcomes](#7-errors-and-outcomes)
8. [Open questions about this design](#8-open-questions-about-this-design)

---

## 1. The idea in one picture

The system has an **inside** and an **outside**.

- **Inside** is the *core*: the rules of the team. It covers the plan, the dev ⇄ QA loop, the review, and when to call you.
- **Outside** is everything the core can't control: you, the task board, herdr, git, GitHub, bash.

The core never talks to the outside directly. For each thing it needs, it defines a small interface, called a **port**. A small class, called an **adapter**, implements that port for one technology. To replace a technology, you write a new adapter. The core doesn't change.

```
  you:  team run T1 --yes
          │
┌─ FRONTEND · AgentTeam.Cli ──────────────────────────────────────────────────────
│  parse args · print progress · ask "approve plan? [y/N]" · ring the bell
└─────────┬───────────────────────────────────────────────────────────────────────
          │ calls TeamApi
┌─────────▼─ CORE · AgentTeam.Core ───────────────────────────────────────────────
│  API       TeamApi: Board · Add · Run · Clean · Doctor        ← the only way in
│  Workflow  TaskRunner: Planning → Build (Dev ⇄ QA waves) → Review → Publish
│  Agents    one turn = assignment file → prompt → check (files + git) → nudge
│  Domain    TaskItem · Plan · RunState · Waves · Outcome         (pure, no I/O)
│  Ports     ITaskBoard  IAgentRuntime  ISourceControl  ICodeHost  IShell  IRunStore  IOperator
└─────────▲───────────────────────────────────────────────────────────────────────
          │ implement the ports   (dependencies point INTO the core)
┌─────────┴─ ADAPTERS · AgentTeam.Adapters ───────────────────────────────────────
│  ITaskBoard      ◄ JsonFileBoard      tasks.json               ← your "DB"   later: Jira
│  IAgentRuntime   ◄ HerdrRuntime       herdr CLI                              later: tmux
│  ISourceControl  ◄ GitSourceControl   git worktrees, merge, push
│  ICodeHost       ◄ GitHubCli          gh pr create                           later: GitLab
│  IShell          ◄ BashShell          TEST_CMD, SETUP_CMD
│  IRunStore       ◄ FileRunStore       .team/runs/<task>/
│  IOperator       ◄ ConsoleOperator    (lives in the Cli: the frontend reaches the human)
└─────────────────────────────────────────────────────────────────────────────────
```

The same picture, rendered:

```mermaid
flowchart TB
    you(["You, in a herdr pane"])

    subgraph FRONT["FRONTEND · AgentTeam.Cli"]
        cli["Commands<br/>board · add · run · clean · doctor"]
        cop["ConsoleOperator<br/>progress · y/N · bell"]
    end

    subgraph CORE["CORE · AgentTeam.Core"]
        api["API · TeamApi<br/>the only way in"]
        wf["Workflow<br/>TaskRunner + stages"]
        ag["Agents<br/>the turn protocol"]
        dom["Domain<br/>pure rules and data"]
        subgraph PORTS["PORTS · interfaces owned by the core"]
            pBoard["ITaskBoard"]
            pStore["IRunStore"]
            pRun["IAgentRuntime"]
            pScm["ISourceControl"]
            pHost["ICodeHost"]
            pShell["IShell"]
            pOp["IOperator"]
        end
    end

    subgraph ADAPT["ADAPTERS · AgentTeam.Adapters"]
        aBoard["JsonFileBoard"]
        aStore["FileRunStore"]
        aRun["HerdrRuntime"]
        aScm["GitSourceControl"]
        aHost["GitHubCli"]
        aShell["BashShell"]
    end

    subgraph WORLD["OUTSIDE WORLD"]
        wTasks[("tasks.json")]
        wRuns[(".team/runs/")]
        wHerdr["herdr"]
        wGit["git"]
        wGh["GitHub via gh"]
        wBash["bash"]
    end

    you --> cli
    cli --> api
    api --> wf
    wf --> ag
    wf -.-> dom
    ag -.-> dom
    wf --> PORTS
    ag --> PORTS
    cop -. implements .- pOp
    pBoard -.- aBoard --> wTasks
    pStore -.- aStore --> wRuns
    pRun -.- aRun --> wHerdr
    pScm -.- aScm --> wGit
    pHost -.- aHost --> wGh
    pShell -.- aShell --> wBash

    classDef fe fill:#fff4e5,stroke:#d9822b,color:#111
    classDef core fill:#e8f0fe,stroke:#4a6fd8,color:#111
    classDef port fill:#f3e8fd,stroke:#8e44ad,color:#111
    classDef adapter fill:#f1f3f4,stroke:#777,color:#111
    classDef world fill:#ffffff,stroke:#999,color:#111,stroke-dasharray: 4 3
    class you,cli,cop fe
    class api,wf,ag,dom core
    class pBoard,pStore,pRun,pScm,pHost,pShell,pOp port
    class aBoard,aStore,aRun,aScm,aHost,aShell adapter
    class wTasks,wRuns,wHerdr,wGit,wGh,wBash world
```
*Dotted line between a port and a class: that class implements the port.*

**Words used in this document**

| Word | Meaning here |
|---|---|
| **Core** | The inside: our rules. It has no I/O of its own and references no other project. |
| **Port** | An interface the core defines for something it needs from outside, e.g. `ITaskBoard`, "a place where tasks live". |
| **Adapter** | A class that implements a port with one technology, e.g. `JsonFileBoard`, "tasks live in tasks.json". |
| **Driving side** | The side that starts an action by calling the core: you, through the CLI. |
| **Driven side** | What the core calls to get work done: the board, herdr, git, gh, bash, and also you when it needs an answer. |
| **Composition root** | The one place that chooses the adapters and plugs them into the core. |

"Hexagonal" is just the traditional name. The shape doesn't matter. What matters is the split between *inside* and *outside*.

---

## 2. Why ports: turning one dependency around

This one move is what makes everything else work. In v1 the logic depends on the tool. In v2 the tool depends on the logic's interface.

```mermaid
flowchart TB
    subgraph V1["v1: the logic depends on herdr"]
        direction LR
        s1["AgentSupervisor<br/>(logic)"] -->|"new HerdrClient(...)<br/>knows 'idle', 'blocked', tabs"| h1["HerdrClient<br/>(herdr details)"]
    end
    subgraph V2["v2: both depend on the port"]
        direction LR
        s2["FileHandoffAgents<br/>(logic)"] -->|"calls"| p2{{"IAgentRuntime<br/>(port, owned by Core)"}}
        h2["HerdrRuntime<br/>(adapter)"] -->|"implements"| p2
    end
    V1 ~~~ V2
    classDef core fill:#e8f0fe,stroke:#4a6fd8,color:#111
    classDef port fill:#f3e8fd,stroke:#8e44ad,color:#111
    classDef adapter fill:#f1f3f4,stroke:#777,color:#111
    class s1,s2 core
    class p2 port
    class h1,h2 adapter
```

What turning it around gets us:

1. **Replace.** A `TmuxRuntime` that implements `IAgentRuntime` plugs into the same place. The logic doesn't change.
2. **Fake.** A test hands the logic a `ScriptedRuntime` and checks the whole dev ⇄ QA loop in milliseconds, with no herdr, no agents and no waiting.
3. **Read.** The logic says what it wants in its own words ("send this agent a message and wait until it stops"), not in herdr's words (`agent wait --until idle --until done --timeout 60000`).

---

## 3. The parts: what each one is and why we need it

### 3.0 Overview

| Part | Lives in | In one line | Why we need it | In v1 this was |
|---|---|---|---|---|
| **Frontend** | `Cli/Commands`, `Cli/ConsoleOperator` | How you talk to the system | Change or add UIs without touching the logic | `Cli/`, plus `Console` calls spread through the pipeline |
| **Composition root** | `Cli/Composition.cs` | Builds everything at startup | Only one file knows the concrete classes | `TeamServices`, `PipelineServices.Create`, and `new HerdrClient` in 3 places |
| **API** | `Core/Api` | The list of things the system can do | One way into the core, so the logic doesn't live in commands | Logic inside the `Cli/` commands |
| **Workflow** | `Core/Workflow` | The pipeline itself | This *is* the product, and it must be readable and testable | `Pipeline/` |
| **Agents** | `Core/Agents` | How we talk to one agent | Keeps the file protocol out of the workflow | `Agents/`, plus `IoFiles` in every stage |
| **Domain** | `Core/Domain` | Shared words and pure rules | Rules you can test with no setup | `Board/`, `Planning/`, `Common/` |
| **Ports** | `Core/Ports` | What the core needs from outside | The points where a technology can be swapped | Only `IProcessRunner` |
| **Adapters** | `Adapters/<Port>.<Tech>` | One technology each | Can be replaced and faked | `Infrastructure/`, `Board/`, `Configuration/` |

The cards below all use the same layout: **What**, **Why we need it**, **Knows / Doesn't know**, **Shape**. "Shape" is a C# sketch that we refine in Phase 1.

---

### 3.1 Frontend: `AgentTeam.Cli`

**What.** The `team` command. Each command does three things: parse the arguments, call `TeamApi`, print the result and choose the exit code. Next to the commands sits `ConsoleOperator`, which implements the `IOperator` port for a terminal. It prints timestamped progress lines, asks the plan question (`[y/N]`), rings the bell, and runs `NOTIFY_CMD`.

**Why we need it.** Today the pipeline itself calls `Console.ReadLine()` to ask about the plan (v1 problem #2). So the logic *is* the terminal UI, and a second UI would mean editing the logic. With a separate frontend, a web page or a herdr sidebar is just another frontend. It calls the same `TeamApi` and implements `IOperator` in its own way: a button instead of `[y/N]`, a toast instead of the bell.

**Where herdr fits.** You still *watch* and *answer* the agents in herdr tabs, and that doesn't change. herdr is your window onto the **agents**. The CLI is your window onto the **orchestrator**. In the code, herdr is something the core drives, so it sits behind a port (§3.8.3).

**Knows:** argument syntax, how output looks, exit codes, the terminal.
**Doesn't know:** herdr, git, tasks.json, the order of the pipeline.

**Shape**
```csharp
interface ICommand { string Name { get; } Task<int> ExecuteAsync(IReadOnlyList<string> args, CancellationToken ct); }

// RunCommand, roughly all of it:
var request = RunRequest.Parse(args);                 // "T1 --yes --all" → (TaskId: "T1", All: true, Approved: true)
var result  = await api.RunAsync(request, ct);
Print(result);
return result.AnyBlockedOrFailed ? ExitCodes.Failure : ExitCodes.Success;
```
**Rule:** a command is parse → call → print, about 20–40 lines. If a command needs an `if` about tasks, that logic belongs in `TeamApi`.

---

### 3.2 Composition root: `Cli/Composition.cs`

**What.** Startup code that runs once per `team` command:
1. Loads `config.sh`.
2. Creates one adapter per port, choosing it by `BOARD` / `RUNTIME` / `CODE_HOST`.
3. Hands the adapters to `TeamApi`.

**Why we need it.** *Something* has to know the concrete classes. If one file does, a swap is a one-line change. Without it, `new HerdrClient(...)` spreads around: v1 has it in 3 places. We use no DI container. Plain `new` keeps the tool free of NuGet packages and keeps the wiring visible.

**Knows:** every concrete adapter class and every config key that selects one.
**Doesn't know:** any rules. There are no `if`s about tasks here.

**Shape**
```csharp
public static async Task<TeamApi> BuildAsync(string teamDir, CancellationToken ct)
{
    var config   = await ConfigSh.LoadAsync(Path.Combine(teamDir, "config.sh"), ct);  // every variable config.sh sets
    var settings = ConfigSh.ToSettings(config);                                       // typed: Project, Roles, Limits, Gates
    var human    = new ConsoleOperator(settings.Gates.NotifyCommand);
    var runs     = new FileRunStore(Path.Combine(teamDir, "runs"));

    ITaskBoard board = config.Get("BOARD", "json") switch
    {
        "json"    => new JsonFileBoard(Path.Combine(teamDir, "tasks.json")),
        var other => throw new TeamException($"unknown BOARD '{other}' in config.sh"),
    };
    IAgentRuntime runtime = config.Get("RUNTIME", "herdr") switch
    {
        "herdr"   => new HerdrRuntime(runs.Root, settings.Herdr, human),
        var other => throw new TeamException($"unknown RUNTIME '{other}' in config.sh"),
    };
    var git  = await GitSourceControl.OpenAsync(teamDir, settings.Project.WorktreeRoot, ct);
    var host = new GitHubCli(settings.Gates.Remote);

    return new TeamApi(settings, board, runs, runtime, git, host, new BashShell(), human);
}
```
Composition provides **only the ports**. `TeamApi` builds the core's own objects itself: the stages, `FileHandoffAgents`, `TaskRunner`. So the composition stays short, and the core's inner structure stays private.

---

### 3.3 API: `Core/Api/TeamApi`

**What.** The use cases, meaning the full list of things the system can do: **Board, Add, Run, Clean, Doctor**. They take plain requests in and give plain results back. They never print anything.

**Why we need it.**
- **One way in.** Every frontend calls the same five methods, so no frontend repeats any logic. v1 problem #9 was exactly that: picking the next task, computing ids, the clean steps and the doctor checks all lived inside the commands.
- **A home for rules about the *request*,** as opposed to rules about the pipeline:
  - With no ID, take the next todo task by priority.
  - `--all` repeats.
  - Check the tools first.
  - A task with a PR doesn't run again.
  - Keep `.team/io/` and `.team/runs/` out of git.

**Knows:** the use cases, which workflow to start, and the ports. Simple use cases like Board and Add go straight to `ITaskBoard`.
**Doesn't know:** the console, herdr, any file format.

**Shape**
```csharp
public sealed class TeamApi            // a class, not an interface: there is only one core
{
    public Task<IReadOnlyList<TaskView>> BoardAsync(CancellationToken ct);
    public Task<TaskView>    AddAsync(string title, string? description, CancellationToken ct);
    public Task<RunResult>   RunAsync(RunRequest request, CancellationToken ct);     // TaskId?, All, Approved
    public Task<CleanResult> CleanAsync(string taskId, bool reset, CancellationToken ct);
    public Task<DoctorReport> DoctorAsync(CancellationToken ct);
}
```
The results are data: `TaskView` (id, title, status, PR, subtasks), `RunResult` (one `Outcome` per task that ran), `CleanResult`, and `DoctorReport` (a list of `ok` / `warn` / `FAIL` lines). The frontend decides how they look.

---

### 3.4 Workflow: `Core/Workflow`

**What.** The pipeline:
- `TaskRunner`
- the stages: `PlanningStage`, `ApprovalStep`, `BuildStage`, `DevQaLoop`, `ReviewStage`, `PublishStage`
- the helpers:
  - `TestGate` runs `TEST_CMD` through `IShell`.
  - `Run` is the context of one run: the task, its `RunState` and its log. `run.SaveAsync()` saves the state *and* updates the board.
  - `RunLog` writes timestamped, tagged lines.

**Why we need it.** This is the product: the order of the steps, the loops, the limits, and when to stop and call you. As its own module, it talks only in domain words (plan, verdict, merge) and through ports. That means:
- It reads like `flow/1-pipeline.md`.
- You can test it without herdr, git or agents (§5.14).
- Nothing in it changes when a technology changes.

**Knows:** the order of the stages, the limits (`MAX_QA_ROUNDS`, `MAX_REVIEW_ROUNDS`, `MAX_PARALLEL`), when to alert you, what to save and when.
**Doesn't know:** `.team/io` file names, herdr, git flags, JSON.

**Each stage's constructor lists exactly what it uses.** v1 had one shared service bag (problem #1):

| Class | Uses |
|---|---|
| `TaskRunner` | the stages below, `IRunStore`, `ITaskBoard` (through `Run`) |
| `PlanningStage` | `IAgentTeam`, `IOperator` |
| `ApprovalStep` | `IOperator` |
| `BuildStage` | `ISourceControl`, `IShell` (for `SETUP_CMD`), `DevQaLoop`, `IOperator` |
| `DevQaLoop` | `IAgentTeam`, `TestGate`, `IOperator` |
| `ReviewStage` | `IAgentTeam`, `TestGate`, `DevQaLoop`, `IOperator` |
| `PublishStage` | `ISourceControl`, `ICodeHost` |
| `TestGate` | `IShell` |

**Shape** (`TaskRunner`, in full)
```csharp
public async Task<Outcome> RunAsync(TaskItem task, bool approved, CancellationToken ct)
{
    var run = await Run.OpenAsync(task, runs, board, ct);      // RunState from runs/<t>/state.json
    if (run.Stage == Stage.Done)       return Outcome.Done($"{task.Id} already has a PR: {run.PullRequest}");
    if (run.Stage == Stage.Publishing) return await publish.RunAsync(run, ct);     // only push + PR are retried

    Outcome o;
    if (!(o = await planning.RunAsync(run, ct)).IsDone)           return o;   // Blocked: planner failed or has questions
    if (!(o = await approval.RunAsync(run, approved, ct)).IsDone) return o;   // Paused: waiting for your OK
    if (!(o = await build.RunAsync(run, ct)).IsDone)              return o;   // Blocked: a subtask did not pass
    if (!(o = await review.RunAsync(run, ct)).IsDone)             return o;   // Blocked: not approved in time
    return await publish.RunAsync(run, ct);
}
```
Every stage skips the work that `RunState` already records as finished. That's why running a task again resumes it (§5.9).

---

### 3.5 Agents: `Core/Agents`

**What.** How we talk to one agent: the **turn protocol**. The workflow sees `IAgentTeam`, which has one method per kind of turn, and each returns a *typed* answer. `FileHandoffAgents` implements it. For each turn it:
1. Writes the assignment file: the role file, the assignment and the guidelines line.
2. Starts the agent if needed, and sends the one-line prompt through `IAgentRuntime`.
3. When the agent stops, runs the **turn check**, where files and git decide whether the turn is finished.
4. Nudges with the missing sentence, up to `NUDGES` times.
5. Parses the first line (`STATUS:` or `VERDICT:`, markdown decoration allowed).
6. Copies the note or report to the run folder.
7. Discards whatever a read-only role (planner, QA, reviewer) changed.

**Why we need it.** In v1, the file protocol leaks into every stage: 75 `IoFiles.` references, plus first-line comparisons in `DevQaLoop` and `ReviewStage` (problem #7). Here the split is:
- The workflow says **what**: "develop s1, and here is QA's report".
- It gets back a **typed answer**: `Done`, `Blocked(reason)`, `Pass`, `Fail(report)` or `Approve(pr)`.
- File names, `STATUS:` / `VERDICT:` lines, nudge wording and spec wording live only here.

If you later want agents to answer in JSON, or to drive them through an SDK, only this module changes.

**Why it's in the core and not an adapter.** The protocol is *our policy*: "files and git decide, never the agent's words". It's the same for every runtime. The swappable outside thing sits underneath it: `IAgentRuntime` (herdr). The interface `IAgentTeam` still matters, because workflow tests replace it with a scripted fake (§5.14).

**Knows:** the io file names, the role files, the first-line protocol, the turn checks, the nudges, and how to turn a `Spec` or `Feedback` into markdown.
**Doesn't know:** herdr commands, the pipeline order, limits other than `NUDGES`.

**Shape** (pseudo-C#: `A | B` means "one of these cases", written as a small sealed record hierarchy)
```csharp
interface IAgentTeam
{
    Task<PlanTurn>   PlanAsync(PlanJob job, CancellationToken ct);
    Task<DevTurn>    DevelopAsync(DevJob job, int round, Feedback? feedback, CancellationToken ct);
    Task<QaTurn>     TestAsync(DevJob job, int round, CancellationToken ct);
    Task<ReviewTurn> ReviewAsync(ReviewJob job, int round, CancellationToken ct);
    Task<bool>       ProbeAsync(RoleSetup setup, CancellationToken ct);      // `team doctor`
}

// What the workflow hands over: typed. This module turns it into .team/io files.
record DevJob(string Name, string AgentSuffix, IWorktree Worktree, Spec Spec, string DiffBase, string? MustContain);
Spec     = Subtask(PlannedSubtask) | MergeConflict(string subtaskId, string branch)
         | IntegrationTestsFailed(string output) | ReviewFix(Report review)
Feedback = TestsFailed(string output) | QaFailed(Report report)

// What comes back: typed. The workflow never reads a first line.
PlanTurn   = Planned(Plan) | NeedsAnswers(string questions) | Failed(string why)
DevTurn    = Done | Blocked(string reason) | Failed(string why)
QaTurn     = Pass | Fail(Report report) | Failed(string why)
ReviewTurn = Approve(string prTitle, string prBody) | Changes(Report report) | Failed(string why)
```

---

### 3.6 Domain: `Core/Domain`

**What.** The shared words and the pure rules:
- `TaskItem`, `TaskProgress`, `TaskStatus`
- `Plan`, `PlannedSubtask`, `PlanValidator`
- `RunState` and `Stage`
- `Waves`
- `Names`
- `Outcome`

**Why we need it.**
- **Rules you can test in milliseconds with no setup.** For example: is this plan valid, which subtasks are ready, what status does the board show for this stage, what is the slug of `PROJ-12`.
- **One meaning per word.** "Subtask merged" means the same thing in every module.

In v1 these classes also carry JSON attributes (problem #4), and `PlanReader` reads files itself.

**Knows:** nothing outside itself. There's no `async` and no I/O in this folder.

**Shape** (examples)
```csharp
IReadOnlyList<string> Waves.Next(IReadOnlyList<SubtaskState> subtasks, int maxParallel); // ready = todo + deps merged
PlanCheck             PlanValidator.Check(string json, int maxSubtasks);                 // a Plan, or the nudge sentence
TaskStatus            RunState.BoardStatus;     // Blocked → blocked; else Planning → planning … Done → pr_open
string                Names.Slug("T1");         // "t1"
string                Names.Developer("t1", "s1");     // "dev-t1-s1"
string                Names.SubtaskBranch("t1", "s1"); // "team/t1-s1"
```

---

### 3.7 Ports: `Core/Ports`

**What.** The interfaces for every outside system. They belong to the **core**: the core states what it needs, in its own words, and adapters fit that.

**Why we need them.** They're the reason the modularity works. Two rules keep them useful:
1. **A port is named after its role, not its technology.** `ITaskBoard`, not `IJsonFile`. `IAgentRuntime`, not `IHerdr`.
2. **A port speaks domain types.** It takes and returns `TaskItem` and `TaskProgress`, never JSON nodes or Jira issues. That's why the Jira swap is one new file.

**The two kinds of port.**
- The **driving** port is how the world calls us. That's `TeamApi` (§3.3).
- The **driven** ports are how we call the world. There are seven, listed below.
- `IOperator` is a driven port that the *frontend* implements. To the core, you are an outside system too: one it sometimes has to ask a question.

| Port | The core needs to… | Methods | Adapter today | Possible later |
|---|---|---|---|---|
| `ITaskBoard` | read tasks, show progress to people | 4 | `JsonFileBoard` | Jira, Linear, GitHub Issues |
| `IRunStore` | remember where a run stands, keep reports | 2 (+ `IRunFolder`) | `FileRunStore` | a database (unlikely) |
| `IAgentRuntime` | start an agent, send a message, wait | 4 | `HerdrRuntime` | tmux, headless CLI, cloud |
| `ISourceControl` | isolated workspaces, commit checks, merge, push | 6 (+ `IWorktree`) | `GitSourceControl` | (git stays; still faked in tests) |
| `ICodeHost` | open a pull request | 2 | `GitHubCli` | GitLab, Bitbucket |
| `IShell` | run your `TEST_CMD` / `SETUP_CMD` | 1 | `BashShell` | PowerShell |
| `IOperator` | show progress, alert you, ask you | 3 | `ConsoleOperator` (Cli) | web UI, herdr sidebar |

---

### 3.8 Adapters: one technology each

Every adapter has its own folder, named `Adapters/<Port>.<Technology>/`, and exposes **one public class**. Everything else in the folder is `internal`. Adapters never use each other. They may share small helpers from `Adapters/Shared/`, such as the process runner.

#### 3.8.1 Board, your "DB": `ITaskBoard` → `JsonFileBoard`

**Why a port.** Tasks may live in tasks.json today and in Jira, Linear or GitHub Issues tomorrow. The core needs exactly four things from any of them: list, find, add, save progress.

**The board is not the run's memory.** The core *reads* a task once, at the start of a run. After that it only *writes* to the board: a copy of the progress, made from `RunState`. It never asks the board what to do next. So a slow, remote board with its own status names never sits in the scheduling loop (v1 problem #5).

**The adapter hides:**
- the JSON format (snake_case keys, status names)
- keeping fields it doesn't know
- atomic writes and the lock for parallel saves
- the id rule (`T<highest+1>`) and the default priority

Jira would choose its own keys (`PROJ-123`), so the id rule belongs to the board and not to the core.

```csharp
interface ITaskBoard
{
    Task<IReadOnlyList<TaskItem>> ListAsync(CancellationToken ct);
    Task<TaskItem?> FindAsync(string taskId, CancellationToken ct);
    Task<TaskItem>  AddAsync(NewTask task, CancellationToken ct);                       // the board picks the id
    Task SaveProgressAsync(string taskId, TaskProgress progress, CancellationToken ct); // status, branch, PR, subtasks
}
```

#### 3.8.2 Run store: `IRunStore` → `FileRunStore`

**What.** The orchestrator's private memory of each run: `state.json`, `plan.json`, `reports/`, `logs/` and `run.log` under `.team/runs/<task>/`.

**Why it's separate from the board.** The two have different owners and lifetimes.
- The **board** is the *shared* list of work. You or your team own it, and it might be Jira.
- The **run store** holds the *orchestrator's* scratch data and history.

Keeping them apart means a Jira board never has to store our internals, and the run's memory is always local and fast.

```csharp
interface IRunStore  { Task<IRunFolder> OpenAsync(string slug, CancellationToken ct); Task DeleteAsync(string slug, CancellationToken ct); }
interface IRunFolder
{
    Task<RunState?> LoadStateAsync(CancellationToken ct);
    Task SaveStateAsync(RunState state, CancellationToken ct);           // atomic write
    string PlanFile { get; }                                             // a real path: you may edit it at the approval stop
    Task SaveReportAsync(string name, string content, CancellationToken ct);
    Task SaveLogAsync(string name, string content, CancellationToken ct); // setup output, agent start output
    Task AppendRunLogAsync(string line, CancellationToken ct);
}
```

#### 3.8.3 Agent runtime: `IAgentRuntime` → `HerdrRuntime`

**Why a port.** Where agents physically run is a technology choice: herdr tabs, tmux panes, headless `claude -p` processes, or a cloud sandbox. The turn protocol above it (§3.5) is the same for all of them.

**The adapter hides** about 250 lines of v1 (`HerdrClient`, `HerdrWorkspace`, and the waiting logic in `AgentSupervisor`):
- **Workspaces and tabs.** One workspace per task, recreated if you closed it by hand. One labelled tab per agent.
- **Starting an agent.** The start arguments (`--` only when args are set), and startup screens such as "trust this folder?".
- **Reading herdr's status.** The status words (`idle`, `done`, `working`, `blocked`, `unknown`), and the fallback when herdr's status field can't be read.
- **Waiting.** 60-second wait slices. While an agent is blocked, it raises an alert through `IOperator` and the clock is paused.

```csharp
interface IAgentRuntime
{
    Task<bool> EnsureStartedAsync(AgentSpec agent, CancellationToken ct);   // name, kind, args, directory, group (= task)
    Task<TurnEnd> SendAsync(string agent, string message, TimeSpan timeout, CancellationToken ct); // returns once it stopped
    Task CloseGroupAsync(string group, CancellationToken ct);              // `team clean`
    Task<Health> CheckAsync(CancellationToken ct);                         // installed? answering?
}
enum TurnEnd { Stopped, TimedOut, Gone, StayedBlocked }
```

#### 3.8.4 Source control: `ISourceControl` + `IWorktree` → `GitSourceControl`

**Why a port.** The workflow needs a few things:
- a separate workspace for each subtask
- to know whether the work is committed
- to merge it
- to push it

It doesn't need git flags or folder paths. The adapter owns `WORKTREE_ROOT`, branch creation, `merge --no-ff` and aborting a merge, `reset --hard` and `clean -fd`, and `.git/info/exclude`.

To be honest: we don't expect to replace git. The port is still worth having. It keeps flags and paths out of the workflow, and workflow tests use a fake instead of building real repositories.

```csharp
interface ISourceControl
{
    Task<IWorktree> EnsureWorktreeAsync(string branch, string startPoint, CancellationToken ct);   // idempotent
    Task<bool> BranchExistsAsync(string branch, CancellationToken ct);
    Task<PushResult> PushAsync(string branch, CancellationToken ct);
    Task RemoveTaskAsync(string slug, bool keepIntegrationBranch, CancellationToken ct);
    Task ExcludeFromGitAsync(IEnumerable<string> paths, CancellationToken ct);
    Task<Health> CheckAsync(CancellationToken ct);                       // installed? remote? current branch?
}
interface IWorktree
{
    string Path { get; }  string Branch { get; }  bool Created { get; }
    Task<string> HeadAsync(CancellationToken ct);
    Task<IReadOnlyList<string>> UncommittedAsync(CancellationToken ct);
    Task<int>  CommitsSinceAsync(string baseRef, CancellationToken ct);
    Task<bool> ContainsAsync(string reference, CancellationToken ct);
    Task<bool> DiscardChangesAsync(CancellationToken ct);                // true if anything was discarded
    Task<bool> MergeAsync(string branch, string message, CancellationToken ct);   // aborts itself on a conflict
}
```

#### 3.8.5 Code host: `ICodeHost` → `GitHubCli`

**Why a port.** Opening a pull request is GitHub-specific. GitLab (`glab`) or Bitbucket work differently. The port is small and stays that way.

```csharp
interface ICodeHost
{
    Task<Health> CheckAsync(CancellationToken ct);                             // gh installed? logged in?
    Task<PrResult> OpenPullRequestAsync(PrDraft pr, CancellationToken ct);      // base, head, title, body, draft → url
}
```

#### 3.8.6 Shell: `IShell` → `BashShell`

**Why a port.** `TEST_CMD` and `SETUP_CMD` are your shell lines, and how they run depends on the operating system. The port returns *pass or fail plus the output text*, so the workflow never deals with output files. The Agents module saves the output as `<job>-gate-r<n>.log` when it hands it to the developer. In tests, a fake shell is how you say "the tests fail once, then pass".

```csharp
interface IShell { Task<ShellResult> RunAsync(string command, string directory, CancellationToken ct); }   // (Passed, Output)
```

#### 3.8.7 Operator: `IOperator` → `ConsoleOperator` (in the Cli)

**Why a port.** You are an outside system too. The core needs three things from you: you see progress, you get alerted, and you approve the plan. The terminal implementation lives with the frontend because the frontend owns the screen.

```csharp
interface IOperator
{
    void Show(LogLine line);                                        // "[10:36:39] [t1/s1] QA PASS (round 1)"
    Task AlertAsync(string message, CancellationToken ct);          // "!! NEEDS YOU: …", bell, NOTIFY_CMD
    Task<bool> ConfirmPlanAsync(Plan plan, CancellationToken ct);    // no terminal → false (stop for review)
}
```

#### 3.8.8 Config: `ConfigSh` (in `Adapters/Config`)

This isn't a port, because only the composition root uses it. It keeps `config.sh` as plain bash and lets bash evaluate it. It returns **every variable the file sets**, not a fixed list. So a new adapter reads its own keys (`JIRA_URL`) without anyone touching the loader. `ToSettings` maps the known keys to typed settings.

---

## 4. Who may talk to whom

**Between projects:** the compiler enforces these.

```mermaid
flowchart BT
    core["AgentTeam.Core<br/>references nothing"]
    adapters["AgentTeam.Adapters"] --> core
    cli["AgentTeam.Cli<br/>(only Composition.cs touches Adapters)"] --> core
    cli --> adapters
    tests["AgentTeam.Tests"] --> core
    tests -.->|"adapter tests only"| adapters
    classDef core fill:#e8f0fe,stroke:#4a6fd8,color:#111
    classDef adapter fill:#f1f3f4,stroke:#777,color:#111
    classDef fe fill:#fff4e5,stroke:#d9822b,color:#111
    class core core
    class adapters adapter
    class cli,tests fe
```

**Inside the core:** a test enforces these.

```mermaid
flowchart TD
    api["Api"] --> wf["Workflow"]
    wf --> ag["Agents"]
    api --> ports["Ports"]
    wf --> ports
    ag --> ports
    api --> dom["Domain"]
    wf --> dom
    ag --> dom
    ports --> dom
    classDef core fill:#e8f0fe,stroke:#4a6fd8,color:#111
    classDef port fill:#f3e8fd,stroke:#8e44ad,color:#111
    class api,wf,ag,dom core
    class ports port
```

**Rules**
1. **Core references nothing.** It has no project references, uses no `System.Console`, and never starts a `Process`. A small source-scan test fails the build if that changes.
2. **Domain uses nothing**, not even Ports. It is pure data and rules.
3. **Arrows go one way inside the core:** Api → Workflow → Agents. Agents never call Workflow, and Workflow never calls Api.
4. **Adapters reference Core only and never each other.** They may share helpers in `Adapters/Shared/`.
5. **Only `Composition.cs` names adapter classes.** Every other file in the Cli talks to `TeamApi`.

---

## 5. Flows

Each flow shows which part does what. Colours, where used: **orange** = frontend or you, **blue** = core, **purple** = port, **grey** = adapter.

### 5.1 Startup: from `team …` to a command

```mermaid
sequenceDiagram
    autonumber
    actor U as You
    participant B as bin/team
    participant P as Program
    participant C as Composition
    participant Cfg as ConfigSh
    participant Api as TeamApi
    participant Cmd as RunCommand

    U->>B: team run T1 --yes
    B->>B: rebuild only if a source file changed (cache outside the repo)
    B->>P: dotnet team.dll run T1 --yes (TEAM_DIR set)
    P->>C: BuildAsync(teamDir)
    C->>Cfg: load config.sh
    Cfg-->>C: every variable it set (BOARD=json, RUNTIME=herdr, TEST_CMD=...)
    C->>C: pick one adapter per port
    C->>Api: new TeamApi(settings, board, runs, runtime, git, host, shell, operator)
    C-->>P: TeamApi
    P->>Cmd: ExecuteAsync(T1, --yes)
    Cmd->>Api: RunAsync(RunRequest T1, approved)
    Api-->>Cmd: RunResult
    Cmd-->>U: prints the result and exits 0 or 1
```
- `team help` returns before step 4, so it works outside a repository, as in v1.
- Ctrl+C cancels the token that runs through every call, and the exit code is 130.

### 5.2 `team add` and `team board`: the shortest path through every layer

```mermaid
sequenceDiagram
    actor U as You
    participant Cli as Command (Cli)
    participant Api as TeamApi (Core)
    participant B as ITaskBoard<br/>= JsonFileBoard
    participant F as tasks.json

    Note over U,F: team add
    U->>Cli: team add "Rate limit the API" "why..."
    Cli->>Api: AddAsync(title, description)
    Api->>B: AddAsync(NewTask)
    B->>F: read, next id T2, priority = count + 1, write atomically
    B-->>Api: TaskItem T2
    Api-->>Cli: TaskView T2
    Cli-->>U: added T2 - edit tasks.json to add acceptance criteria

    Note over U,F: team board
    U->>Cli: team board
    Cli->>Api: BoardAsync()
    Api->>B: ListAsync()
    B->>F: read
    B-->>Api: tasks with their progress
    Api-->>Cli: TaskView list
    Cli-->>U: one line per task, one per subtask
```
- The core sees only `ITaskBoard`. "Next id is T2" is a rule of the **JSON board**. Jira would return `PROJ-124`.

### 5.3 `team run`: the whole run

```mermaid
sequenceDiagram
    autonumber
    participant Cli as RunCommand
    participant Api as TeamApi
    participant R as TaskRunner
    participant S as Run<br/>(state.json + board)
    participant Pl as PlanningStage
    participant Ap as ApprovalStep
    participant Bu as BuildStage
    participant Rv as ReviewStage
    participant Pu as PublishStage

    Cli->>Api: RunAsync(T1, approved: false)
    Api->>Api: find T1, check tools, keep .team/io and .team/runs out of git
    Api->>R: RunAsync(task)
    R->>S: open the run, load RunState (Stage = Planning)
    R->>Pl: RunAsync(run)
    Pl->>S: Stage = AwaitingApproval, board: planned
    Pl-->>R: Done (plan with s1, s2, s3)
    R->>Ap: RunAsync(run, approved)
    Ap-->>R: Done (you said y)
    R->>Bu: RunAsync(run)
    Note over Bu: waves of Dev ⇄ QA, then merges (5.5 and 5.6)
    Bu-->>R: Done (all subtasks merged)
    R->>Rv: RunAsync(run)
    Note over Rv: tests on the merged branch, reviewer, fixes (5.7)
    Rv-->>R: Done (approved, PR text saved)
    R->>Pu: RunAsync(run)
    Pu->>S: Stage = Done, board: pr_open + url
    Pu-->>R: Done (PR url)
    R-->>Api: Outcome.Done
    Api-->>Cli: RunResult
```
Which ports each stage touches:

| Stage | Agents | Shell | Git | Code host | Operator | Saves |
|---|---|---|---|---|---|---|
| Planning | planner turn | | (task worktree) | | alert if it has questions | plan.json, Stage, board |
| Approval | | | | | `ConfirmPlanAsync` | Stage, board |
| Build | dev and QA turns | `TEST_CMD`, `SETUP_CMD` | worktrees, merge | | alert on limits | subtask states, board |
| Review | reviewer, dev and QA turns | `TEST_CMD` | | | alert on limits | Stage, PR text, board |
| Publish | | | push | open PR | | Stage, PR url, board |

### 5.4 One agent turn: the heart of the system

```mermaid
sequenceDiagram
    autonumber
    participant W as DevQaLoop<br/>(Workflow)
    participant A as FileHandoffAgents<br/>(Agents)
    participant F as .team/io/<br/>(files in the worktree)
    participant R as IAgentRuntime<br/>= HerdrRuntime
    participant G as the worktree<br/>(git)
    actor Ag as Agent in its herdr tab

    W->>A: DevelopAsync(job s1, round 1, no feedback)
    A->>F: write s1-dev-r1-task.md (role + assignment + guidelines line)
    A->>R: EnsureStartedAsync(dev-t1-s1, claude, worktree t1-s1)
    A->>R: SendAsync(dev-t1-s1, "Read the file .team/io/s1-dev-r1-task.md and follow it exactly")
    R->>Ag: types the prompt into the tab
    Ag->>G: edits code, runs tests, git commit
    Ag->>F: writes s1-dev-r1.md, first line STATUS: DONE
    R-->>A: TurnEnd.Stopped
    A->>F: read the first line of the note
    A->>G: tree clean? new commits since team/t1?
    alt everything is there
        A->>A: copy the note to runs/t1/reports/
        A-->>W: DevTurn.Done
    else something is missing, e.g. uncommitted changes
        A->>R: SendAsync(nudge, "You stopped before ... was complete: the working tree has uncommitted changes")
        Note over A,R: check again. After NUDGES tries → DevTurn.Failed(why)
    end
```
- **QA, reviewer and planner** turns work the same way, with a different check: a `VERDICT:` line, or a valid plan. After those turns `A` also calls `worktree.DiscardChangesAsync()`, because those roles are read-only.
- The agent's chat output is never read. Only files and git count.

### 5.5 The Dev ⇄ QA loop

```mermaid
flowchart TD
    start(["DevQaLoop.RunAsync(job)"]) --> dev["run: s1 = dev<br/>agents.DevelopAsync(job, round, feedback)"]
    dev -->|"Blocked or Failed"| stop(["Outcome.Blocked(reason)"])
    dev -->|"Done"| gate["TestGate: shell.RunAsync(TEST_CMD)"]
    gate --> clean1["worktree.DiscardChangesAsync()<br/>(test leftovers)"]
    clean1 --> pass1{"tests pass?"}
    pass1 -->|"no"| fb1["feedback = TestsFailed(output)"]
    pass1 -->|"yes"| qa["run: s1 = qa<br/>agents.TestAsync(job, round)"]
    qa -->|"Failed"| stop
    qa -->|"Pass"| ok(["Outcome.Done"])
    qa -->|"Fail(report)"| fb2["feedback = QaFailed(report)"]
    fb1 --> left{"rounds left?<br/>(MAX_QA_ROUNDS)"}
    fb2 --> left
    left -->|"yes: next round"| dev
    left -->|"no"| alert["operator.AlertAsync(did not pass after N rounds)"]
    alert --> stop

    classDef wf fill:#e8f0fe,stroke:#4a6fd8,color:#111
    classDef ag fill:#e6f4ea,stroke:#2e7d32,color:#111
    classDef port fill:#f3e8fd,stroke:#8e44ad,color:#111
    class start,fb1,fb2,left,pass1,ok,stop wf
    class dev,qa ag
    class gate,clean1,alert port
```
*Blue = Workflow decides. Green = Agents module runs a turn. Purple = a call through a port.*

The same loop runs three kinds of job:

| Job | Name | Worktree | Spec | Diff base | Agents |
|---|---|---|---|---|---|
| Subtask | `s1` | `team/t1-s1` | `Subtask(s1 from plan)` | `team/t1` | `dev-t1-s1`, `qa-t1-s1` |
| Merge fix | `s1m` | `team/t1-s1` | `MergeConflict(s1, team/t1)` | `team/t1` (must contain it) | `dev-t1-s1`, `qa-t1-s1` |
| Review fix | `fix0`, `fix1`… | `team/t1` | `IntegrationTestsFailed` / `ReviewFix(report)` | HEAD before the fix | `dev-t1-fix`, `qa-t1-fix` |

### 5.6 Build: waves, merges and conflicts

```mermaid
flowchart TD
    a(["BuildStage.RunAsync(run)"]) --> next["Waves.Next(subtasks, MAX_PARALLEL)<br/>pure function in Domain"]
    next --> left{"what is left?"}
    left -->|"nothing: all merged"| done(["Outcome.Done"])
    left -->|"work left, none ready"| blocked(["alert, then Outcome.Blocked"])
    left -->|"ready: s1 s2"| prep["each: git.EnsureWorktreeAsync(team/t1-s1 from team/t1)<br/>run SETUP_CMD if the worktree is new"]
    prep --> par
    subgraph par["in parallel, one worktree and one agent pair each"]
        l1["DevQaLoop(s1)"]
        l2["DevQaLoop(s2)"]
    end
    par --> merge["one at a time, in plan order:<br/>integration.MergeAsync(team/t1-s1)"]
    merge -->|"merged"| save["run: s1 = merged<br/>state.json + board"]
    merge -->|"conflict (merge aborted)"| fix["DevQaLoop(s1m)<br/>spec = MergeConflict, must contain team/t1"]
    fix -->|"passes"| again["MergeAsync again"]
    again -->|"merged"| save
    again -->|"still fails"| sb["run: s1 = blocked"]
    fix -->|"fails"| sb
    par -->|"a loop failed"| sb
    save --> loop(["↺ back to Waves.Next for the next wave"])
    sb --> loop

    classDef wf fill:#e8f0fe,stroke:#4a6fd8,color:#111
    classDef dom fill:#fffde7,stroke:#b59f00,color:#111
    classDef port fill:#f3e8fd,stroke:#8e44ad,color:#111
    class a,left,done,blocked,save,sb,l1,l2,fix,loop wf
    class next dom
    class prep,merge,again port
```
- A failed subtask doesn't stop its siblings. Anything that depends on it never becomes ready, so the stage ends with "work left, none ready" and calls you. This matches step 3 of v1's self-test ("healthy sibling subtask still merged").

### 5.7 Review and publish

```mermaid
sequenceDiagram
    autonumber
    participant Rv as ReviewStage
    participant T as TestGate (IShell)
    participant Ag as IAgentTeam
    participant L as DevQaLoop
    participant S as Run (state + board)
    participant Pu as PublishStage
    participant G as ISourceControl (git)
    participant H as ICodeHost (gh)

    Rv->>T: TEST_CMD on team/t1 (all subtasks merged)
    opt tests fail
        Rv->>L: fix job fix0, spec IntegrationTestsFailed(output)
    end
    loop review round 1 .. MAX_REVIEW_ROUNDS
        Rv->>Ag: ReviewAsync(round)
        alt Approve(title, body)
            Ag-->>Rv: Approve
            Rv->>S: save PR text, Stage = Publishing, board: approved
        else Changes(report)
            Ag-->>Rv: Changes
            Rv->>L: fix job fixN, spec ReviewFix(report)
        end
    end
    Note over Rv: no approval after MAX_REVIEW_ROUNDS → alert, Outcome.Blocked

    alt OPEN_PR=0, no remote, or gh missing
        Pu-->>S: skipped with a message (stays Publishing, board: approved, exit 0)
    else
        Pu->>G: PushAsync(team/t1)
        Pu->>H: OpenPullRequestAsync(base, team/t1, title, body, draft)
        H-->>Pu: https://github.com/.../pull/7
        Pu->>S: Stage = Done, board: pr_open + url
    end
```
- If push or PR creation fails, the outcome is **Failed**, not Blocked. The stage stays at `Publishing` and the board keeps showing `approved`. `team run T1` then retries only those two steps.

### 5.8 When the system needs you

```mermaid
sequenceDiagram
    actor U as You
    participant Op as ConsoleOperator<br/>(IOperator, in the Cli)
    participant Ap as ApprovalStep
    participant A as FileHandoffAgents
    participant HR as HerdrRuntime<br/>(IAgentRuntime)
    participant H as herdr
    participant Tab as Agent tab

    Note over U,Tab: A. Approving the plan
    Ap->>Op: ConfirmPlanAsync(plan)
    alt there is a terminal
        Op->>U: prints the plan, then "Start the developers on this plan? [y/N]"
        U-->>Op: y
        Op-->>Ap: true, so the run continues
    else no terminal (script, CI)
        Op-->>Ap: false, so the run is Paused and the board shows planned
    end

    Note over U,Tab: B. An agent stops at a permission prompt
    A->>HR: SendAsync(dev-t1-s1, ...)
    HR->>H: agent wait dev-t1-s1 (idle, done, blocked)
    H-->>HR: blocked
    HR->>Op: AlertAsync(dev-t1-s1 is waiting for an answer)
    Op->>U: !! NEEDS YOU, terminal bell, NOTIFY_CMD
    U->>Tab: answers the prompt in that tab
    HR->>H: keeps waiting (blocked time does not count)
    H-->>HR: idle
    HR-->>A: TurnEnd.Stopped
```
- Both cases reach you through **the same port**. A web frontend would show a button and send a browser notification, and the core wouldn't change.

### 5.9 Resume: where a run continues

`RunState.Stage` is the single answer to "where does a resumed run continue?". It replaces v1's eight marker files (PLAN.md problem #6).

```mermaid
stateDiagram-v2
    direction LR
    [*] --> Planning : team run
    Planning --> AwaitingApproval : valid plan
    AwaitingApproval --> Building : you approve
    Building --> Reviewing : every subtask merged
    Reviewing --> Publishing : reviewer approves
    Publishing --> Done : PR opened
    Done --> [*]
```

**Blocked is a flag, not a stage.** The run stays at the stage where it stopped, and the board shows `blocked`. Running `team run T1 --yes` clears the flag and continues from that stage.

| `RunState.Stage` | The board shows | `team run T1 --yes` will… |
|---|---|---|
| Planning | `todo` → `planning` | reuse a valid plan.json, or ask the planner |
| AwaitingApproval | `planned` | read plan.json again (your edits count) and start building |
| Building | `in_progress` | keep merged subtasks and retry the rest |
| Reviewing | `review` | rerun tests on the merged branch, then review from round 1 |
| Publishing | `approved` | push and open the PR only |
| Done | `pr_open` | print "already has a PR" and exit 0 |
| *(any)* + blocked flag | `blocked` | clear the flag and continue at that stage |

### 5.10 Where data is written during a run

Each fact has one owner. The board only ever receives a *copy* of the progress.

```mermaid
flowchart LR
    wf["Workflow stages"] -->|"run.SaveAsync()"| rs["RunState<br/>source of truth"]
    rs -->|"IRunStore"| sj[("runs/t1/state.json")]
    rs -->|"copy: ToProgress()<br/>ITaskBoard.SaveProgressAsync"| tj[("tasks.json<br/>status, branch, PR, subtasks")]
    ag["Agents module"] -->|"assignments in<br/>notes and reports out"| io[(".team/io/<br/>in each worktree")]
    ag -->|"copy of every note and report"| rep[("runs/t1/reports/")]
    wf --> log["RunLog"]
    ag --> log
    log -->|"IRunFolder"| rl[("runs/t1/run.log")]
    log -->|"IOperator.Show"| screen["your terminal"]

    classDef core fill:#e8f0fe,stroke:#4a6fd8,color:#111
    classDef world fill:#ffffff,stroke:#999,color:#111,stroke-dasharray: 4 3
    classDef fe fill:#fff4e5,stroke:#d9822b,color:#111
    class wf,rs,ag,log core
    class sj,tj,io,rep,rl world
    class screen fe
```

| Fact | Owner (the only place it's stored) |
|---|---|
| Which tasks exist: text, acceptance, priority | `ITaskBoard` (tasks.json) |
| Status, branch, PR and subtasks *as shown to people* | `ITaskBoard`, as a copy of `RunState` |
| Where a run stands: stage, approval, base branch, subtask states, blocked reason, PR text | `RunState` (`runs/<t>/state.json`) |
| The plan | `runs/<t>/plan.json`, which you may edit at the approval stop |
| Agent notes and reports | `runs/<t>/reports/` |
| herdr workspace ids | the herdr adapter's own files (`runs/<t>/panes/`) |
| Settings | `config.sh` |

### 5.11 `team clean`

```mermaid
sequenceDiagram
    actor U as You
    participant Cli as CleanCommand
    participant Api as TeamApi
    participant R as IAgentRuntime (herdr)
    participant G as ISourceControl (git)
    participant S as IRunStore
    participant B as ITaskBoard

    U->>Cli: team clean T1 (optionally --reset)
    Cli->>Api: CleanAsync(T1, reset)
    Api->>R: CloseGroupAsync(t1), closes the task's workspace
    Api->>G: RemoveTaskAsync(t1, keepIntegrationBranch = not reset)
    Note right of G: worktrees removed and pruned<br/>team/t1-* branches deleted
    opt --reset
        Api->>S: DeleteAsync(t1)
        Api->>B: SaveProgressAsync(T1, todo, no subtasks, no branch, no PR)
    end
    Api-->>Cli: CleanResult (what was removed)
    Cli-->>U: prints it
```

### 5.12 `team doctor`

```mermaid
sequenceDiagram
    participant Api as TeamApi.DoctorAsync
    participant G as ISourceControl
    participant H as ICodeHost
    participant R as IAgentRuntime
    participant A as IAgentTeam

    Api->>G: CheckAsync - git installed? remote set?
    Api->>H: CheckAsync - gh installed? logged in?
    Api->>R: CheckAsync - herdr installed? answering?
    loop each distinct (kind, args) among the four roles
        Api->>A: ProbeAsync(role setup)
        A->>R: EnsureStarted, then SendAsync(create .team/io/doctor-1.txt containing OK)
        A-->>Api: ok, or why not
    end
    Api->>Api: add a warning if TEST_CMD is empty
    Api-->>Api: DoctorReport (ok / warn / FAIL lines)
```
- The probe goes through the **real** turn protocol and the real runtime. That's what makes doctor a meaningful check.

### 5.13 Swapping the DB: tasks.json → Jira

```mermaid
flowchart TB
    subgraph TODAY["Today: BOARD=json"]
        direction LR
        c1["Composition"] -->|"creates"| j1["JsonFileBoard"]
        core1["Core"] -->|"ITaskBoard"| j1
        j1 --> f1[("tasks.json")]
    end
    subgraph LATER["Later: BOARD=jira"]
        direction LR
        c2["Composition<br/>+1 line"] -->|"creates"| j2["JiraBoard<br/>new folder"]
        core2["Core<br/>unchanged"] -->|"ITaskBoard"| j2
        j2 -->|"REST API"| f2[("Jira project")]
    end
    TODAY ~~~ LATER
    classDef core fill:#e8f0fe,stroke:#4a6fd8,color:#111
    classDef adapter fill:#f1f3f4,stroke:#777,color:#111
    classDef fe fill:#fff4e5,stroke:#d9822b,color:#111
    class core1,core2 core
    class j1,j2 adapter
    class c1,c2 fe
```

What `JiraBoard` would have to do. This is the whole job:

| `ITaskBoard` method | Jira |
|---|---|
| `ListAsync` | JQL search in `JIRA_PROJECT` |
| `FindAsync("PROJ-12")` | GET the issue; map summary, description and the acceptance field |
| `AddAsync` | create an issue; Jira's key (`PROJ-13`) becomes the task id |
| `SaveProgressAsync` | transition the issue by a status map, set the PR link, post subtasks as a comment |

**Files touched:** `Adapters/Board.Jira/` (new), one `case` in `Composition.cs`, and three lines in `config.sh`. **Not touched:** Core, the commands, the other adapters.

### 5.14 Testing: the same core with fakes

The core only sees ports, so tests can plug in fakes.

```mermaid
flowchart TB
    subgraph PROD["In production"]
        direction TB
        core1["Core"] --- b1["JsonFileBoard"]
        core1 --- r1["FileHandoffAgents + HerdrRuntime"]
        core1 --- g1["GitSourceControl"]
        core1 --- s1["BashShell"]
    end
    subgraph TEST["In a workflow test"]
        direction TB
        core2["the same Core"] --- b2["InMemoryBoard"]
        core2 --- r2["ScriptedAgents<br/>QA fails once, then passes"]
        core2 --- g2["FakeSourceControl<br/>s2 conflicts on merge"]
        core2 --- s2["FakeShell<br/>tests fail in round 1"]
    end
    PROD ~~~ TEST
    classDef core fill:#e8f0fe,stroke:#4a6fd8,color:#111
    classDef adapter fill:#f1f3f4,stroke:#777,color:#111
    classDef fake fill:#e6f4ea,stroke:#2e7d32,color:#111
    class core1,core2 core
    class b1,r1,g1,s1 adapter
    class b2,r2,g2,s2 fake
```

| Level | What | Fakes | Speed |
|---|---|---|---|
| Domain | plan rules, waves, stage → board status, names | none needed | microseconds |
| Workflow | loops, limits, resume, merge conflicts, alerts | `IAgentTeam`, `ISourceControl`, `IShell`, `ITaskBoard`, `IRunStore`, `IOperator` | milliseconds |
| Agents | assignment files, checks, nudges, first-line parsing | `IAgentRuntime` (scripted), temp worktree | ~100 ms |
| Adapters | the real JSON file, real git in a temp repo, herdr and gh via fake-bin | none (real tools) | seconds |
| End to end | v1's `selftest.sh`, 55 checks | fake herdr + fake gh | ~1 minute |

---

## 6. Code layout

```
agent-team-csharp/                    this folder = exactly what a user copies into a repo as .team/
├── bin/team                          v1's build-on-change launcher, now building AgentTeam.Cli
├── config.sh                         v1 keys + BOARD=json, RUNTIME=herdr, CODE_HOST=github
├── tasks.json  GUIDELINES.md  roles/ unchanged from v1
├── docs/                             flow/*.md (v1's diagrams, still true)
├── src/
│   ├── AgentTeam.Core/               references nothing
│   │   ├── Api/        TeamApi.cs · Requests.cs (RunRequest, RunResult, TaskView, CleanResult, DoctorReport)
│   │   ├── Domain/     TaskItem.cs · Plan.cs · PlanValidator.cs · RunState.cs · Waves.cs · Names.cs · Outcome.cs
│   │   ├── Agents/     IAgentTeam.cs · Jobs.cs (Spec, Feedback, turns) · FileHandoffAgents.cs · TurnChecks.cs
│   │   │               Handoff.cs (io file names, first-line parsing, spec/feedback wording)
│   │   ├── Workflow/   TaskRunner.cs · Run.cs · PlanningStage.cs · ApprovalStep.cs · BuildStage.cs · DevQaLoop.cs
│   │   │               ReviewStage.cs · PublishStage.cs · TestGate.cs · RunLog.cs
│   │   ├── Ports/      ITaskBoard.cs · IRunStore.cs · IAgentRuntime.cs · ISourceControl.cs · ICodeHost.cs
│   │   │               IShell.cs · IOperator.cs · Health.cs
│   │   ├── Settings.cs typed settings, grouped: Project, Roles, Limits, Gates, Herdr
│   │   └── TeamException.cs
│   ├── AgentTeam.Adapters/           references Core only; adapters never use each other
│   │   ├── Shared/                ProcessRunner.cs (internal helper for the CLI-based adapters)
│   │   ├── Board.JsonFile/        JsonFileBoard.cs
│   │   ├── RunStore.Files/        FileRunStore.cs
│   │   ├── Runtime.Herdr/         HerdrRuntime.cs · HerdrWorkspaces.cs · HerdrCli.cs
│   │   ├── SourceControl.Git/     GitSourceControl.cs · GitWorktree.cs
│   │   ├── CodeHost.GitHub/       GitHubCli.cs
│   │   ├── Shell/                 BashShell.cs
│   │   └── Config/                ConfigSh.cs
│   └── AgentTeam.Cli/                references Core + Adapters
│       ├── Program.cs             args → command → exit code; Ctrl+C
│       ├── Composition.cs         the ONLY file that names adapter classes
│       ├── Commands/              Board · Add · Run · Clean · Doctor
│       └── ConsoleOperator.cs     IOperator for a terminal
└── tests/
    ├── AgentTeam.Tests/              Domain/ · Workflow/ · Agents/ · Adapters/ · Architecture/ · Fakes/
    └── selftest/                     v1's selftest.sh + fake-bin/{herdr,gh}: the parity check
```

---

## 7. Errors and outcomes

**Four outcomes.** Every stage returns one of these instead of a `bool`. Each carries its reason, so the last line of a run can say *why* it stopped.

| Outcome | Meaning | Board | Exit code |
|---|---|---|---|
| `Done` | finished, or publishing skipped with a reason | `pr_open` / `approved` | 0 |
| `Paused(reason)` | stopped on purpose to wait for you (plan review) | `planned` | 0 |
| `Blocked(reason)` | can't continue until you fix or clarify something | `blocked` | 1 |
| `Failed(reason)` | an outside step failed; running again retries it (push, PR) | unchanged | 1 |

**Exceptions** are only for things that aren't workflow results:
- `TeamException` is an expected failure: bad input, a missing tool, an unreadable file. It prints `ERROR: …` and exits 1.
- `OperationCanceledException` means Ctrl+C. It exits 130, and the agents keep running.
- Anything else is a bug and prints a stack trace.

**Adapters never log.** They return what went wrong (for example `PushResult.Detail` holds git's stderr), and the core writes it to run.log. So no adapter depends on the log.

**Errors defined out of existence:**
- `EnsureWorktree`, `EnsureStarted`, `CloseGroup` and `Delete` are idempotent. Calling one twice is fine.
- A merge aborts itself on a conflict, so the integration branch is never left half-merged.
- A missing answer file means "not written yet". It's a nudge, not an error.

---

## 8. Open questions about this design

These are smaller than PLAN.md §9. They shape the code inside the parts.

1. **Typed `Spec` and `Feedback`** (§3.5). *Recommended:* yes. The workflow says *what* (a merge conflict on s1), and the Agents module owns the wording and file names. *Alternative:* the workflow writes the spec markdown itself, which is less code but leaks the protocol again.
2. **One method per turn in `IAgentTeam`, or one generic `RunTurnAsync<T>(TurnSpec<T>)`?** *Recommended:* one method per turn. It's obvious and type-safe, and there are only four.
3. **When `RunState` is saved.** *Recommended:* after every change that matters (a subtask's status, the stage, the PR text), through `run.SaveAsync()`. Resume is then exact. *Alternative:* save only between stages, which means fewer writes but redoing more after a crash.
4. **The size of `TeamApi`.** *Recommended:* one class with five methods. Run, Clean and Doctor hand off to `TaskRunner`, `Cleaner` and `Doctor` inside the core. *Alternative:* one class per use case.
5. **`ProcessRunner` sharing.** *Recommended:* `Adapters/Shared/`, internal, used by the git, gh, herdr and bash adapters. That's the one exception to "adapters never touch each other", and it's a helper, not an adapter.
6. **Should `IAgentRuntime.SendAsync` raise the NEEDS YOU alert itself** (it gets `IOperator`), or return `Blocked` so the Agents module alerts and calls a wait method? *Recommended:* the adapter alerts. Waiting rules are herdr-specific, and pushing them down keeps the port at 4 methods.
