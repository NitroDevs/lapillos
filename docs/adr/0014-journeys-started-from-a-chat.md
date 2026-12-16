# Journeys started from a Chat

Accepted, 15 December 2026.

A Person chatting about a Concept can select words in a reply and start a journey of their own from them
([ideas](../ideas.md), second step of Chat about a Concept). The new journey is written in the background, and a
`JourneyLink` keeps the Concept it was started from.

- **It is a journey of its own.** It belongs to whoever started it, is private until they share it, and has its own map,
  Versions and costs. It is not a branch of the first journey and doesn't share its Concepts.
- **Reading is enough to start one.** Chat changes nothing in the first journey, so anyone who may read it and chat may
  start one, and a lock on the first journey doesn't stop it ([ADR 0012](0012-locking-a-journey-for-editing.md)). Only
  the Person's own replies can be used.
- **It inherits what the Person may use.** The first journey's Sources, as far as the Person may use them; its goal only
  when the Person owns the first journey, as a goal is the owner's ([ADR 0011](0011-a-journey-goal-steers-the-prompts.md));
  and the Source item the Concept, or the nearest Concept above it, is tied to, when that item can still be read.
- **The model names it.** One call turns the selected words into a Start's name in the light of the reply, as naming a
  topic from a Chat does. Its Start is then explored on the server, so the journey is ready to read when it's opened
  ([ADR 0007](0007-writing-finishes-on-the-server.md)). The same words from the same Concept lead back to the journey
  they started, while it is there.
- **A link shows only to those who may read both ends.** A reader of the first journey doesn't learn of a private journey
  started from it, and a reader of the new journey doesn't learn of a first journey they can't read.
- **It belongs to the database, not the journey's file.** Exports and the public link leave it out, and deleting either
  journey, or the Concept, takes it away (data version 25).

## Later: a journey started from a topic

A reader can also start a journey from a topic on the map, without a Chat ([ideas](../ideas.md), "A journey started from
a topic"). The same rules hold, and it makes the same `JourneyLink`, which doesn't say which of the two it came from,
with three differences:

- **The reader names it**, with the topic's name to start from, and chooses its Sources from the first journey's and its
  own goal, so the model makes no call to name it and the first journey's goal never carries over as the new one's.
- **Each start makes a new journey.** Different goals are the reason to start one, so nothing is found again.
- **"Knows where it came from"**, when the reader chooses it, gives the Start's writing the topic's name and summary,
  and the first journey's goal when the reader owns it, fenced as material, so that it says how the two connect and
  leaves out what the reader has just read. From data version 28 the choice is kept, for the journey's overview, but
  writing doesn't read it back: if writing the Start fails and the reader explores it again, it is written as from the
  home screen.

## Considered

- **Copying the first journey's map into the new one**: a fresh journey reads more clearly as "a new direction", and
  copying would carry Concepts the Person may not have chosen.
- **Showing every link to readers of the first journey**: it would tell them a private journey exists and what it is
  called.
- **Exporting links**: a link names another journey by id, which means nothing in another library.
