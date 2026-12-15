# Plex is read into memory, and its links are built from the server's identity

Accepted, 15 December 2026.

A journey can be written from the reader's own Plex library, and explore it, as it can from a code repository
([ADR 0003](0003-fetch-sources-before-writing.md), [ADR 0004](0004-sources-compiled-into-the-server.md)). Plex is on
the home network and holds the reader's own collection, so it is a personal Source, offered only to admins unless
`Sources:plex:Everyone` says otherwise, and its text stays out of public links and, when the reader chooses, exports.

- **The libraries are read into memory, not asked for each Concept.** Plex's search finds titles and people, but not
  genres, collections or summaries, and it can't say what lies near an item. So the server reads each film, show and
  music library's items when it starts and every six hours, at most 50,000, and keeps their titles, years, summaries,
  genres, styles, collections and credits. Each Concept still asks Plex's search too, then scores what was read. A
  library that can't be read keeps what was read before.
- **Only what an item is, never what was done with it.** Plex's answers carry watch counts, last viewed times, ratings
  and play positions. The client never reads those fields, so they can't reach the model, a passage, an export or a
  log.
- **Links are built, not read.** Every passage and item links to Plex Web,
  `https://app.plex.tv/desktop#!/server/{machine identifier}/details?key=%2Flibrary%2Fmetadata%2F{rating key}`. The base
  is fixed in code, the machine identifier comes from Plex's `/identity` (or `Sources:Plex:ServerId`) and is checked as
  hexadecimal, and the rating key is checked as digits. The token is sent only as a header, so no link carries it.
- **A passage's key names its server.** A rating key means an item on one Plex server only, so a passage's `itemKey` is
  `{machine identifier}/{rating key}`. The link is made from it, and an imported passage from another server keeps its
  text and loses its link (`LinksCheckedWhenStored`).
- **No database change.** Passages already keep a Source, a key and a locator, and a Concept's anchor is `item/{rating
  key}` or `section/{key}`.

## Considered

- **Asking Plex for each Concept only**: no memory kept and always current, but genres, collections and neighbours
  would need many calls per Concept to a server that may be a small box at home.
- **Taking each item's link from Plex**: Plex's answers give paths on the server itself, which would need the token in
  the browser. Plex Web's address needs only the machine identifier and the rating key.
- **Posters now**: they need the token, so they need a media proxy. Left in [Ideas](../ideas.md#more-from-plex).

## Consequences

- A very large library is cut at 20,000 items a library, and the libraries endpoint says which were cut.
- A change in Plex shows within six hours, or when an admin asks for a new read.
- The server keeps the libraries' text in memory: a few KB an item at most, with summaries cut at 1,200 characters,
  so a library of some thousands of items takes some megabytes.
