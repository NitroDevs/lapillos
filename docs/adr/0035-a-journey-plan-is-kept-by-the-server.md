# A Journey Plan is kept by the server

Accepted, 28 December 2026. [Writing an approved plan](../using-the-app.md#write-an-approved-plan) describes it as built.

A journey can be planned first: its whole map, the coverage it must reach and its limits. Writing one of 100 Concepts takes
long enough to be interrupted. At first the queue was in the browser's tab, so closing the tab lost it, nothing knew what
had failed, and nothing could say whether the journey was complete.

- **The plan is stored with its journey, and the server decides each step.** A browser only asks for the next one, so any
  browser can go on. What is written is read from the map each time, not remembered, so nothing is written twice and a
  Concept explored by hand counts.
- **A step at a time, while a browser asks.** The spending threshold, Daily cap, Lock and editing rights are checked at each
  step, as for any writing, and closing the page stops the spending.
- **A failure is recorded and passed over.** Writing stops at a refusal from the provider, or two failures in a row, since
  the next would most likely fail too.
- **Complete means checked.** Every agreed item has a finished Section, and a Sequence has each step joined, by a
  Cross-link in its direction or by a Connection. Otherwise the gaps are listed.
- **Relationships are found once, over the whole map.** Written Concept by Concept, a model sees only what came before, and
  uses up the Cross-links on the first ones. One call at the end ranks them all, and keeps those with enough value and
  something in the text to rest on. One that needs explaining is proposed as a Concept for the owner to accept.
- **Limits are the model's to recommend, unless the reader sets them.** A limit the reader set is never raised for them.
- **Changing a plan is checked without a model.** Coverage, names, cycles and limits are rules the server can apply, so
  editing is free. Only grouping again asks the model, with the same inventory, so that two groupings can be compared.
- **In the database only.** A journey file carries the journey, not the work left on it, so an imported one has no plan.
- **A page an agent read is cited by its address, and says when it is paraphrased.** Agents' citations of web pages lost
  their addresses, as only the app could cite `pages`. The address is checked as a reader's is, and one refused is
  reported to the agent. Both came with data version 41.
- **What is collapsed on a map isn't stored.** It is how one reader looks at the map now, not part of the journey.

## Considered

- **Writing in the background on the server.** It would go on with the browser closed, but spend with nobody watching, and
  need a queue that survives a restart. It can come later: the plan is already on the server.
- **The queue in the browser's local storage.** No data version, but one browser only, and still no record of what failed.
- **The server opening each page an agent cites**, to check it. It would show that a page exists, not that it says what the
  agent claims, and make the server fetch whatever an agent names.
