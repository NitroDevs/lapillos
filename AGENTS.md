For domain terminology (Knowledge Journey, Concept, Exploration Status, Related Topic, Connection,
Asset, Source), read CONTEXT.md.

## Project Principles

- **Prototype velocity**: this project is in exploration/prototype phase — breaking changes are
  fine, no migration obligations, freedom to experiment over stability.
- **Commit discipline**: commit regularly, including spikes and abandoned directions, so rollback
  points exist across experiments.
- **Ubiquitous language**: code identifiers should match the terms in CONTEXT.md; flag and
  resolve mismatches rather than letting code and glossary drift apart.
- **Minimal dependencies**: prefer the standard library or existing project code; a new dependency
  needs a real justification, not just convenience.
- **Package rules**: follow "Packages" in docs/development.md: exact versions at least 7 days old unless they fix a
  vulnerability, lock files committed, no install scripts, actions and images pinned to exact content. .NET versions
  live in `Directory.Packages.props`, not in project files. Don't loosen a rule to get past an error; ask.
- **Simplicity first**: choose the simpler approach unless there's a concrete, stated reason it
  can't meet a real (not hypothetical) requirement.

## Workflow

Work is iterative Q&A-style collaboration directly against the running app, not upfront
specs. Decisions and their reasons go in `docs/adr/`, plans and ideas not built yet in
`docs/ideas.md`, and how things work now in `docs/*.md`. The original spec-kit documents and the
research reports were folded into those and removed; git history keeps them.

## Branches and releases

Follow [ADR 0023](docs/adr/0023-main-is-always-deployable-and-releases-are-tags.md): `main` is always deployable.
Work lands only by pull request from a branch, merged with a merge commit once its checks pass up to date with `main`;
never push to `main`. A branch that changes what is stored takes the next data version after `main`'s, and renumbers by
making its migration again if another branch takes that number first. A migration, its step and its test database never
change once on `main`. Releases are tags, `v<year>.<month>.<day>`, and only tags are deployed. Before tagging one, bring
the example journey up to date: see "The example journey" in docs/development.md.

## Before committing

Lint and format what you changed, and fix what they find, before each commit. CI fails on any of it:

```powershell
dotnet build Lapillos.slnx -warnaserror
dotnet format Lapillos.slnx --verify-no-changes
npm --prefix src/web run lint
npm --prefix src/web run format:check
```

`dotnet format Lapillos.slnx` and `npm --prefix src/web run format` fix formatting; check `dotnet format`'s changes, as
some of its fixes change behaviour. Don't turn a rule off or suppress a finding to get past it without a reason written
beside it. See "Linting and formatting" in docs/development.md.
## Running the app

Run the app through Aspire for local development and testing, not by starting the server and the web app yourself.
The AppHost starts the server (port 5180) and then the web app (port 5183, which sends `/api` to the server), and
marks each healthy only once it answers: the server at `/health`, the web app at `/`. The web app starts only after
the server is healthy, so a healthy `web` means the whole app is ready.

From the repository's root, where `aspire.config.json` names the AppHost:

```powershell
aspire start --non-interactive
aspire wait web
```

Then open http://localhost:5183. Afterwards:

- `aspire describe` shows each resource's state and health.
- `aspire logs server` (or `web`) shows a resource's logs, such as the setup link in sign-in's Links mode.
- `aspire stop` stops everything. Stop it before running the end-to-end tests, which start their own server and web
  app on the same ports.

The server reads its settings and user secrets as when run on its own, and environment variables set before
`aspire start` reach it. For testing, keep away from the user's own journeys and spend nothing on AI:

```powershell
$env:Database__Path = 'data/agent.db'
$env:LanguageModel = 'Scripted'
$env:Wikipedia__Scripted = 'true'
$env:Sources__Pages__Scripted = 'true'
```

`aspire.config.json` turns off Aspire's watch mode here: under `dotnet watch` the server fails to start. The web
packages aren't installed on each start: run `npm --prefix src/web ci` once, or start `web-installer` in the
dashboard. See [Getting started](docs/getting-started.md) for the rest.

## Agent skills

### Issues and pull requests

Use the `gh` CLI for NitroDevs/lapillos. Follow [issue and PR coordination](docs/agents/issue-tracker.md)
for handoffs and for replying to and resolving Copilot review threads.

### Domain docs

Single-context layout — `CONTEXT.md` + `docs/adr/` at the repo root. See `docs/agents/domain.md`.
