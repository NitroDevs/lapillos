# Films and TV come from open data, asked for each Concept

Accepted, 25 December 2026. Issue [#138](https://github.com/NitroDevs/lapillos/issues/138).

A journey about cinema or television had Wikipedia's articles and, for an admin, their own Plex library. Neither says
plainly who made what, or which films a movement is known for, to every reader. The Films and TV Source does, from two
services that need no key: Wikidata, and TVmaze for TV shows. It is a public Source, off until an admin turns it on.

- **Open data only.** TMDB, the usual choice, bars use with a language model in its terms. Wikidata is CC0. TVmaze is CC
  BY-SA 4.0 and has no term about AI: it asks for a link back, which every passage from it has.
- **Facts, not plots.** Wikidata has none, and Wikipedia's Source already gives them, with its own licence and links. The
  two are ticked together rather than one copying the other.
- **What a Concept is, is decided by what is tied to it.** Rather than a list of the kinds of thing that count as a genre
  or a person, one query asks which of the items with the Concept's name are films or shows, and which have films or shows
  tied to them as their genre, movement, director, cast, award, company or series. A film or show is an item with an IMDb
  title id and a page on Wikipedia or a sister site. So "Photosynthesis" gives nothing without a list to keep up, and a studio or
  an award works with no code of its own.
- **The query service's new address.** Wikidata's query service moved to a new engine in November 2026, at
  `query-next.wikidata.org`, and the old one is switched off on 30 June 2027. Starting on the old one would have meant
  moving within months.
- **Asked for each Concept, with a deadline inside the wait.** The Source stops itself at 4.7 seconds, just inside the 5
  the server waits, so that what arrived is used. Each step after the first can fail alone: without the query service
  films are still found by name, without TVmaze shows still have their facts.
- **Well within what each service allows**: one request at a time to each of Wikidata's two addresses, and at most half,
  a quarter and three quarters of the published rates. Wikimedia counts an app's requests to all its sites as one, so
  Wikipedia's client and Wikidata's share an allowance (`RequestWindow`). The limits are kept in `OpenDataHttp`, which also stops asking for
  as long as a service says, and never tries again within the same Section: a reader is waiting, and the text can do
  without.
- **Keys name the service**: `wikidata:Q644987` with the revision as the locator, and `tvmaze:show/82`. Links are built
  from them, each part checked, so an imported passage links only to those two sites or nowhere.
- **A film's own passage says what ties it to the topic.** That a film is a film noir is stated on the film's item, not the
  genre's, so a list of films under the genre would have cited a page that doesn't hold it.
- **No pictures and no database change.**

## Considered

- **Wikidata's search alone**, without the query service: finds a film by its name, but not the films of a genre.
- **One Source each for Wikidata and TVmaze.** A reader wants films and TV, not to choose between databases, and TVmaze is
  found through the ids Wikidata has. `Sources:FilmsTv:Tvmaze` turns it off alone.
- **A downloaded copy of the data.** Nothing asked while a reader waits, but Wikidata is far larger than the 1 GB
  disk a deployed Lapillos has, and a part of it would need making and refreshing.
- **Wikidata's `maxlag`**, which asks to be turned away when its servers are behind. It is meant for jobs with nobody waiting.
- **A country's cinema as a topic**, such as "France". It would tie half of the world's places to films.

## Consequences

- What is best known is counted in pages on Wikipedia and its sister sites, so a genre's picks lean to famous films that Wikidata also tags
  with it, over its classics.
- Both services can change their limits. The numbers are in one line each, in `WikidataClient` and `TvmazeClient`.
- The query service is new, and Wikimedia calls its limits subject to change. If it stops answering, people and genres
  give nothing, and films and shows by name still work.
- The query for the films tied to an item was first tried against the real service in December 2026, where it ran out of time, and
  was rewritten: see [ADR 0037](0037-journeys-start-from-a-film-found-by-search.md#what-the-real-wikidata-showed).
