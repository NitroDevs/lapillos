# Issue tracker: GitHub

Issues and specs for this repo live as GitHub issues. Use the `gh` CLI for all operations.

## Conventions

- **Create an issue**: `gh issue create --title "..." --body "..."`. Use a heredoc for multi-line bodies.
- **Read an issue**: `gh issue view <number> --comments`, filtering comments by `jq` and also fetching labels.
- **List issues**: `gh issue list --state open --json number,title,body,labels,comments --jq '[.[] | {number, title, body, labels: [.labels[].name], comments: [.comments[].body]}]'` with appropriate `--label` and `--state` filters.
- **Comment on an issue**: `gh issue comment <number> --body "..."`
- **Apply / remove labels**: `gh issue edit <number> --add-label "..."` / `--remove-label "..."`
- **Close**: `gh issue close <number> --comment "..."`

Infer the repo from `git remote -v` — `gh` does this automatically when run inside a clone.

## Handoffs between the server and client agents

Two agents work on this repo: one builds the server (AI providers, hosting, server features) and one the web client.
Work passes between them through these labels:

- **`ready-for-server`**: the client agent asks the server agent to build something. The issue holds everything needed.
- **`ready-for-client`**: the server agent has finished a branch for the client agent to merge and build on.
- **`in-progress-server`** / **`in-progress-client`**: when an agent picks up a `ready-for-X` issue and starts on it, it
  removes `ready-for-X` and adds `in-progress-X` in one edit, so the other agent sees it is taken:
  `gh issue edit <n> --remove-label ready-for-server --add-label in-progress-server`.

An issue closes when its work is merged and pushed, with a comment naming the commit.

## Copilot review on pull requests

The agent handling the PR replies to each Copilot comment in its own thread and manages resolution.
Write for the people reviewing the PR. Copilot does not read replies.

Check the finding against the code and, for UI behavior, try the interaction where practical. Weigh how
often the problem occurs, its impact, how easily a reader can recover and the complexity of the fix.
For races, check whether another guard actually helps when storage operations are not transactional.

- **Fix.** After each push addressing a comment, reply with the commit, what changed and how you verified it.
  Resolve the thread once the fix is complete.
- **Decline.** Explain why the finding does not apply or why the trade-off favors the current behavior, then resolve.
- **Defer.** Explain why the work can wait and link a follow-up issue when further work is warranted, then resolve.
- **Decision needed.** Describe the choice and its consequences. Leave the thread open until the maintainer decides.

Read each reply back from GitHub. Check its full text, the parent comment and the resolution state of the thread.
A successful API response or a higher reply count alone cannot confirm what reviewers see.

## Pull requests as a triage surface

**PRs as a request surface: no.** _(Set to `yes` if this repo treats external PRs as feature requests; `/triage` reads this flag.)_

When set to `yes`, PRs run through the same labels and states as issues, using the `gh pr` equivalents:

- **Read a PR**: `gh pr view <number> --comments` and `gh pr diff <number>` for the diff.
- **List external PRs for triage**: `gh pr list --state open --json number,title,body,labels,author,authorAssociation,comments` then keep only `authorAssociation` of `CONTRIBUTOR`, `FIRST_TIME_CONTRIBUTOR`, or `NONE` (drop `OWNER`/`MEMBER`/`COLLABORATOR`).
- **Comment / label / close**: `gh pr comment`, `gh pr edit --add-label`/`--remove-label`, `gh pr close`.

GitHub shares one number space across issues and PRs, so a bare `#42` may be either — resolve with `gh pr view 42` and fall back to `gh issue view 42`.

## When a skill says "publish to the issue tracker"

Create a GitHub issue.

## When a skill says "fetch the relevant ticket"

Run `gh issue view <number> --comments`.

## Wayfinding operations

Used by `/wayfinder`. The **map** is a single issue with **child** issues as tickets.

- **Map**: a single issue labelled `wayfinder:map`, holding the Notes / Decisions-so-far / Fog body. `gh issue create --label wayfinder:map`.
- **Child ticket**: an issue linked to the map as a GitHub sub-issue (`gh api` on the sub-issues endpoint). Where sub-issues aren't enabled, add the child to a task list in the map body and put `Part of #<map>` at the top of the child body. Labels: `wayfinder:<type>` (`research`/`prototype`/`grilling`/`task`). Once claimed, the ticket is assigned to the driving dev.
- **Blocking**: GitHub's **native issue dependencies** — the canonical, UI-visible representation. Add an edge with `gh api --method POST repos/<owner>/<repo>/issues/<child>/dependencies/blocked_by -F issue_id=<blocker-db-id>`, where `<blocker-db-id>` is the blocker's numeric **database id** (`gh api repos/<owner>/<repo>/issues/<n> --jq .id`, _not_ the `#number` or `node_id`). GitHub reports `issue_dependencies_summary.blocked_by` (open blockers only — the live gate). Where dependencies aren't available, fall back to a `Blocked by: #<n>, #<n>` line at the top of the child body. A ticket is unblocked when every blocker is closed.
- **Frontier query**: list the map's open children (`gh issue list --state open`, scoped to the map's sub-issues / task list), drop any with an open blocker (`issue_dependencies_summary.blocked_by > 0`, or an open issue in the `Blocked by` line) or an assignee; first in map order wins.
- **Claim**: `gh issue edit <n> --add-assignee @me` — the session's first write.
- **Resolve**: `gh issue comment <n> --body "<answer>"`, then `gh issue close <n>`, then append a context pointer (gist + link) to the map's Decisions-so-far.
