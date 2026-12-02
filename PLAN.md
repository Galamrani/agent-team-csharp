# Agent Team v2: design and rewrite plan

> This is a working document. We decide the structure here before we write any code.
> **Status:** draft 1, for discussion · 2026-12-02 · **v1 reference:** `.team/` (left untouched)

**How to read it.** Section 1 covers what we are building. Section 2 covers why v1 needs a new structure. Sections 3–4 give the principles and **five architecture options**. Sections 5–6 summarise the recommended structure; its full design is in **[ARCHITECTURE.md](ARCHITECTURE.md)**. Section 7 checks what a change would touch. Sections 8–11 hold the build plan, the open decisions, the v1 quirks and a decision log. Appendix A is the list of v1 behaviour that we must keep.

---

## 1. Goal

Rebuild the agent-team orchestrator. Today it runs a task board → planner → parallel dev ⇄ QA → reviewer → PR, with agents in herdr tabs. v2 should have:

- **The same functionality as v1.** That means the same commands, files, pipeline and human gates. Appendix A is the checklist. v1's `selftest.sh` (55 end-to-end checks against a fake herdr) is the proof.
- **A modular structure.** Every outside system (task board, agent runtime, git, GitHub, shell) sits behind its own small interface. Replacing one, for example tasks.json → Jira, touches only that module.
- **Code that is obvious to read.** A run reads from top to bottom like `flow/1-pipeline.md`. Each class's constructor lists exactly what the class uses.

**Not goals for v2.0:** new features, a server or daemon, a web UI, new agent kinds. The design leaves room for them (§7), but we don't build them now.

---

## 2. Diagnosis: what makes v1 hard to change

v1 works, and it has ideas worth keeping (§3.8). Its problems are about structure: which module knows what.

| # | Problem | Evidence in v1 (`.team/src/AgentTeam/…`) | Effect |
|---|---|---|---|
| 1 | **Service bag.** Every stage takes `PipelineServices p` and reaches into 7–10 services. | `Pipeline/PipelineServices.cs:9`. `DevQaLoop` uses `p.Agents p.Assignments p.Board p.Checks p.Gate p.Git p.Notifier p.Run p.Settings p.Worktrees`. | Every stage depends on everything. A stage's constructor doesn't show its real inputs. |
| 2 | **The terminal is inside the logic.** The pipeline reads stdin and writes stdout itself. | `Pipeline/TaskPipeline.cs:71-73` (`Console.ReadLine` for plan approval), `Pipeline/PlanningStage.cs:29`, `Agents/Notifier.cs:13`, `Logging/RunLog.cs:40` | A second frontend (web, herdr sidebar) would mean editing the core. |
| 3 | **herdr is everywhere.** herdr objects are created in 3 places, and herdr's status words are in the turn logic. | `Pipeline/PipelineServices.cs:29`, `Cli/CleanCommand.cs:27`, `Cli/DoctorCommand.cs:34`, `Agents/AgentSupervisor.cs:20` | Swapping herdr for another runtime touches Agents, Pipeline and Cli. |
| 4 | **The DB is the domain model.** Callers change the tasks.json objects directly, and JSON attributes sit on the domain classes. | `Board/BoardStore.cs:31` (`Update(Action<TaskBoard>)`), `Board/BoardModels.cs:17,31,44` | Moving from tasks.json to Jira would break every file that touches `BoardTask`. |
| 5 | **The DB is also the scheduler's memory.** Wave scheduling reads subtask states back from tasks.json. | `Pipeline/SubtaskScheduler.cs:20,98` | A remote board would sit in the hot path of scheduling, and its status vocabulary would have to match ours. |
| 6 | **Resume state is scattered** across 8+ places: board statuses, `runs/<t>/plan.json`, `state/plan-approved`, `state/base`, `state/status-warned`, `panes/task.cur`, `panes/task.ws`, `plan.blocked.json`, and whether `pr.md` exists. | `Pipeline/TaskPipeline.cs:68,79`, `Pipeline/PlanningStage.cs:21,61`, `Agents/AgentSupervisor.cs:24`, `Pipeline/TaskRun.cs:27` | The code has no single answer to "where does a resumed run continue?" |
| 7 | **The agent file protocol leaks into the workflow.** Stages build io file names and compare first lines themselves. | 75 `IoFiles.` references in `Pipeline/`, plus `Pipeline/DevQaLoop.cs:134` and `Pipeline/ReviewStage.cs:63` | Changing how agents hand off work (for example JSON instead of a first line) touches every stage. |
| 8 | **Outcomes are `bool`.** A stage returns `false`, and the reason exists only as a log line. | Everywhere in `Pipeline/` | The final message can't say *why* a task is blocked, and tests can only grep the log. |
| 9 | **The commands hold logic.** `run` picks the next task, `add` computes ids, and `clean` and `doctor` hold all of their own logic. | `Cli/RunCommand.cs`, `Cli/BoardCommands.cs`, `Cli/CleanCommand.cs`, `Cli/DoctorCommand.cs` | Any other frontend would have to copy that logic. |

