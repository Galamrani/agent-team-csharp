# Team configuration. Sourced by .team/bin/team (plain bash).

# --- Project -----------------------------------------------------------------
BASE_BRANCH=""          # branch PRs target. Empty = the branch checked out when you start a run.
SETUP_CMD=""            # run once in every new worktree, e.g. "npm ci" or "uv sync"
TEST_CMD=""             # the orchestrator runs this itself as a gate, e.g. "npm test". Empty = no gate.
WORKTREE_ROOT=""        # where worktrees go. Empty = ../<repo-name>-worktrees
GUIDELINES="AGENTS.md CLAUDE.md CONTRIBUTING.md"   # extra rule files (repo-relative) every agent must read, if they exist

# --- Who plays each role -----------------------------------------------------
# KIND is any agent herdr supports: claude, codex, pi, gemini, opencode, cursor, ...
# ARGS are passed to that agent's CLI unchanged (no quoted spaces).
# A reviewer/QA from a different vendor than the dev catches more.
PLANNER_KIND="claude";  PLANNER_ARGS="--permission-mode acceptEdits"
DEV_KIND="claude";      DEV_ARGS="--permission-mode acceptEdits"
QA_KIND="claude";       QA_ARGS="--permission-mode acceptEdits"
REVIEWER_KIND="claude"; REVIEWER_ARGS="--permission-mode acceptEdits"

# --- Limits ------------------------------------------------------------------
MAX_SUBTASKS=5          # planner may not split a task into more than this
MAX_PARALLEL=2          # devs working at the same time
MAX_QA_ROUNDS=3         # dev <-> QA loops per subtask before a human is called
MAX_REVIEW_ROUNDS=3     # reviewer <-> fix loops before a human is called
TURN_TIMEOUT_MIN=45     # longest a single agent turn may take
NUDGES=2                # times an agent is told "you stopped early" before giving up

# --- Human gates -------------------------------------------------------------
APPROVE_PLAN=1          # 1 = show the plan and wait for your OK before devs start
OPEN_PR=1               # 1 = push the branch and open a PR with gh when the reviewer approves
PR_DRAFT=0              # 1 = open it as a draft
REMOTE="origin"
NOTIFY_CMD=""           # optional, called with one message when an agent needs you,
                        # e.g. "notify-send Team" or "terminal-notifier -message"
