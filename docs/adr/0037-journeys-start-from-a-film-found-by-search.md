# Journeys start from a film, show or person found by search

Accepted, 29 December 2026. Issue [#189](https://github.com/NitroDevs/lapillos/issues/189). [Films and TV](../sources.md#starting-from-a-film-show-or-person)
describes it as built. Two of its points are still to be tried against the real Wikidata: see [Unproven](#unproven).

A journey could start from an item of a repository or a Plex library, and be written from that very item. Films and TV
([ADR 0029](0029-films-and-tv-from-open-data.md)) could only add to a text, by the Concept's name, and many films share one. The
others are read ahead and kept in memory. Wikidata is asked over the network, within limits, and has too much to list.

- **Starting is by search.** `Searchable` is a role beside `Explorable`: such a Source has items a journey starts from and
  Concepts are tied to, but no list to browse.
- **A search shows everything film-related**: films, shows and people, and genres, movements, awards, series and studios, as
  whatever has films tied to it. That is what the Source already counts as a topic, so there is no list of kinds to keep.
- **A search runs when the reader asks, not at each letter**, and all readers together get 20 a minute. The query service is held
  to 60, and writing needs it too.
- **The Start has the item's English Wikipedia title**, such as "Dune (1984 film)". The tie reaches only Films and TV. The
  writing model and Wikipedia's Source see nothing but the Concept's name, so a Start called "Dune" could still be written
  about the novel. With no article, it is the item's name with its year and kind.
- **Wikipedia takes such a title at its word.** A name with brackets that is an article's whole title says which is meant, so
  the model isn't asked ([ADR 0036](0036-the-model-chooses-the-wikipedia-article.md)). A name without them, such as "Mercury",
  still may mean several things, even where an article has exactly that title.
- **A tied Concept is never looked up by name.** When its item can't be read in time, the text is written without this
  Source, and says so. Looking for the name instead could write about the wrong film.
- **A journey started from a topic takes only the topic's own tie**, and the item's title for a name. From a repository a new
  journey takes the nearest tie above, since that is a place to look within. A film is one thing: a journey on its composer
  would have been written from the film. From a Chat, the tie goes along only when the words chosen name the item.
- **A tied topic gets the item's title too.** The map holds one explored Concept of a name, so "Dune" from David Lynch and "Dune"
  from Denis Villeneuve would have become one. Its short name still leads to it, from words a reader highlights or takes from a Chat, when only one
  has that. One that is an item the map has already is left out, whatever each is called.
- **Topics are tied only to what is near the item**: who made a film and is in it, its genres, movements and series, what it is
  based on, and other works by its first director. A journey that only ticks Films and TV ties nothing, as each name would
  take a search. Nor is a topic tied when two things near the item have its name.
- **What is near never delays the text.** It is asked for when the text starts and used after it ends, as a picture is, and gets
  4 seconds. When it fails, the topics come without ties. What was found is kept ten minutes, or two when a part of it is missing, so that topics are tied to what
  the model was shown.
- **`Match` and `Neighbours` became asynchronous** for every such Source. Keeping what is near from the item's own lookup
  would have needed state carried between two calls.
- **Each Source says which keys are its items'** (`SourceManifest.IsItemKey`), for ties in a journey file or from an agent.
  The import had known the shapes of two Sources' keys itself.
- **Data version 42, with no table changed.** Builds before it refuse a journey file with such a tie.

## Unproven

Neither could be tried while this was built, as nothing there could reach Wikidata.
[Checking it against the live services](../sources.md#checking-it-against-the-live-services) has the steps.

- That Wikidata's descriptions nearly always give a film's year. Where one doesn't, the film's item is read for it, which costs
  one or two more requests.
- That the first 20 items of a name hold the films meant, for one as common as "Dune", and that a person or genre is among the first
  four, as the query service is asked for the films tied to only so many.

## Considered

- **`Explorable` with an empty list.** Today's app would have offered "Start from something in…" and opened a list with nothing in it.
- **Searching as the reader types.** A name typed in full would spend a dozen of the 60 queries a minute.
- **Asking the reader which film is meant** when a name has several. The search shows them with their years, and the reader chooses.
- **Matching any topic by name**, as repositories do. It would take a search for each of four topics.

## Consequences

- The query service answers one query at a time, so a search can hold up what a text being written asks of it, by at most 3
  seconds. That text may then come without the films tied to a person or genre, or without a tie.
- A search needs the query service. When it is down, the reader is told to type the name instead, which still works.
- A show only TVmaze has can't be started from by search, only by name.
