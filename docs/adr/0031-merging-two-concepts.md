# Merging two Concepts

Accepted, 25 December 2026. [Merging two Concepts](../using-the-app.md#merging-two-concepts) describes it as built.

A journey can hold one topic twice, under names that differ a little, such as "Big" and "Big (1988 film)". The map compares
names as they are written, so neither it nor the model saw that they were one. The owner can now merge one into the other,
and choose which stays.

- **Two steps, and only the second asks the model.** `merge` brings the two together at once and costs nothing. Then, if
  the reader wants, `tieTogether` adds a Section on the links that merging brought, or `refresh` writes the whole text
  afresh as one. A failure of the model, a writing limit or a Daily cap can then never leave a merge half done, and the
  writing can be asked for again. Neither is needed: both texts can stay as they are, one after the other.
- **The kept Concept keeps its name, its text first, its summary and its place on the map.** If it grew from the other,
  that place would be cut off, so it takes the other's: even the Start's, and the journey then goes by its name.
  It is written from the same item of a Source as before. Where none narrowed that, it takes the item the other is tied to.
  When taking the other's place would cut it off from the item of a Concept between the two, the merge is refused: tying
  it to that item would say that it is that item, which it isn't. The other can be kept instead.
- **Nothing written is lost.** The other's Sections follow the kept one's, with their Passages, media, Highlights and
  marks of what is personal. The first is headed by the other's name, so that the two can be told apart. Its earlier
  Versions follow the kept one's, and its name becomes another name that search finds the kept one by. Its Linked pages,
  Assets, Visits, costs, everyone's Chats and places, and the journeys started from it move too.
- **The other's earlier Versions come back personal.** Bringing a Version back never publishes what is personal now, which
  is told by the place each Section has. Those Versions have the places of the other's text and not of the one text, so
  nothing could tell it of them. The owner can make them public again.
- **Its links become the kept one's.** What grew from it grows from the kept one. Its Cross-links and Bridges move over.
  Where it hung from is joined to the kept one by a Cross-link, "also leads to", as when a Related Topic turns out to be
  on the map. A link that would say twice that two are joined, or join the kept one to itself, goes. So does a Related
  Topic that both offered and nobody explored.
- **It is for good, and the owner's alone**, as deleting a Concept is. It takes a Concept off the map that others may have
  made. The writing after it is for anyone who may edit, as other writing is.
- **A Bridge is never cut.** A stone, or a Loose topic on the map, can't be merged away, since its Bridge runs through it:
  it can be kept, and the other merged into it. A Bridge not cemented yet that joins the two must be removed first.
- **A merged name is remembered, apart from the other names.** A topic by the merged one's name could still be suggested
  elsewhere, and exploring it brought the topic back. The kept one now keeps the names merged into it, and the map takes
  a topic by one of them for the kept one, as it does its own name. This came after the first release with merging, as
  data version 37. Concepts merged before it aren't known so: their names can't be told from the model's. A name leads to
  one Concept only. One that a third Concept already has stays that one's, an import refuses a file that says otherwise,
  and a merge that would leave more than 50 names to remember is refused rather than forgetting one.
- **Merging itself needed no new data version.** It moves rows between Concepts. Two things that held until now no
  longer do, and what relied on them was changed: a Concept can be older than the one it grows from, so exports and public
  links put parents first, and a Replay never shows a Concept before its parent.

## Considered

- **One request that merges and writes.** Simpler to call, but if the model failed, the reader would have either no merge or
  one with nothing to ask again by.
- **Writing first, and merging only once the text is whole**, as a refresh does. A long text would keep both Concepts busy
  for minutes, and a merge that needs no writing would have no way in.
- **Making the merged text a new Version of the kept one**, with the text before it kept as an earlier one. Bringing that back
  would undo the text but not the map, and Highlights, which belong to the Version they were made in, would leave the text.
  Writing afresh makes a new Version, as always, and the two texts as they were merged can be brought back from there.
- **Dropping the other's earlier Versions**, as deleting it would. They cost nothing to keep, and hold what the owner chose
  not to lose when it was written afresh.
- **Letting anyone who may edit merge.** They could then take a Concept of someone else's off the map, which they can't now.
- **A tool for agents.** ADR 0017 keeps the owner's say over a journey, deleting a Concept among it, out of their reach, and a
  merge can't be undone. An agent can find topics that are the same and say so. A tool can be added later over the same code.
- **Taking any other name for the Concept**, not only merged ones. It needs nothing stored, but the model and Wikipedia
  give those, and one may be another topic's name here: exploring it would lead to the wrong Concept.
- **Finding such pairs by itself**, or never offering them. Two names may be two topics, so it is the reader's to say.
