# Find dates reads a whole journey, planned or not

Accepted, 2 January 2027, from [issue 275](https://github.com/NitroDevs/lapillos/issues/275), which says how it is to work
in the app. Its first part is built on the server, and the app doesn't offer it yet.

The in-app model dates a journey written from a plan ([ADR 0047](0047-the-app-dates-a-planned-journey.md)). A journey explored
topic by topic has no plan, so only a reader's own agent could date it ([ADR 0044](0044-asks-to-find-dates.md)). Now its owner
can have the in-app model do it too.

## Decided

- **A press of Find dates is kept by the server, and each request after it does one step:** up to 8 Concepts, or the Eras.
  So it pauses when nobody asks for the next step, and any browser can go on, from the journey or the start page.
- **It is about the whole journey.** What to read is worked out from the Sections, each time. A plan, by itself, still
  dates only its own Concepts.
- **A journey with no plan gets a record of its own,** in the row a plan would have. It has nothing to write, and its
  relationships count as looked for, so no Cross-links are drawn. It answers as no plan to everything that is about one, and
  there is no new table or data version. The row is made once something is to be read, not by looking.
- **A plan that has ended lends its record,** so nothing it read is read again, and has ended again once the press is done or
  given up, even if a topic it had agreed was deleted since. While a plan is still being written, a press reads what has text
  by then, and the plan goes on as it would. If that plan wants dates, the press leaves the Eras to it, as it looks for them
  only once, when all is written.
- **The plan's own steps never do a press's work.** They would spend past what was shown, and while an agent is asked.
- **A press ends when everything was tried.** What couldn't be read is listed with why, and the next press tries it again,
  each Concept in a call of its own. A plan waits for its failures instead, as it has something agreed to finish.
- **Two calls that fail in a row pause it,** as does an account out of credit, the spending threshold of the journey's plan,
  the Daily cap, the writing limit or someone else's Lock.
- **It costs nothing to ask what a press would read:** how many Concepts, in how many calls, and about how long their text is, with
  the price of the model. The app makes the estimate, as it does for a plan, and shows it before the first call.
- **The in-app model waits for an agent that was asked for the same,** whoever asked. An Ask that nobody takes runs out after
  an hour. An agent told in its own chat to date the journey isn't held back. A Concept it dates during a call is passed over.
- **Only the owner can press it,** as it spends the owner's money. Anyone who can edit sees what is new.

## How it is asked

Each answers with the same view: what is left to read, how far a press has come, what failed, and whether an agent was asked.

| Request | What it does |
| --- | --- |
| `GET /api/journeys/{id}/dates` | Nothing but answer |
| `POST /api/journeys/{id}/dates` | Presses Find dates, or goes on with a press. 409 `datesAsked` while an agent has an open Ask for the dates |
| `POST /api/journeys/{id}/dates/next` | Does one step, while `more` is true. `stopped` says why it paused |
| `DELETE /api/journeys/{id}/dates` | Gives up the press. What was found and read is kept |

`GET /api/journeys/plans` lists a press that isn't done, with `findDates`. `onlyDates` still says whether the
journey is written, as a plan may have more to do.

## Later

- A press that finds new text in Concepts that have dates already, and Eras that keep up: the second part of the issue.
- The reader's own agent given only what wasn't read before: the third.
