# Search by the other names the model gives, before embeddings

Accepted, 14 December 2026.

Keyword search misses a Concept when the reader types another name for it: "magma" for Lava, "CO2" for Carbon dioxide,
"WW2" for the Second World War. Searching by meaning would find those, but it means an embedding call for every search
and every Concept written, vectors to keep current when text is written afresh, imported or deleted, a second index
beside FTS5, and results that are hard to explain when nothing in them matches what was typed.

So the model gives up to five other names for each Concept in the call that already writes its summary, Related Topics
and Cross-links: synonyms, older or foreign names, abbreviations, scientific or everyday names. No new call is made, so
it costs a few output tokens a Concept and counts against nothing new. The names are kept on the Concept, exported with
it, and indexed in FTS5 as a column of their own, which ranks below the name and above the summary. A result found by
another name says which, so it can always be explained.

## Considered

- **Embeddings for every Concept, searched by cosine similarity**: about $0.10 to embed 10,000 Concepts, so cost isn't
  the obstacle. It finds what no name covers ("the rock that floats" for Pumice), but needs a provider with an
  embeddings api (not every provider the app supports has one), a call per search that the writing limit would have to
  count, and SQLite has no vector index without an extension. Still the next step if other names aren't enough.
- **Asking the model at search time to widen the query**: a call, and a wait, per search.

## Consequences

- Concepts explored before this, and those imported from older files, have no other names until more Related Topics
  are asked for them, which makes the same call. Write afresh keeps the names a Concept has.
- Other names are the model's words, like the summary, so they show on public links too.
