# Writing finishes on the server, even when the browser leaves

Accepted, 12 December 2026.

The server owns every Knowledge Journey, and a Concept being written goes on being written when the browser that asked
for it goes away. `JourneyWriter` keeps a list in memory of the Concepts being written, and writes each under its own
time limit of three minutes instead of the request's. The browser that asked gets the text as it streams. Any other
browser, or the same one after a reload, sees the Concept as being written, and reads its text once it is saved.

- Phones freeze hidden pages and suspend them soon after locking. If leaving stopped the writing, the reader would lose
  the text and pay for it again.
- The same journey can be open on two devices. A Concept already being written is not written twice.
- Text is saved once it is complete, not while it streams, so a crash loses at most one unfinished piece of text, and
  that Concept is simply Unexplored again.

## Considered

- **Stopping when the request is aborted**, as the app first did: nothing is paid for that nobody reads, but every
  locked phone costs a Concept.
- **Keeping journeys in the browser**: browser storage can be evicted, and doesn't reach a second device.

## Consequences

- Writing that nobody is waiting for still costs money. The time limit, the writing limit and the provider's spend limit
  bound it.
- A deploy or restart drops what is being written; those Concepts go back to Unexplored and can be asked for again.