---

## 3. Design principles ("strategic programming")

This follows *A Philosophy of Software Design* (Ousterhout). Working code isn't enough. We spend a little more now on structure so that every later change is cheap.

1. **Deep modules.** Have few modules, each with a small interface that hides a lot. A port has 2–6 methods. herdr's status quirks, git flags, the tasks.json format and the handoff file names each live in exactly one module.
2. **Information hiding.** If two modules have to agree on a detail (a file name, a status word), that detail has leaked. Move it into one of them.
3. **Dependencies point inward.** The core references nothing. Adapters reference the core. Only the composition root knows the concrete classes.
4. **One fact, one owner.** Each piece of state is stored in exactly one place ([ARCHITECTURE.md §5.10](ARCHITECTURE.md#510-where-data-is-written-during-a-run)).
5. **Each layer has its own abstraction.** The workflow talks about *tasks, plans and verdicts*. The agent layer talks about *assignments and turns*. Adapters talk about *processes, files and JSON*. No method just forwards a call to the layer below.
6. **Define errors out of existence.** Make operations idempotent (`EnsureWorktree`, `EnsureStarted`, `Close`) instead of check-then-act-then-handle-the-race. Stages return an `Outcome` that carries a reason, not a `bool`.
7. **Obvious code.** `TaskRunner` fits on one screen and follows the order of the flow diagram.
8. **Keep what works in v1:**
   - "files and git decide, never the agent's words"
   - nudges that state the missing thing
   - async code with a cancellation token everywhere
   - atomic file writes
   - `TeamException` → `ERROR:` and exit 1
   - a strict build (nullable references, analyzers, warnings as errors)
   - no NuGet packages in the shipped tool
   - the build-on-change `bin/team` launcher
   - the fake-herdr self-test

---

## 4. Architecture options

Your starting idea is **frontend → API → AS → DB**. It's a good instinct: keep the UI, the entry point, the logic and the storage apart. Two facts about this system push us to adjust it.

- **The DB isn't the only outside system.** The logic also drives herdr, git, gh and the shell. Each of these can be replaced just like the board (herdr → tmux, gh → GitLab).
- **herdr plays two roles.** To you it's where you watch and answer the agents, so it feels like the frontend. In the code, though, the logic *calls* herdr: start an agent, send a prompt, wait. That makes herdr a resource the logic drives, like the DB. The thing that calls the logic is the `team` CLI. So in the architecture herdr sits next to the DB as the **agent runtime**, and the CLI is the frontend. Later, a herdr sidebar or plugin that shows the board could become a *second* frontend.

### Option A: Layered (N-tier), as first proposed

```
CLI ──► API ──► Logic ──► DB (tasks.json)
                  └─────► herdr, git, gh, shell     (all "infrastructure", at the bottom)
```
- **Swapping tasks.json → Jira:** the logic imports the DB layer's types, so you change the DB *and* every logic file that uses those types. Adding interfaces to avoid that turns this into option B.
- ✅ Familiar and easy to explain.
- ❌ Dependencies point *down* at the storage, and "infrastructure" becomes a junk drawer. herdr has no natural place.

### Option B: Hexagonal / Ports & Adapters ★ recommended

```
              calls                    owns small interfaces ("ports")           implement them
 Frontends ─────────► API ─► Core ◄───────────────────────────────────────── Adapters
 (CLI; later web)            (logic)  ITaskBoard IAgentRuntime ISourceControl    JsonFileBoard, HerdrRuntime,
                                      ICodeHost IShell IRunStore IOperator       GitSourceControl, GitHubCli, …
```
- The core defines *what it needs* as small interfaces called **ports**. Each outside system has an **adapter**, a class that implements one port for one technology. Your four parts map one to one ([ARCHITECTURE.md §3](ARCHITECTURE.md#3-the-parts-what-each-one-is-and-why-we-need-it)), and the adapters the original idea was missing are added.
- **Swapping tasks.json → Jira:** add `JiraBoard : ITaskBoard` and set `BOARD=jira` in config.sh. Nothing changes in the core, the CLI or the other adapters.
- ✅ Every outside system can be replaced or faked. The core can be unit-tested in milliseconds, and it still runs as one process, as simple as v1.
- ❌ About 8 interfaces to design well, and a risk of shallow interfaces if we cut them too thin. Mitigation: keep the ports few and coarse.

### Option C: Client–server (daemon + HTTP API)

```
CLI / web UI ──HTTP──► team server (API → Core) ──► adapters
```
- This is "frontend – API – AS – DB" taken literally, as separate processes.
- ✅ Several frontends at once (web dashboard, herdr sidebar). Runs survive closing the terminal. One process writes the board.
- ❌ Process lifecycle, ports, auth and IPC errors. Ctrl+C and "run it in a herdr pane" would behave differently. That's a high cost for a tool that runs one task at a time for one person.
- **Verdict: not now.** With option B, a server is just one more frontend that calls the same `TeamApi`. We can add it later without touching the core.

### Option D: Event-driven state machine

```
event ──► reducer(RunState, event) ──► new RunState + commands ──► adapters ──► events …
```
- The run is an explicit state machine. Every step is saved, resuming is natural, and a UI can subscribe to events.
- ✅ Very good resume and visibility.
- ❌ The flow no longer reads from top to bottom. It needs many small event and command types, and it's harder to debug than plain `async` code.
- **Verdict: take the useful half.** Keep one saved `RunState` with an explicit `Stage`, which fixes problem 6. Keep the workflow as plain sequential async code.

### Option E: Configurable workflow engine (stages as plugins or YAML)

```
pipeline.yaml ──► engine ──► stage plugins (plan, dev-qa, review, publish, …)
```
- ✅ You could add a stage (security review, docs agent) without writing code.
- ❌ Generality we don't need yet. The YAML turns into a programming language, and error handling and resume become generic and opaque.
- **Verdict: no.** The role files in `roles/` already give users the customisation they need. Stages stay in code.

### Comparison

| | A Layered | **B Hexagonal** | C Client–server | D State machine | E Engine |
|---|---|---|---|---|---|
| Swap tasks.json → Jira | changes logic too | **1 new adapter** | 1 new adapter | 1 new adapter | 1 new plugin |
| Swap herdr → tmux | no clear home | **1 new adapter** | 1 new adapter | 1 new adapter | depends |
| Add a web UI later | rework | **new frontend** | built in | new frontend | rework |
| Flow reads top to bottom | yes | **yes** | yes | no | no |
| Unit-test the logic without herdr/git | hard | **easy (fakes)** | easy | easy | medium |
| Moving parts | low | **low–medium** | high | medium–high | high |

**Recommendation: B in one process, plus D's single `RunState`.** This is your four-part idea with two corrections: dependencies point into the core, and herdr is a runtime the core drives rather than the frontend. It also keeps option C open for later.

---

## 5. The recommended architecture

> **Moved to [ARCHITECTURE.md](ARCHITECTURE.md)** so the design has one home. That document has the picture, every part with its *what* and *why*, the port interfaces, 14 flow diagrams, the code layout, and errors and outcomes.

In short: **Ports & Adapters, in one process.**

- **Frontend:** `AgentTeam.Cli`.
- **API:** `TeamApi`, the only way into the core, with five use cases.
- **Logic (core):** Workflow → Agents → Domain. It references nothing.
- **Outside systems:** each sits behind a port the core owns: `ITaskBoard` (your "DB"), `IAgentRuntime` (herdr), `ISourceControl` (git), `ICodeHost` (gh), `IShell`, `IRunStore`, `IOperator` (you).
- **Composition:** one file, `Composition.cs`, picks the adapters from config.sh.

---

## 6. Code layout

> Moved to [ARCHITECTURE.md §6](ARCHITECTURE.md#6-code-layout).

---

## 7. Modularity check: what a change touches

| Change | Files added | Files changed | Not touched |
|---|---|---|---|
| tasks.json → Jira | `Adapters/Board.Jira/JiraBoard.cs` | `Composition.cs` (+1 case), `config.sh` (`BOARD=jira`, `JIRA_URL`, `JIRA_PROJECT`) | Core, Cli commands, other adapters |
| herdr → tmux or a headless CLI | `Adapters/Runtime.Tmux/…` | `Composition.cs`, `config.sh` | same |
| gh → GitLab | `Adapters/CodeHost.GitLab/…` | `Composition.cs`, `config.sh` | same |
| Add a web dashboard | `AgentTeam.Web/` (calls `TeamApi`, implements `IOperator`) | none | Core, adapters |
| New agent handoff format (e.g. JSON) | none | `Core/Agents/` only | Workflow, adapters, Cli |

If a future change needs more than its row in this table, the design has a leak. Then we fix the design, not just the code.

---

## 8. Build plan

Each phase ends with something that builds and is tested. The finish line is the v1 self-test passing.

| Phase | What we build | Done when |
|---|---|---|
| 0 | Decide the open questions in §9. `git init`. Copy `selftest.sh` and `fake-bin/` into `tests/selftest/`. | The decisions are logged in §11. |
| 1 | The skeleton: 3 projects + tests, strict build settings, `bin/team` building the Cli, empty ports. | `bin/team help` works and the architecture test passes. |
| 2 | Domain: `PlanValidator`, `Waves`, `RunState` transitions, `Names`, first-line parsing. | Unit tests cover every v1 plan rule and every wave case. |
| 3 | Adapters: `JsonFileBoard` (v1 tasks.json format, byte for byte), `FileRunStore`, `ConfigSh`, `Shell`, `GitSourceControl`, `GitHubCli`, `HerdrRuntime`. | Adapter tests pass against temp dirs and the fake binaries. `team board` and `team add` work. |
| 4 | Agents and workflow: `FileHandoffAgents`, `DevQaLoop`, the stages, `TaskRunner`. | Workflow tests pass with a scripted `IAgentTeam`. They cover QA failing twice then passing, a merge conflict, review CHANGES, a blocked dev, and resuming from every stage. |
| 5 | Api and Cli: `TeamApi`, the commands, `ConsoleOperator`, `clean`, `doctor`. | **The v1 self-test passes unchanged: 55/55.** |
| 6 | Docs: README, ARCHITECTURE, flow diagrams. Then remove `.team/` (v1). | A new reader can get from ARCHITECTURE.md to any behaviour in one step. |
| 7 (optional) | Prove the swap with a second board adapter, e.g. GitHub Issues via gh, or a stub. | Only the files in that row of §7 changed. |

---

## 9. Open decisions (your call)

1. **Where v2 lives.** *Recommended:* at the root of this folder, laid out exactly like the `.team/` folder that users install ([ARCHITECTURE.md §6](ARCHITECTURE.md#6-code-layout)). v1 stays in `.team/` as a reference until Phase 6.
2. **The tasks.json format.** *Recommended:* keep it identical, with subtasks still shown there as a copy written by the core. Existing boards and the self-test keep working. *Alternative:* tasks.json holds only tasks, and subtask progress lives only in `runs/<t>/state.json`. That makes simpler adapters, but `team board` would read subtasks from somewhere else.
3. **Projects.** *Recommended:* 3 projects (Core, Adapters, Cli) + tests. *Alternative:* 1 project with folders and an architecture test. That's fewer files but a weaker guarantee.
4. **Unit-test framework.** v1 has no NuGet packages at all. *Recommended:* keep the *tool* free of packages, and allow xUnit in the test project only. That needs one online `dotnet restore`.
5. **config.sh.** *Recommended:* keep it, since users know it and bash evaluates it, and add `BOARD`, `RUNTIME` and `CODE_HOST`. *Alternative:* `team.json`.
6. **Log wording.** The self-test greps about 20 exact phrases, such as `wave: s1 s2`, `QA FAIL (round 1)`, `NEEDS YOU: qa-t1-s2`, `test gate FAILED`, `plan-t1 stopped early`, `already has a PR`. *Recommended:* keep the wording, so the test stays unchanged.

---

## 10. v1 quirks found while reading (keep or fix?)

- **`team run` without an ID always exits 0,** even when the task ends blocked. `Cli/RunCommand.cs:55` ignores the result. With an ID, a blocked task exits 1. *Recommended:* fix it, so the command exits 1 if any task ended blocked.
- **An approved task whose branch is gone reruns the whole pipeline** against a fresh branch: it reuses the plan, sees every subtask as merged, and reviews an empty diff (`Pipeline/TaskPipeline.cs:31-38`). *Recommended:* fix it, so it stops as blocked with "branch team/t1 is gone; `team clean T1 --reset` to start over".
- **`START_TIMEOUT_MS` and `BLOCK_POLL_S` are read but not documented** in config.sh. *Recommended:* document them in a herdr section.
- **`PlanReader.Read` parses plan.json twice.** It's harmless and goes away with `PlanValidator`.
- **Resuming after a review block reruns the integration gate** and starts the review again at round 1. *Recommended:* keep it, because it's simple and safe.

---

## 11. Decision log

| # | Date | Decision | Why |
|---|---|---|---|
| | | | |

---

## Appendix A: v1 behaviour we must keep (parity checklist)

### Commands
`team <cmd>`. With no command it runs `board`. `status` is an alias for `board`. `help`, `-h` and `--help` work outside a repository.

- **`board`**: one line per task (`id status title → pr`) and one indented line per subtask.
- **`add "title" ["desc"]`**:
  - The id is `T<highest+1>`, the priority is the task count + 1, and the status is `todo`.
  - Prints the "edit tasks.json to add acceptance criteria" hint.
- **`run [ID] [--yes|-y] [--all]`**:
  - With no ID it runs the next `todo` task by priority. `--all` repeats until none is left.
  - Needs `herdr` and `git`. It warns when it runs outside herdr (`HERDR_ENV != 1`).
  - Adds `.team/io/` and `.team/runs/` to `.git/info/exclude`.
- **`clean ID [--reset]`**:
  - Closes every herdr workspace of the task, removes its worktrees, prunes, and deletes the `team/<t>-*` branches.
  - Keeps `team/<t>` and the reports.
  - `--reset` also deletes `team/<t>` and the run folder, and sets the task back to todo with no subtasks, branch or PR.
- **`doctor`**:
  - git and herdr must be installed (FAIL if not). It warns about gh (installed, logged in), the remote, and an empty `TEST_CMD`.
  - Checks that herdr answers.
  - For each distinct `(kind, args)` it does one start and one one-line file assignment.
  - Warns when it can't read herdr's status field. Cleans up after itself.
- **Exit codes:** 0 OK. 1 for `ERROR:`, a blocked task or a failed PR. 130 for Ctrl+C, and the agents keep running.

### A run (it can resume at every step)
- **Resume guards.** A task that is already `pr_open` prints "already has a PR" and exits 0. An `approved` task with saved PR text and an existing branch retries only the push and the PR.
- **Base branch.** `BASE_BRANCH`, else the one remembered from the first run, else the current branch. A detached HEAD is an error.
- **Worktrees.**
  - The task's own worktree is `team/<slug>` in `WORKTREE_ROOT` (default `../<repo>-worktrees/<slug>`).
  - `SETUP_CMD` runs once per new worktree.
  - Every worktree gets `.team/io/GUIDELINES.md`, with an "Also read" line for each `GUIDELINES` file that exists, and `.team/io/scratch/`. `task.md` is written into the task's worktree.
- **Plan.**
  - Reuse a valid `runs/<t>/plan.json`, otherwise give the planner a turn.
  - A valid plan is JSON with ids `s1…`, a title, a description, ≥1 acceptance criterion, dependencies that name other subtasks, and no more than `MAX_SUBTASKS` subtasks. A validation problem is sent back as the nudge.
  - Any code changes the planner made are discarded.
  - A `BLOCKED:` subtask → an alert, the plan is moved to `plan.blocked.json`, and the task is blocked.
  - Subtasks go on the board only if none of them has started. Unfinished ones are reset to todo. The outline is printed.
- **Approval.** This applies when `APPROVE_PLAN=1`, `--yes` isn't given and the plan wasn't approved before. With no TTY the run stops with status `planned`. With a TTY it asks `Start the developers on this plan? [y/N]`.
- **Build.**
  - A wave is the todo subtasks whose dependencies are merged, up to `MAX_PARALLEL`, run in parallel.
  - Each subtask gets worktree `team/<slug>-<sid>`, branched from `team/<slug>`, with `<sid>-spec.md`.
  - Passed subtasks are merged one at a time in plan order (`--no-ff`, message `Merge s1: title`).
  - On a conflict the merge is aborted and a merge-fix job `<sid>m` runs; its branch must contain `team/<slug>`. Then the merge is tried again.
  - If nothing is ready → an alert and the task is blocked.
- **Dev ⇄ QA**, per job, up to `MAX_QA_ROUNDS`:
  1. **Dev turn.** It's finished when the note's first line is `STATUS: DONE`, the tree is clean, there are new commits (round 1: since the diff base; later rounds: HEAD moved), and any required ref is merged. `STATUS: BLOCKED` → an alert and the job stops.
  2. **Test gate.** The orchestrator runs `TEST_CMD` itself, with output in `<job>-gate-r<n>.log`, and discards any leftovers. A failure sends the log back to the dev.
  3. **QA turn.** QA is read-only. It gets its previous report on a re-test, and a scratch dir. It answers `VERDICT: PASS|FAIL`, and its changes are discarded.
  4. When the rounds run out → an alert.
- **Review.**
  - `TEST_CMD` runs on the merged branch (output in `int-gate.log`). A failure → fix job `fix0`.
  - Then the reviewer's turn, read-only. `VERDICT: APPROVE` (which requires `pr.md`), or `CHANGES` → fix job `fix<n>` on the task branch, with agents `dev-<slug>-fix` and `qa-<slug>-fix`.
  - Up to `MAX_REVIEW_ROUNDS`, then an alert.
- **Publish.**
  - Skipped with a message when `OPEN_PR=0`, there's no remote, or gh isn't installed. The status becomes approved, exit 0.
  - Otherwise `git push -u`, then `gh pr create`:
    - The PR title is the first line of `pr.md`, falling back to `T1: title`.
    - The body is the rest of `pr.md`, saved as `reports/pr-body.md`.
    - `--draft` is added if `PR_DRAFT=1`.
    - The PR URL is the last line of gh's output.
  - Failure → status approved, exit 1, and a retry hint. Success → `pr_open` and the URL go on the board.

### Agent turns
- **The assignment.** The file is `.team/io/<name>-task.md`: the role file, `# Your assignment`, the instructions and the guidelines line. The prompt is `Read the file … and follow it exactly. It contains your role and your assignment.`
- **Waiting.**
  - The turn waits until herdr reports idle or done.
  - Blocked → `!! NEEDS YOU`, the bell and `NOTIFY_CMD`. Time spent blocked doesn't count against the timeout.
  - `agent_blocked` when sending the prompt → wait up to 15 min.
  - `unknown` 3 times in a row → go and check the files.
  - An unrecognised status field → treat it as idle and warn once.
  - The agent has gone → the turn fails. `TURN_TIMEOUT_MIN` is the time limit.
- **Checking.**
  - The turn check decides whether the turn is finished. An unfinished turn gets a nudge with the missing sentence, up to `NUDGES` times.
  - First lines may have markdown decoration (`**VERDICT: PASS**`).
  - Notes and reports are copied to `runs/<t>/reports/`.

### herdr layout
- **Workspaces.** There's one workspace per task, called `team <slug>`. It's recreated if you closed it by hand. Its ids are remembered in `runs/<t>/panes/`, and the self-test reads `panes/task.cur`.
- **Tabs.**
  - Each agent gets its own tab, labelled with the agent's name and opened in its worktree.
  - The agent is started with `--kind`, `--pane` and `--timeout`, plus `-- <args>` only when args are set.
  - A startup screen (trust this folder? login?) → an alert, then wait up to 15 min.
- **Names:** `plan-<slug>`, `dev-<slug>-<sid|fix>`, `qa-<slug>-<sid|fix>`, `rev-<slug>`.

### Files and names that agents and the self-test rely on
- **`tasks.json`:**
  - snake_case keys
  - task statuses `todo planning planned in_progress review approved pr_open blocked`
  - subtask statuses `todo dev qa merged blocked`
  - unknown fields are kept
  - writes are atomic
- **`plan.json`** follows the schema in `roles/planner.md`.
- **io file names:** `task.md`, `plan.json`, `plan-task.md`, `GUIDELINES.md`, `scratch/`, `<job>-spec.md`, `<job>-dev-r<n>-task.md`, `<job>-dev-r<n>.md`, `<job>-gate-r<n>.log`, `<job>-qa-r<n>-task.md`, `<job>-qa-r<n>.md`, `review-r<n>-task.md`, `review-r<n>.md`, `pr.md`, `int-gate.log`.
- **`runs/<t>/`:** `plan.json`, `run.log`, `reports/`, `logs/` (agent start output, setup logs), `panes/`. In v2 the `state/` folder becomes `state.json`; it's internal and no test reads it.
- **`bin/team`:** the first command builds into a cache folder outside the repo, and it rebuilds when any source file changes. It needs the .NET SDK 8 or newer.
