<!--
Sync Impact Report
==================
Version change: (none) → 1.0.0
Modified principles: N/A — initial constitution creation
Added sections:
  - Core Principles (I–V)
  - Development Practices
  - Governance
Removed sections: N/A
Templates requiring updates:
  ✅ .specify/templates/plan-template.md — Constitution Check section is generic; compatible
  ✅ .specify/templates/spec-template.md — No constitution-specific gates required; compatible
  ✅ .specify/templates/tasks-template.md — Task phases align with prototype approach; compatible
Deferred TODOs: None
-->

# Lapillos Constitution

## Core Principles

### I. Prototype Velocity

This project is in an exploration and prototype phase. Backwards compatibility MUST NOT block
progress. Breaking changes are expected and acceptable at any time. There is no obligation to
migrate consumers of internal APIs, data structures, or interfaces when architectural decisions
change. Freedom to experiment takes precedence over stability guarantees.

### II. Commit Discipline

Changes MUST be committed regularly to preserve rollback points across experiments and
architectural iterations. Every meaningful increment of work—including spikes, failed experiments,
and abandoned directions—MUST be committed before discarding or pivoting. Small, descriptive
commits are preferred over large batched commits.

### III. Ubiquitous Language

The project MUST maintain a consistent ubiquitous language across all artifacts: code, specs,
plans, tasks, and documentation. When inconsistent or ambiguous domain terms are detected in any
artifact, agents and contributors MUST flag and recommend corrections before the work proceeds.
Domain concepts introduced in specs MUST be used verbatim in implementation identifiers (types,
functions, variables) unless a deliberate, documented mapping exists.

### IV. Minimal Dependencies

Third-party dependencies MUST be kept to a minimum. Before introducing a dependency, contributors
MUST evaluate whether the required functionality can be implemented with acceptable effort using
the standard library or existing project code. Dependencies that duplicate existing functionality
or add significant transitive complexity MUST be rejected.

### V. Simplicity First

Simpler technologies and approaches MUST be chosen over more complex alternatives unless there is
a clear, specific justification that the simpler option cannot meet a stated requirement.
Abstractions, frameworks, and architectural patterns MUST earn their place by solving a real,
present problem—not a hypothetical future one. YAGNI applies at all levels.

## Development Practices

Concrete practices that operationalize the core principles during day-to-day development.

- **Breaking changes**: During the prototype phase, breaking changes require no migration path.
  Document the change in the commit message so the before/after state is recoverable via git.
- **Commit cadence**: Commit after each meaningful increment—don't let exploratory work
  accumulate uncommitted. Prefer commits that are small enough to revert in isolation.
- **Language consistency**: When a spec introduces a domain term, that exact term MUST appear in
  code. If a deviation is necessary, document the mapping explicitly in the relevant plan or spec.
- **Dependency evaluation**: When adding a dependency, document the build-vs-buy decision in the
  relevant spec or plan artifact. Rejection of a dependency candidate is also worth recording.
- **Complexity justification**: Any violation of Simplicity First (Principle V) MUST be recorded
  in the plan's Complexity Tracking table with a clear rationale for why simpler alternatives
  were insufficient.

## Governance

This constitution supersedes all other project practices and guidelines and takes effect
immediately upon ratification.

**Amendment procedure**: Any core principle may be updated by revising this document and
incrementing the version according to the versioning policy below. No additional approval
process is required during the prototype phase—the author of the change is responsible for
communicating amendments to all contributors.

**Versioning policy**:
- MAJOR: Removal or redefinition of a core principle.
- MINOR: Addition of a new principle or material expansion of an existing one.
- PATCH: Clarifications, wording changes, and non-semantic refinements.

**Compliance**: All spec, plan, and task documents produced by agents MUST include a Constitution
Check section that verifies alignment with the active principles before work begins. Complexity
violations MUST be recorded in the plan's Complexity Tracking table.

**Version**: 1.0.0 | **Ratified**: 2026-06-13 | **Last Amended**: 2026-06-13
