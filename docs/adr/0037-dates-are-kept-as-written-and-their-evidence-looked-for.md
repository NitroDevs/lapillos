# Dates are kept as written, and their evidence is looked for each time

Amended by [ADR 0045](0045-a-journey-is-private-or-public.md): nothing in a journey is personal any more, so what is said of
that below is how it was.

Accepted, 29 December 2026. [Dating a journey](../mcp-server.md#dating-a-journey) describes it as built. The view is
[ADR 0039](0039-the-timeline-winds-and-stands-in-for-the-map.md)'s.

A journey about history has a second shape besides its map: when things happened. A prototype drew one from two real
journeys. Of its 104 Events, 79 could point to words in a Passage their Concept cites. A Concept rarely has one date: a
President has a term, and a colony a founding, a charter and a revolt.

- **A Concept has any number of Dated Events, and a journey up to eight Eras.** An Era is a stretch with a name. Eras don't
  overlap, though one may end on the date the next starts on, and may leave gaps. They belong to the journey rather than to
  a branch, as many maps aren't divided by time.
- **A date is text, in a small part of EDTF**, the extension of ISO 8601 for dates not known to the day: a day, month, year,
  decade or century, about (`~`) or disputed (`?`), and a stretch, which may still go on. A database date would have to
  invent a day for "the 1630s". The text is checked, so 30 February and an end before its start are refused.
- **Dates stay in their Source's calendar.** Turning them into ours would leave them different from the text beside them.
  29 February 1700 is taken, as the colonies had one.
- **The evidence is a quote, looked for in what the Concept cites each time the Event is shown.** Nothing points at a Passage,
  so writing a Concept afresh, bringing a Version back or merging can't leave a broken link. When the quote is no longer
  there, the Event stays and shows as its writer's claim. A quote found means the words are cited, not that they are true.
- **An Event is public or personal, and its quote is held to the Passage's own visibility.** Where personal text is kept back,
  an Event whose quote is only in such text is left out, and so is one whose quote is found nowhere, as it may have been in
  such text before that was written again. A public Event can so leave a public link when its text is written afresh, until
  it is dated again. Showing it without its quote would have let a rewrite publish what a personal Passage said.
- **An agent gives whole lists.** `set_timeline` replaces a Concept's list, or the Eras, so a call can be repeated and a
  correction needs no ids. It replaces only what its Person's agents gave and its token can see. All of a call is saved or
  none, and every problem is answered with where it is.
- **What came in a file is the importer's to correct**, as a file doesn't say for whom an agent wrote. This differs
  from Sections, which can always be written afresh.
- **Events and Eras are in the journey file**, both from data version 42.

## Correcting by hand

Added 1 January 2027.

- **An Event a Person corrected is theirs, and no agent changes it.** An agent's list replaces what agents gave, so
  the next call would otherwise undo the correction. The list may leave it out, or give it as it is. One of its name
  at another date is refused, as it is most likely the mistake coming back. The agent is told which, and can give
  something else another name. Where its token can't see the correction, as when the Person made the Event personal, the
  agent's is left out without a word: a refusal would tell of what is hidden, and adding it would make it public again.
- **It is kept with no agent, and the Person in the agent's place**, so nothing new is stored. A file doesn't say who
  corrected an Event, so in an imported journey agents may replace it again, as anything else that came in the file.
- **A correction isn't saved over a newer one.** The app says when the Event it shows was written, and is refused if
  that has changed.
- **Removing leaves no trace.** An agent that dates the Concept again may give the Event again. Keeping it away would
  need a list of what was removed, which waits until somebody misses it.
- **The quote is the reader's to keep, change or clear.** Whether the words still say the corrected date, only a
  reader can tell. New words are looked for as an agent's are.
- **The owner may change every Event, and who else may edit those given for them**, as with agents. Only the owner
  makes a public link show what it left out, also by clearing a quote of personal text.

## Considered

- **One date on each Concept.** Simpler, but it can't say founded in 1607 and a royal colony in 1624.
- **Dates read from the text by the app.** No AI, but it can't tell what a Section is about from what it mentions.
- **A link from an Event to a Passage.** Exact until the text is written again, which replaces every Passage.
- **A check that a model finds the Passage says so.** Better evidence, and a cost each time. It can come with a **Find dates**
  button in the app.
- **Deep time**, such as 66 million years ago. EDTF has a form for it, but a ribbon of years doesn't draw it.
