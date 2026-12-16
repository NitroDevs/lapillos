# One version number for the database and journey files

Accepted, 13 December 2026.

The database and exported journey files carry one version number, `DataVersion.Current`. The database keeps it in
SQLite's `user_version`, and a journey file as `"version"`. It goes on from the journey file's versions 5 to 7, so 8 is
the first to stamp a database.

- One number says what a build reads, whether it is given a database or a file, and moves with every change to either.
- Going on from 7, rather than starting a new count at 1, keeps files exported before meaning what they did.
- The server reads the version from the file's header without opening the database, and never changes a database of a
  version it can't use: it waits for the reader to delete or rename it, or for `Database:WhenUnsupported` to choose.

## Considered

- **Separate numbers** for the database's layout and the file's shape. Each would move only when its own part changed,
  but the two would have to be kept apart in every message and document, for no use yet.
- **EF Core's migration history** as the version. While there is one migration, replaced on every change, its id says
  nothing about the layout of a database made before.

## Consequences

- A change to the tables, or to the file's shape, raises the version. A test of the new database's layout fails until it
  does.
- A database made before versions has none, and is never used: there is no telling which layout it has.
- An upgrade from one version to the next is a step in `DatabaseUpgrades`, run on a copy. From version 28, the first
  database kept, every version comes with one, and EF Core keeps a migration for each version: see
  [ADR 0021](0021-a-step-up-for-every-version-from-28.md).
