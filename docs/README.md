# Agent Team

`team` runs a small team of AI coding agents (a planner, developers, testers and a reviewer) on a task board, inside
[herdr](https://herdr.dev). You write tasks and approve plans; the team plans, builds, tests and reviews each one and
opens a pull request for you to merge.

The repository is the tool. Copy it into a repository as `.team/` (see [Install](#what-the-user-needs-and-how-they-install-it)).

- **Commands:** `.team/bin/team help`.
- **How a run flows:** [flow/](flow/) ([pipeline](flow/1-pipeline.md), [dev ⇄ QA loop](flow/2-dev-qa-loop.md), [one turn](flow/3-one-turn.md)).
- **How it's built:** [ARCHITECTURE.md](ARCHITECTURE.md) (structure) and [SPEC.md](SPEC.md) (every behaviour, file format and message).

## What Agent Team does

Agent Team is a command-line tool, `team`, that runs a small team of AI coding agents on a task board, inside **herdr** (a terminal multiplexer for coding agents). One person writes tasks; the team plans, builds, tests and reviews each one; the person approves the plan and merges the resulting pull request.

```
tasks.json ─► PLANNER ─► you approve ─► ┌─ DEV ⇄ QA ─┐ (one pair per subtask,   ─► REVIEWER ─► PR
  (board)      plan.json                 └─ DEV ⇄ QA ─┘  each in its own worktree)     ⇅
                                              merge into team/<task>                DEV ⇄ QA (fixes)
```

For each task:
1. **Start checks.** The tool makes sure the base branch is current and its tests pass, before any agent works.
2. **Plan.** A planner agent splits the task into 1–5 subtasks with acceptance criteria and dependencies, and writes `plan.json`.
3. **Approve.** The tool shows you the plan and waits for your OK (unless told not to).
4. **Build.** Subtasks that don't depend on each other run **in parallel**, each in its own git worktree, each with its own developer agent and tester agent. A developer builds and commits; the tool runs the project's tests itself; an independent QA agent checks every acceptance criterion and hunts for bugs. A failed test run or a QA failure goes back to the developer, up to a limit.
5. **Merge.** Passed subtasks are merged into the task's branch `team/<task>`. A merge conflict goes back to that subtask's developer, then through QA again.
6. **Review.** The tests run on the merged branch. A reviewer agent checks the whole change against the project's guidelines. Requested changes go to a fix developer, then QA, then back to review.
7. **Publish.** The tool pushes `team/<task>` and opens a pull request with the reviewer's text.

`main` is never touched. Everything lands on `team/<task>` and reaches `main` only through the PR you merge.

**What makes it trustworthy:**
- **Files and git decide, never the agent's words.** A turn is finished only when the expected file exists with the right first line, and git shows the expected state (committed, on the right branch, new commits). An agent that stops early is **nudged** with one sentence saying what's missing.
- **The tool runs the tests itself.** It never trusts an agent's claim that tests pass.
- **Read-only roles leave no trace.** Whatever the planner, QA or the reviewer changes (files or commits) is undone.
- **Everything resumes.** Running the same task again continues where it stopped.
- **It calls you when it needs you:** a permission prompt in an agent's tab, a plan to approve, a task that can't go on. A `!! NEEDS YOU` line, the terminal bell, and an optional notify command.

**Where you watch it.** Each task gets one herdr workspace, `team <task>`. Every agent runs in its own tab there, labelled with its name (`plan-t1`, `dev-t1-s1`, `qa-t1-s1`, `rev-t1`, …) and opened in that agent's worktree. You can watch any agent and answer it in its tab. The `team` command itself runs in a herdr pane at the repository root and prints timestamped progress.

**What v2 is.** v1 was a working C# program with the same behaviour, built as one project with the logic tangled into the terminal and herdr. v2 rebuilds it with a **Ports & Adapters** structure ([ARCHITECTURE.md](ARCHITECTURE.md)), keeps every behaviour of v1 except a list of deliberate fixes ([Upgrading from v1](#upgrading-from-v1)), and is proven by v1's end-to-end self-test.

## Words used

| Word | Meaning |
|---|---|
| **Task** | One item on the board, e.g. `T1: Add rate limiting`. Has a title, description, acceptance criteria, priority, status. |
| **Board** | Where tasks live. Today `.team/tasks.json` (local, not committed). Later possibly Jira or GitHub Issues. Shows a *copy* of each run's progress. |
| **Slug** | The task id made safe for names: `T1` → `t1`, `PROJ-12` → `proj-12`. Used in branches, folders and agent names. |
| **Run** | Everything the tool does for one task, possibly across several `team run` commands. Its memory is `RunState`, saved as `.team/runs/<slug>/state.json`. |
| **Attempt** | One `team run` of a run. A resumed run is a new attempt. |
| **Stage** | Where a run stands: `Planning → AwaitingApproval → Building → Reviewing → Publishing → Done`. *Blocked* is a flag on the current stage, not a stage. |
| **Subtask** | One piece of the plan: `s1`, `s2`, … Built on branch `team/<slug>-<sid>` in its own worktree. |
| **Integration branch** | `team/<slug>`: the task's branch. Subtasks merge into it; review fixes are made on it; it becomes the PR. Its worktree is the **task worktree**. |
| **Job** | One unit of developer ⇄ QA work: a subtask (`s1`), a merge fix (`s1m`), or a review fix (`fix0`, `fix1`, …). |
| **Turn** | One assignment given to one agent, until it answers (or gives up). Has nudges. |
| **Round** | One developer turn + test run + QA turn inside a job. Limited by `MAX_QA_ROUNDS`. Review rounds are limited by `MAX_REVIEW_ROUNDS`. |
| **Wave** | The subtasks that run in parallel: those whose dependencies are merged, up to `MAX_PARALLEL`. |
| **Nudge** | A follow-up prompt to an agent that stopped early: "You stopped before … was complete: <what's missing>. Finish it now." |
| **Handoff files** | The files under `.team/io/` in a worktree: assignments the tool writes, answers the agents write. Never committed. |
| **Role** | Planner, Developer, QA, Reviewer. Each has a role file in `.team/roles/` and is played by an agent *kind* (claude, codex, …). |
| **Outcome** | How a run ends: `Done`, `Paused`, `Blocked` or `Failed`. |

## What the user needs, and how they install it

**On the machine:** herdr (running), git, the .NET SDK 8 or newer, and optionally `gh` logged in (`gh auth login`) for pull requests.

**Install, once per repository:**
1. Copy the tool's folder into the repository root as `.team/`. (This repository's root *is* that folder.)
2. Edit `.team/config.sh`: set `TEST_CMD` and `SETUP_CMD` for the project, and choose which agent plays each role (the comments in `config.sh` explain every key).
3. Replace the examples in `.team/docs/GUIDELINES.md` with the project's real rules. The reviewer enforces them.
4. Commit `.team/` (the tool, config, roles, guidelines). Don't commit `tasks.json`, `config.local.sh`, `io/` or `runs/`; the tool keeps them out of git itself.
5. From a herdr pane at the repository root: `.team/bin/team doctor`. It starts each configured agent, gives it a one-line file assignment and checks the answer, so flag or login problems show up in a minute.

The first `team` command builds the C# program (a few seconds) into a cache folder outside the repository; later commands start in well under a second. Editing any source file triggers a rebuild on the next command.

**Typical use:**
```
.team/bin/team add "Add rate limiting to the API" "Why, and any pointers"
.team/bin/team run            # next todo task; stops to show you the plan
.team/bin/team run T2 --yes   # a specific task, no plan approval stop
.team/bin/team run --all      # every todo task, one after another (independent tasks only)
.team/bin/team board          # where everything stands
.team/bin/team answer T2 "Use Redis; keep the old endpoint"   # answer a question, then team run T2
.team/bin/team clean T2       # close its workspace, remove its worktrees
.team/bin/team doctor         # check herdr, git and your agents
```
Acceptance criteria are written into `tasks.json` for each task by hand. They are what the planner splits up and what QA tests against.

### A task on the board

`tasks.json` is your local board. `team add` creates it; add acceptance criteria by hand:

```json
{
  "tasks": [
    {
      "id": "T1",
      "title": "Example: add a /health endpoint",
      "description": "Replace this with a real task. Say what you want and why; point at files or docs if you know them.",
      "acceptance": [
        "GET /health returns 200 with {\"status\":\"ok\"}",
        "Covered by an automated test"
      ],
      "priority": 1,
      "status": "todo",
      "subtasks": [],
      "branch": null,
      "pr": null
    }
  ]
}
```

## Upgrading from v1

Everything a v1 user will notice, in one place, with the reason. [SPEC.md](SPEC.md) specifies each one where it's marked **[v2]**.

**To upgrade:** replace `.team/`'s `bin/`, `src/`, `roles/dev.md` and `docs/` with v2's (v1's `README.md`, `flow/` and `test/` are now `docs/README.md`, `docs/flow/` and `tests/selftest/`), move your `GUIDELINES.md` over v2's `docs/GUIDELINES.md`, add the new keys from v2's `config.sh` to yours (all have defaults, so this is optional), and if git tracks `.team/tasks.json`, run `git rm --cached .team/tasks.json` once.

### Commands and flags

- **New: `team answer T1 [job] "text"`.** Answers the planner's questions or a blocked job, and the next `team run T1` hands the answer over. *Why:* before, the only way back was editing files, or typing into an agent's tab, which the next assignment knew nothing about.
- **New: `team run --skip-baseline`.** Skips the test run on main, for a task that fixes failing tests.
- **`team` inside a worktree** runs the main checkout's copy of the tool, with the main checkout's board. *Why:* v1 used that branch's copy and board, and `team run` there created a second worktrees folder.
- **One process per task.** A second `team run T1`, or `team clean T1`, is refused while T1 runs. *Why:* nothing stopped two runs of one task, and two processes could overwrite each other's board writes.
- **`--all`** is for independent tasks. It skips a task whose run has started, never runs one task twice, and stops when the problem is the repository's (a stale main, failing tests on main, agents that can't work). *Why:* a finished task set back to `todo` by hand would otherwise be picked again forever.
- **`team run` without an ID** exits 1 when a task ended blocked or failed. *Why:* v1 always exited 0, so scripts couldn't tell.
- **`team clean`** deletes exactly the task's own branches and worktrees. `--reset` warns when `team/<t>` is still on the remote. *Why:* v1 matched by prefix, so `team clean api` deleted task `api-v2`'s integration branch, with all its merged work.
- **`team doctor`** also warns when main is behind `origin/main` and when git tracks tasks.json. It FAILs when git has no identity for commits, and when config.sh holds a `_TOKEN`, `_SECRET` or `_PASSWORD` key. *Why:* without an identity, the first merge fails after all the agents' work; a token in config.sh would be committed.

### Files and settings

- **tasks.json is local and not committed.** `team add` creates it. If git tracks it, run `git rm --cached .team/tasks.json` once. *Why:* committed, every status change left main dirty, and if main only takes PRs the change reached no one.
- **`config.local.sh`** (optional, not committed) and then the environment override config.sh. Secrets and personal settings go there.
- **New keys:** `BOARD`, `RUNTIME`, `CODE_HOST`, `TEST_TIMEOUT_MIN` (20), `SETUP_TIMEOUT_MIN` (30), `SERIAL_TESTS` (0), `ALLOW_TEAM_EDITS` (0), and in the herdr section `NEEDS_YOU_MAX_MIN` (0 = no limit), `START_TIMEOUT_MS` (60000) and `BLOCK_POLL_S` (15).
- **`runs/<t>/`:** `state.json` replaces v1's `state/` folder and marker files. `attempts/<n>/` keeps earlier attempts' reports and logs. *Why:* a rerun started the round numbers at 1 again and overwrote the earlier reports.
- **herdr agent names** carry a repository prefix in `herdr agent list` (`t3f2a-dev-t1-s1`). Tabs, alerts and logs keep the short names. *Why:* herdr names are unique per server, so a second project's T1 reused the first project's agents, working in the wrong repository.
- **`roles/dev.md`** gains `STATUS: NO_CHANGE` and the rule not to change `.team/`. The other role files are unchanged.
- **`GUIDELINES.md` is now `docs/GUIDELINES.md`**, next to the README and the flow diagrams. *Why:* every document is in one folder, and the top of `.team/` keeps only what the tool runs.
- **`tasks.json.lock`** sits next to the board (kept out of git). *Why:* it lets two `team` processes write the board without losing each other's changes.
- **Runs in progress don't carry over.** v2 keeps a run's progress in `runs/<t>/state.json`, not in v1's marker files. Finish a run with v1 before upgrading, or start it over with `team clean <ID> --reset`.

### A run

- **Start checks before the planner.** A new run stops, with nothing saved and the task still `todo`, when main is behind `origin/main`, when `TEST_CMD` fails on main, or when `team/<t>` exists only on the remote. *Why:* tests that already failed on main used up every subtask's QA rounds; a stale main built T2 without T1's merged work; a leftover remote branch rejected the push at the very end.
- **Time limits.** `TEST_CMD` and `SETUP_CMD` are stopped at their limit, with their child processes, and run with `CI=true` and no input. A test timeout counts as a failed round. *Why:* a watch mode or one hanging test froze the run with no message.
- **Setup** is redone after a failure or an interruption. *Why:* v1 took an existing folder as set up, and built in a half-set-up worktree.
- **The plan** may not contain dependency cycles, and your edits to plan.json are checked before they're used. *Why:* a cycle stopped the build later with "none ready", and a broken edit failed far from its cause.
- **Merges.** A merge that fails for a reason other than a conflict blocks the subtask with git's message. A merged subtask's agents are closed and its worktree is removed. *Why:* v1 sent a developer to fix a conflict that didn't exist, and kept about 14 agent sessions and 6 worktrees for a 5-subtask task until `team clean`.
- **Errors.** An unexpected error blocks only its own subtask. Agents that produce nothing at all (a usage limit, an expired login) end the run as failed, with nothing blocked. *Why:* one exception lost the results of the whole wave, and a usage limit blocked subtask after subtask.
- **Resume.** A run whose branch `team/<t>` is gone stops as blocked. *Why:* v1 re-ran everything on a fresh branch and reviewed an empty diff.
- **Review.** The last round's CHANGES blocks the run without starting a fix. *Why:* that fix would have reached the branch unreviewed.
- **Publish.** A PR that's already open for the branch is reused. *Why:* a retry after gh had created the PR failed with "already exists".

### Agent turns

- **Read-only roles** (planner, QA, reviewer): their commits are undone too, not only their uncommitted changes, and they're nudged. *Why:* a commit the reviewer made just before approving reached the PR unreviewed.
- **Developers** must stay on their branch and may not commit under `.team/` (unless `ALLOW_TEAM_EDITS=1`). *Why:* work committed on another branch was lost at the merge, and a commit to `.team/` (say `TEST_CMD=true` in config.sh) would reach the PR.
- **Developers may answer `STATUS: NO_CHANGE`** with a reason; the tests and QA still run. It isn't allowed in a merge fix. *Why:* work that was already done blocked the subtask on every rerun, and the "no new commits" nudge invited a junk commit.
- **Waiting.** A prompt is never typed into a busy agent. `NEEDS_YOU_MAX_MIN` can limit how long a run waits for you. Every NEEDS YOU alert is also in run.log. *Why:* a resumed run typed into agents still working, and one permission prompt could stop an unattended `--all` run forever.

---

## Working on the tool itself

Build, test and documentation rules are in [AGENTS.md](../AGENTS.md) at the root.
