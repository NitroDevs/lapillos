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
  vulnerability, lock files committed, no install scripts, actions and images pinned to exact content. Don't
  loosen a rule to get past an error; ask.
- **Simplicity first**: choose the simpler approach unless there's a concrete, stated reason it
  can't meet a real (not hypothetical) requirement.

## Workflow

This project previously used spec-kit (upfront spec/plan/data-model documents before writing
code). That's been retired in favor of iterative Q&A-style collaboration directly against the
running app — see `specs/001-concept-explorer/` for the historical v1 spec-kit artifacts, kept
as a snapshot of the original intent but no longer maintained or authoritative.

## Agent skills

### Issue tracker

Issues live in GitHub Issues for NitroDevs/lapillos, using the `gh` CLI. See
`docs/agents/issue-tracker.md`.

### Domain docs

Single-context layout — `CONTEXT.md` + `docs/adr/` at the repo root. See `docs/agents/domain.md`.
