# Store Knowledge Journeys as relational rows, in SQLite through EF Core

Accepted, 12 December 2026.

We expect mostly single-person deployments on inexpensive self-managed machines, with a few dozen Knowledge
Journeys started a day. Some will grow very large, with a lot of text per Concept, especially when used for
research. So journeys are stored as rows (journey, Concept, Section, Cross-link) in one SQLite file, through EF Core.

- A large map can load without its text, and each Concept's text is read when it is opened.
- Several Concepts are written at once. Each adds its own rows instead of rewriting one growing document.
- Search finds Concepts, and citations will join Sections to references. Both cut across journeys.

## Considered

- **Fisher** (JasperFx): a document and event store on SQLite. A journey is naturally a series of events, so this
  was the closest alternative. We have no need yet for history or replay, which is what would justify it.
- **Marten** (JasperFx): the same model, longer established, but it needs a PostgreSQL server beside the app.

## Consequences

- Exactly one instance of the app may run against a database file, on a local disk.
- Reconsider if replaying how a journey grew becomes a feature, or if the app moves to PostgreSQL. The rules for
  growing a journey live in `KnowledgeJourney`, apart from the storage code, to keep that move affordable.
