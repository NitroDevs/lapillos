# Bridges to Loose topics

Accepted, 15 December 2026.

A reader can name a topic apart from the map, a Loose topic, and ask the model for a Bridge to it: a short chain of new
Concepts from an explored Concept, ending on the Loose topic ([ideas](../ideas.md), Loose topic bridge, step 1).

- **One planning call, then straight onto the map.** The model is given the explored map, numbered and fenced, the Loose
  topic, the goal and the range of Hops, and returns the whole Bridge, or none with its reason, as JSON. Asked stone by
  stone, models loop rather than replan. The stones join the map Unexplored, already saved, with no preview: removing
  a Bridge does a preview's job with what the app has, and Unexplored stones cost nothing to throw away.
- **It thinks harder than writing does.** `ILanguageModel` takes a `Thinking` for a JSON call: an effort and an output
  limit, Medium and 16,000 tokens for a Bridge by default, where every other call stays Low and 8,000.
- **The server checks it before, and again as it saves.** The Hops are no more than the reach's most; the start is still there and
  explored; the Loose topic is still in the tray and not explored; no two stones share a name, none is the start's,
  and none is explored on the map. A plan that fails is not repaired in step 1: the reader asks again.
- **It ends where it reaches the Loose topic.** Told to fill a range of Hops, a model padded "Dogs" to "Pitbull" with
  "American pit bull terrier" before "Pitbull", and both were written as the same topic. So the prompt says the Bridge
  ends on the Loose topic and never on another name for it, and gives fewer Hops when the Loose topic is nearer.
  The model also gives the Loose topic's other names, and the server ends the Bridge at the first stone named as the
  Loose topic or one of them (case, spaces, punctuation and a plural's "s" aside): the Loose topic takes that stone's
  place and label, and the stones after it go. A reach's range is an aim and its most a limit: the server takes any
  Bridge of 1 Hop up to the most (Sean, 15 December 2026), since a nearer Loose topic refused or padded helps no one.
  Writing a Concept is told that it is a topic apart from the one the reader came from.
- **A Loose topic is kept for good, and the tray is the ones no Concept points at.** Deleting any branch puts a Loose
  topic in it back in the tray by itself, still its maker's. Removing a Bridge is the Owner's, and its asker's while
  nothing on it has been explored.
- **Exploring any stone cements a Bridge** (added 15 December 2026, #19). Once any of its stones, its Loose topic
  included, is no longer Unexplored, it can't be replaced or removed as a Bridge, by the Owner either (`409`
  `bridgeCemented`): replacing it would delete text someone paid for. It leaves only as any branch does, by deleting a
  Concept on it, which still puts its Loose topic back in the tray.
- **A stone's text knows its neighbours** (added 15 December 2026, #24). Exploring a stone of a Bridge, its Loose topic
  included, gives the model the Hop into it, the Hop out of it, the Loose topic the Bridge ends on with its maker's
  reason, and the start of the stone before's text, fenced as material, so that the text says how it links the two
  sides, as a goal steers writing (ADR 0011). **Write the bridge** explores the Unexplored stones in order, each after
  the one before is saved, as ordinary explores: one permit and one `explore` cost each, counted at the stone.
- **One explored Concept of a name.** A Bridge's stones are left out of the step that turns an Unexplored topic named as
  an explored Concept into a Cross-link, since that would cut the Bridge. Exploring such a stone leads to the explored
  Concept instead, and the stone stays Unexplored, so the database's rule of one explored Concept a name holds.
- **It travels in the journey's file, not its public link's tray.** Loose topics and Bridges go in the file (data
  version 26); a public link shows a Bridge's stones only on the way to something explored, and never the tray.
- **A cap per try, and one more try** (added 15 December 2026, #25). An answer the map can't take is no longer left to
  the reader: the server asks again, showing the model its latest answers and why each failed, until one fits, the
  model says there is none, or the try has spent its cap (`Bridge:Cap`, 10¢) or asked three times. Spending is added
  up by the prices set as each call comes back, so a call under way can go over. A first try that stops so says
  `capReached` and keeps what it found, in memory for 30 minutes and for its asker alone, for one more try: high
  effort and 32,000 tokens, under `Bridge:MoreCap` (30¢), at most twice; if that fails too, it is `noBridge`, and
  nothing more is offered. Keeping it in memory needs no data version, and losing it on a restart costs only the
  carry-on: asking again starts afresh. The ask limit stands in for the cap where no price is set.

## Considered

- **Writing every stone before showing the Bridge**: a Concept's worth per Hop before the reader knows they want it.
- **Letting a stone be explored twice under one name**: it breaks the unique index that search and Cross-links rely on.
- **Marking the start stone as being written while a Bridge is planned**: it would stop the reader writing to it for up
  to three minutes. Only deleting it, or the Loose topic, waits.
