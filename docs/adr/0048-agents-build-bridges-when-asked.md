# Agents build Bridges when asked

Accepted, 2 January 2027, from step 3 of [issue 241](https://github.com/NitroDevs/lapillos/issues/241).
[Exploring with your own agent](../explore-with-your-own-agent.md#building-a-bridge) describes it as built.

[ADR 0020](0020-bridges-between-two-concepts.md) left agents out: "Agents don't plan Bridges: one that wants another way adds
Concepts and a Cross-link itself". Concepts added one at a time are no Bridge. They have no bar, can't be
tried again or removed together, and are left half done when the agent stops. A reader who works with their own Agent
still had to pay the in-app model for a Bridge. This replaces that line, and only for a Bridge the reader asked for.

## Decided

- **A Bridge is one Ask,** of the kind `bridge`, to a Loose topic or between two Concepts, with the reach and, between two,
  the reader's steer. It is refused on pressing for the reasons the in-app one is.
- **`add_bridge` takes every Hop at once,** and takes nothing but an Ask of that kind. A Bridge is whole or it isn't there.
- **The server checks it as it checks the in-app model's:** how many Hops, where it ends, no name used twice, no Concept
  explored already, and between two Concepts no stone on the way that joins them now or on another Bridge between them.
  A Bridge that doesn't fit is refused with why, and the agent may send another. The Ask stays open.
- **If the map itself moved on, the Ask ends as failed.** An end was deleted, or the topic was joined meanwhile, and no other
  Hops would mend it.
- **No way across is an answer, not a failure.** The agent ends the Ask as `declined` with why, and the reader sees that
  reason and **Reach further**, as with the in-app model.
- **Try another and Reach further go to the agent too.** The Ask names the Bridge to replace, which stays until the new one
  is saved, in one change. The agent is told which stones it had, so that it finds other ones.
- **The Wikipedia link check runs** ([ADR 0040](0040-wikipedia-links-on-bridge-hops.md)), in a journey that uses Wikipedia. It asks no model.
- **The evidence check and the repair don't** ([ADR 0041](0041-admins-choose-who-can-check-bridge-hops.md),
  [ADR 0042](0042-repair-unsupported-hops-once.md)). Both call the in-app model, which the reader chose not to use. The agent is told to
  check each Hop itself, and its Hops show no assessment rather than one nobody made.
- **Its stones are a Bridge's stones,** with the same origin and the reader who asked. They have no text yet, so there is
  nothing to mark as the agent's.
- **Writing a Bridge is one Ask too,** of the kind `writeBridge` ([issue 293](https://github.com/NitroDevs/lapillos/issues/293)),
  for every stone that has no text. It is one press, one line in the list and one **Cancel**. The agent writes with `add_section`, and the server holds it
  to the Bridge's order, as each stone follows on from the one before.
- **That Ask goes on past what it can't write.** A stone someone else explored is skipped, where for Explore it ends the
  Ask. It fails only once the whole Bridge has gone. What was written stays, whoever stops.

## Considered

- **Letting any write token add a Bridge, without an Ask.** It would be simple, but nobody would have set its reach, and on a
  shared journey it puts up to eight topics on everyone's map. It can be allowed later if it is missed.
- **Adding the stones one at a time.** The reader would see it grow, and would keep half a Bridge when the agent
  stopped.
- **An Ask for each stone to write.** A Bridge at far reach would take most of the ten a Person may have open, two agents
  could write neighbours at the same moment, and stopping would take a **Cancel** for each.
- **Taking the agent's word for what supports each Hop.** An assessment says that Lapillos found the quote in a Source.
  The agent's own can come later, with Passages the server can check.

## Consequences

- The database is version 50: an Ask keeps its Loose topic, reach, the Bridge it replaces and the one it made. Journey files
  are as they were but for the number.
- An open Ask to write a Bridge keeps the in-app model from writing that Bridge for the same Person. Another Person who
  may edit can still have it written: whoever writes a stone first has it, and the other goes on with the next.
- There is no cap or **one more try** with the agent: its cost is its own plan's.
