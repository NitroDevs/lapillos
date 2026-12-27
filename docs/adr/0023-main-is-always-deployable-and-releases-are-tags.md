# Main is always deployable, versions are set when a branch merges, and releases are tags

Accepted, 16 December 2026. Builds on [ADR 0021](0021-a-step-up-for-every-version-from-28.md): it says how a version is
raised; this says when a number is taken, and what gets deployed.

Lapillos runs on Fly with invited People, and from version 28 their database is kept. Until now, `main` was where work
landed, Fly was deployed with `fly deploy` from whatever was checked out, and the way to update at home was `git pull`
on `main`. Work comes from several branches at once, from the server and client agents and from Sean, and more than one
branch can raise the version: `concept-bridges` holds version 29 while `database-upgrades`, which it needs, is unmerged.
Two branches can't both have 29, a migration someone has run can't change, and a database must never meet a build that
calls its version something else.

- **`main` is always deployable.** Every commit on it has passed Checks, starts, and upgrades a database of every
  version from 28. Work lands only by pull request, from a branch, once its checks pass on the branch brought up to date
  with `main`. Nobody pushes to `main`, agents included, and Sean merges. Work not ready for People can still land, when
  it is off by a setting, as `Mcp__Enabled` is, or when nothing calls it yet, as an api the web app doesn't use.
- **A version number belongs to `main`, not to a branch.** A branch that changes what is stored takes the next number
  after `main`'s as a working number. If another branch takes it first, the one that merges second takes the next
  number free, when it is brought up to date, before it merges. Merge order sets the version.
- **Renumbering makes the migration again; it doesn't rename it.** EF Core orders migrations by the time in their id,
  and each keeps the whole model as it was when made, so one made on a branch knows nothing of what merged meanwhile,
  and may sort before it. Bringing such a branch up to date, take `main`'s migrations and model snapshot as they are,
  delete the branch's own migration, and add it again on top: `dotnet ef migrations add Version<n>`, as in
  [Development](../development.md#changing-what-is-stored). Then everything that carries the number moves with it:
  `DataVersion.Current` and its summary, the step's class, name and `From` (`Upgrade29To30`), its entry in
  `DatabaseUpgrades.BuiltIn`, the hash in `Layouts`, the test database (delete the branch's `v<n>.sql` and let the test
  write the new one from `main`'s newest, then add the branch's rows again), the version tests' numbers, the export
  test in `src/web/e2e/journeys.spec.ts`, `docs/journey.schema.json`'s title and description, and
  [Database versions](../database-versions.md). Git helps: `DataVersion.Current`, `Layouts` and the model snapshot
  conflict when two branches raise the version, so neither merges unnoticed.
- **Once on `main`, a migration, its step and its test database never change.** Anyone may have run them: Sean's own
  database, an agent's, a home server. A mistake is put right by a new version with a step of its own, as for the
  database on Fly.
- **Each change to what is stored keeps its own version, and a release may carry several.** A release from 28 to 33
  runs five steps when it starts, one after another, on one copy, before it serves a request. Folding them into one
  migration would save nothing the server or People notice, and would mean changing a migration after it is on `main`.
- **A release is a tag on `main`.** Sean tags a commit of `main` as `v<year>.<month>.<day>`, such as `v2026.12.16`,
  with `.2` after it for a second the same day, and makes a GitHub Release from it, its notes saying the version of the
  database and journey files it reads and the pull requests it holds. The app's own version is the tag; the data
  version stays its own number, as in [ADR 0002](0002-one-version-for-database-and-journey-files.md).
- **Only tags are deployed.** Fly is deployed from a checkout of a tag, not from a working copy, and a home server
  updates to the newest tag, not to `main`. Every step stays in the build, so any release from version 28 upgrades
  straight to the newest, skipping those between.

**The example journey is updated before each tag**, since 27 December 2026, so that what a release says of itself is right:
see [The example journey](../development.md#the-example-journey).

## How the agents and Sean work

- Each piece of work is a branch from `main`, named for what it does, as now. The server agent pushes its branch and
  opens a pull request for it, with the `ready-for-client` issue linking to it, as in
  [Issue tracker](../agents/issue-tracker.md). The client agent builds on the server's branch, or on `main` once it
  merges, and opens its own pull request.
- The server's pull request merges first when it stands alone, which an api the web app doesn't call yet does. It
  usually holds the change to what is stored, so it takes the number. The client's follows.
- The branch that merges second renumbers, as above, whoever made it. For a server branch that is the server agent,
  asked in its issue or pull request.
- ADRs take their number the same way: the next free on `main`, renumbered if another merges first. Two ADRs already
  share 0016, and 0013 was used on two branches; they stay as they are, since links point at them. A draft takes the
  next number free across `main` and the branches pushed, as this one did, which keeps two drafts apart while both are
  read; the number is still only settled when it merges.

## Considered

- **One version a release**, with the next release's version open on `main` and each change folded into its one
  migration until the tag. It gives the fewest numbers, but means changing migrations someone has run: Sean's database,
  the agents', anyone's on `main`. A database of version 29 from before a change, and the 29 after it, would have
  different tables and the server couldn't tell them apart.
- **Numbers reserved ahead**, such as an issue that hands each branch its number. Branches merge in an order no one
  knows ahead, so a branch with 30 could be ready before the one with 29, and wait for it.
- **Deploying `main` as it is**, with no tags. One command fewer, but a home server that pulls while work is half-merged
  gets it, and there is no name for what Fly is running.
- **A `release` branch** that only moves to tags, so that `git pull` keeps working at home. It is one more branch to
  keep, for one line of documentation saved.
- **Semantic versions**, such as `v0.4.0`. Nothing outside depends on the app's api, so there is no promise for the
  numbers to keep, and the data version already says what a database or file needs.

## Consequences

- Branch protection on `main`, Sean's to set: pull requests only, the `checks` and `image` jobs required, branches up to
  date before merging, no force pushes, no deleting it. No approvals are required, since no one can approve their own
  pull request.
- Pull requests merge with a merge commit, as before, so a branch's own commits stay as points to go back to.
- Fly is deployed by hand, `fly deploy --ha=false` from a checkout of the tag, for now. A workflow that deploys when a
  tag is pushed, with a Fly token kept in GitHub, can come once releases are routine.
- Every step from 28 stays in the build, so a release from any version since upgrades straight to the newest.
- Before opening or upgrading a database from version 28 through the build's current version, the server compares
  the full EF Core migration history with the migrations it expects for that version. If the history differs or
  can't be read, the server holds the database unchanged, even with automatic deletion enabled. See
  [Another build's migrations](../database-versions.md#another-builds-migrations).
- No image is published. A home server checks out the newest tag and builds it, as now from `main`.
- Give each branch its own database, such as `data/agent.db` for agents. A branch can upgrade the database it is
  given. If `main` later uses that version number for different migrations, the
  [startup guard](../database-versions.md#another-builds-migrations) holds the branch database. It can't undo
  the upgrade. Keep journey files exported from branch builds separate too.
- [Deploying](../deploying.md) and [Hosting at home](../hosting-at-home.md) change to deploy a tag, and the first release
  is the tag on the commit Fly runs now.
- When rolling back across a data version, an older build holds a newer database by default. Put the database set aside
  before the upgrade, `…-before-upgrade.db`, back in place with the older build, as in
  [Upgrades](../database-versions.md#upgrades).
- A fix can't be released from an old tag on a branch of its own if it changes what is stored: its number would clash
  with `main`'s. Fixes go through `main`, which is always deployable.
