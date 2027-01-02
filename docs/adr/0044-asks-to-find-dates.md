# Asks to find dates

Amended by [ADR 0045](0045-a-journey-is-private-or-public.md): nothing in a journey is personal any more, so what is said of
that below is how it was. And by [ADR 0049](0049-find-dates-reads-a-whole-journey.md): the agent is given only text that nobody
has read for dates, says what it read, only adds Events, and looks at Eras again when Events were added.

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
  spend a turn on nothing. One merged into another since is that other.
- **The agent is given ids and names only.** It reads each Concept anyway, and a journey can have hundreds.
- **It looks at what is dated first, and goes on from there.** That also serves an Ask whose first agent went quiet half
  way, and a journey dated before some of its Concepts were explored. How a date is written stays in `set_timeline`'s own
  description, in one place.
- **Eras only for the whole journey, and only if it has none.** `set_timeline` replaces all of them at once, and some of
  the Concepts say too little of the whole to divide it. Eras made from them would also keep later, better ones out.
- **The agent is told to keep personal what personal text dates.** An Event without a quote is its writer's claim, so the
  server can't tell where it came from.
- **Done with nothing dated is done.** Explore's check, that there is text, has no like here: a journey on mathematics may
  have no dates, and the server can't tell that from an agent that didn't look. The note tells the reader.
- **Text and Concepts named as for this Ask are refused.** The reader pressed for dates, and wouldn't look for new text.
  Without the `askId` those tools work as ever.
- **For some Concepts, only those get Events.** What another Concept tells more about is left out, as it belongs there and
  the agent hasn't read that one. The agent is told so, and it isn't checked: the `askId` is no limit on the token.
- **What the agent's token can't read isn't counted as having no dates.** A Concept whose text is all personal is left out
  for a token without personal text, and the agent says so in its note. With nothing else to date, the Ask fails, saying why.

## Considered

- **Having the server count how far it is,** from the Concepts that `set_timeline` names. One without dates is never named,
  so the count would stop short of the whole. The agent says it instead, with `report_ask`.
- **Dating with the in-app model, with its Cost shown.** Still [an idea](../ideas.md#historical-timeline) here. For a planned
  journey it came a day later ([ADR 0047](0047-the-app-dates-a-planned-journey.md)), and then for any
  ([ADR 0049](0049-find-dates-reads-a-whole-journey.md)). **My agent** has decided who answers since.
