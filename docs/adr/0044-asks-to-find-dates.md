# Asks to find dates

Accepted, 1 January 2027, from [issue 250](https://github.com/NitroDevs/lapillos/issues/250).
[Finding dates](../explore-with-your-own-agent.md#finding-dates) describes it as built.

An agent can date a journey with `set_timeline` ([ADR 0037](0037-dates-are-kept-as-written-and-their-evidence-looked-for.md)),
when told to in its chat. A reader looking at a Timeline with gaps, or none, should be able to ask from there, as they can
for Explore. The queue of Asks left room for a second kind.

## Decided

- **A kind, `dates`, about the whole journey or some of its Concepts.** Nothing new is stored: an empty list is the whole
  journey.
- **Which Concepts there are to date is worked out when the agent takes it,** from those that have text then. A list made
  at the click would miss what was explored while it waited. None with text is refused at the click, as the agent would
  spend a turn on nothing.
- **The agent is given ids and names only.** It reads each Concept anyway, and a journey can have hundreds.
- **It looks at what is dated first, and goes on from there.** That also serves an Ask whose first agent went quiet half
  way, and a journey dated before some of its Concepts were explored. How a date is written stays in `set_timeline`'s own
  description, in one place.
- **Eras only for the whole journey, and only if it has none.** `set_timeline` replaces all of them at once, and some of
  the Concepts say too little of the whole to divide it. Eras made from them would also keep later, better ones out.
- **Done with nothing dated is done.** Explore's check, that there is text, has no like here: a journey on mathematics may
  have no dates, and the server can't tell that from an agent that didn't look. The note tells the reader.
- **Text and Concepts named as for this Ask are refused.** The reader pressed for dates, and wouldn't look for new text.
  The `askId` is still no limit on the token: without it those tools work as ever.
- **Which Concepts an Ask's dates are for isn't checked.** An Event goes to the Concept that tells most about it, which may
  be one that wasn't named, and `set_timeline` already keeps what others gave.

## Considered

- **Having the server count how far it is,** from the Concepts that `set_timeline` names. One without dates is never named,
  so the count would stop short of the whole. The agent says it instead, with `report_ask`.
- **Dating with the in-app model, with its Cost shown.** Still [an idea](../ideas.md#historical-timeline). It needs prompts
  and a check of their own.
