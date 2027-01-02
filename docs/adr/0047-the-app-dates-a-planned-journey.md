# The app dates a planned journey, a few Concepts at a time

Accepted, 2 January 2027, from [issue 257](https://github.com/NitroDevs/lapillos/issues/257). Built on the server, and
offered in the plan's preview since [issue 280](https://github.com/NitroDevs/lapillos/issues/280).

A journey's dates came only from a reader's own agent ([ADR 0037](0037-dates-are-kept-as-written-and-their-evidence-looked-for.md),
[ADR 0044](0044-asks-to-find-dates.md)). Someone who uses only the in-app model got an empty Timeline. Writing an approved
plan ([ADR 0035](0035-a-journey-plan-is-kept-by-the-server.md)) can now find them too.

## Decided

- **Dates are found after the text is written and its relationships are found.** An Event's evidence is a quote from a
  Passage its Concept cites, and there are none before.
- **The reader chooses, and the plan suggests it.** The model that plans says whether the subject has a history
  (`hasHistory`). It isn't asked of every Sequence: brewing beer is one, and the thirteen colonies were a Collection.
- **Up to 8 Concepts are read in a call,** and at most about 64,000 characters of text and Passages. One longer goes alone.
  One call for each would cost about twice as much, as every call carries the map and the Events so far, and a plan of 100
  Concepts would take more steps than an hour's writing limit has.
- **The model is told how to date in `set_timeline`'s own words,** kept in one constant, and both are held to the same checks.
  An agent can mend a call that was refused. The model gets no second turn, so what holds is kept:

  | Problem | `set_timeline` | The app's model |
  | --- | --- | --- |
  | A date or name that can't be taken | Refuses the call | Leaves that Event out |
  | A quote that isn't in a Passage the Concept cites | Refuses the call | Keeps the Event, without the quote |
  | An Era that overlaps an earlier one | Refuses the call | Leaves that Era out |
  | An Event of that name and date elsewhere in the journey | Takes it | Leaves it out |
  | More than 500 Events in the journey | Refuses the call | Keeps the first 500, and dates no more |

- **It never touches what an agent or a Person gave.** Only Concepts with no Events are read. What changed during a call is
  looked at again before anything is saved: text written again gets nothing, and is read next.
- **An Event by the app has its model and no agent,** as a Section does. The owner's agent may replace it, and a correction by
  hand makes it that Person's, by the rules there were.
- **What was read is recorded by Section,** with the Concepts that couldn't be read and when Eras were looked for. Having no
  Events doesn't tell a Concept that was read and has no dates from one that wasn't. By Section, as merging moves them and
  **Tell me more** adds them, so that a later look can read only what is new. The record stays when dates are turned off.
- **A call goes on when its reader leaves,** and saves what it found. The Events and the record are saved together, so a
  Concept isn't dated twice.
- **The journey counts as written without its dates.** The plan stays open, on the start page, while something is left to read.
  A Concept with no dates isn't left: many have none, and the server can't tell that from a miss.
  Once done, the plan stays done: text added later doesn't open it again by itself.
- **A call that fails is recorded and passed over, and two in a row stop,** as in writing. Trying again gives each Concept a
  call of its own, as one that is refused takes its group with it, and goes on past one refused again. Only the provider not
  answering, twice in a row, stops that. An account out of credit or a refused key stops at once, with nothing held against
  the Concepts.
- **Eras are looked for once, when every Concept was tried,** from the journey's Events, if it has at least 5 and no Eras.
- **No new data version.** The plan is JSON in one column, where the record is one more optional part, and a cost's kind is
  text. A build of the same version from before this drops the record when it changes a plan, and can't read the costs of the
  new kind, so going back to one isn't safe once a plan was dated. Both came in version 49, before it was in a release.
- **Dating is a part of its own** (`JourneyDating`), which takes a journey and Concepts and knows nothing of plans, so that
  **Find dates** can use it for a journey explored topic by topic ([issue 275](https://github.com/NitroDevs/lapillos/issues/275)).

## Considered

- **Dating each Concept as it is written.** Progress would show sooner, but the model would see only what came before, so one
  battle could be dated at three Concepts, and it would be one call each.
- **Asking for dates in the writing call itself.** Cheapest. But every journey would pay for it, and text written afresh would
  need it again.
- **Concepts with no dates keeping the plan open.** In many journeys some have none.
- **A second call to check the quotes.** Looking for the words is free, and the app already treats a quote it found as cited,
  not as proof.
