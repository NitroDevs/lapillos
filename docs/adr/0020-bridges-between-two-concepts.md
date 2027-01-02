# Bridges between two Concepts

Accepted, 16 December 2026: Sean settled every choice below as suggested. The server side is built, as data version 29.
Its change to the tables is a migration of its own, `BridgesBetweenConcepts`, added after the one that made version 28,
that only adds two columns to Bridges. `Upgrade28To29`, the step from 28 to 29 under
[ADR 0021](0021-a-step-up-for-every-version-from-28.md), runs that migration's SQL on the deployed database, and is
tested on `tests/Lapillos.Tests/Databases/v28.sql`.

A reader picks two explored Concepts on a journey, such as "Tom Hanks career" and "The Andy Griffith Show", and asks the
model for another way between them than the one the map already shows (Bosom Buddies, Happy Days, Ron Howard). Today a
Bridge ([ADR 0016](0016-bridges-to-loose-topics.md)) runs from an explored Concept to a Loose topic, a topic not on the
map. This is the same feature with the far end already on the map, so it is built as a Bridge with a second kind of end,
not as a new thing.

## What changes

- **A Bridge ends on a Loose topic or on a Concept.** A Bridge gains `To`, the explored Concept it ends on, empty for a
  Bridge to a Loose topic. Its stones hang from its start, as now, so every Concept keeps one parent and the map stays
  one tree. Its last Hop, from its last stone to `To`, is a Cross-link: the only line a Concept can have to a Concept
  that isn't its parent or child. `Bridge.StonesOf` is unchanged; the closing Hop is the Cross-link from its last stone
  to `To`, so the Cross-links table needs no new column.
- **At least 2 Hops.** One Hop would be no stone and only a Cross-link, which a Bridge can't hold (nothing to cement,
  nothing to remove). So a Bridge between two Concepts has at least one new stone. A reach's range keeps its most, and
  its least is raised to 2: Close is 2, Middling 2 to 4, Far 4 to 6, by the same settings.
- **The way that already joins them.** Before asking, the server finds the shortest way between the two over
  Connections and Cross-links (the walk `DistancesFrom` already does, kept with its steps), the tree's way where two
  are as short. The model is shown it as sentences, "Tom Hanks career, starred in, Bosom Buddies; …", and told to find
  another that goes through none of them under any name. The server already refuses any stone named as an explored
  Concept, so the way's Concepts can't come back by their names. It also refuses a stone named as one of their other
  names (`Concept.OtherNames`), which explored Concepts keep, so that "Ronny Howard" doesn't slip "Ron Howard" back in.
- **It ends where it reaches the far Concept.** As with a Loose topic: the last Hop's name is the far Concept's, and a
  stone before it named as the far Concept or one of its other names ends the Bridge there, the closing Hop taking that
  stone's label. The model doesn't give other names for the far Concept, since the map has them.
- **One planning call, the same checks, cap and one more try.** The same loop as ADR 0016: up to three asks within
  `Bridge:Cap`, then one more try under `Bridge:MoreCap`, kept for 30 minutes for its asker. What is kept, and what
  marks a Bridge as being planned, are keyed by the journey and the two Concepts, not by a Loose topic. Planning is a
  call of the kind `bridge`, counted at the start, and takes one permit of the writing limit.
- **Checked again as it is saved.** Both ends still on the map, explored, and not the same Concept; no stone named as
  either end, another stone, an explored Concept, or another name of a Concept on the way; and, where several Bridges
  join the same two, no stone named as a stone of another of them.
- **Writing a stone knows both ends.** `NeighboursOf` gives the last stone the closing Hop as its Hop out, and the far
  Concept where it gives a Loose topic now, with the reader's steer (below) as the reason. The far Concept is explored,
  so the last stone also gets the start of its text, as every stone gets the start of the stone before's.
- **Cemented, removed and replaced as now.** Exploring any stone cements it. Removing an uncemented one deletes its
  stones, and with them the closing Cross-link, as the Cross-link's ends cascade. Try another and Reach further replace
  it once a new one is saved. A cemented one stays as a branch with one Cross-link, which is what the map would hold if
  the reader had built it by hand.
- **When an end is deleted.** Deleting the start takes the Bridge, as its branch does now. Deleting the far Concept, or
  anything above it, takes an uncemented Bridge to it too, since it leads nowhere then: the delete's warning counts its
  stones with the rest. A cemented one stays as a branch, its closing Cross-link gone with the Concept and its `To`
  emptied.
- **A steer, if the reader likes.** One line, such as "through his directing", kept on the Bridge as `Why` and given to
  the model when planning and writing, as a Loose topic's reason is. Try another keeps it.

## Where it goes

- **Data version 29.** Bridges gain `ToId` (a Concept, `SetNull` on delete, the writer tidying first as above) and
  `Why`. docs/database-versions.md, `DataVersion.Current`, and the export test's `version: 29` in
  src/web/e2e/journeys.spec.ts move with it, and the single migration is replaced.
- **The journey file and the schema.** `BridgePart` gains `toId` and `why`, both null for a Bridge to a Loose topic, and
  docs/journey.schema.json is written again (`LAPILLOS_WRITE_SCHEMA=1`). Import checks that `toId` is an explored
  Concept in the file other than the start, that no stone of that Bridge is a Loose topic, and that one Cross-link in
  the file runs from its last stone to `toId`; a Bridge that fails is a problem like any other.
- **The MCP server.** `get_journey` shows `toId` and `why` on each Bridge. Agents don't plan Bridges: one that wants
  another way adds Concepts and a Cross-link itself, as it can now. Since
  [ADR 0048](0048-agents-build-bridges-when-asked.md), an agent plans one when its Person asks it to.
- **The API.** `POST /api/journeys/{id}/bridges` with `{from, to, reach, why, replacing}`, and `.../bridges/more` for one
  more try, streaming the events a Bridge to a Loose topic streams: steps, `bridged`, `noBridge`, `capReached`, `done`
  or `error`. Refusals reuse `fromInvalid`, `bridging`, `bridgeCemented` and `noMoreTry`, with `toInvalid` for a far
  end that isn't an explored Concept other than the start. `BridgeView` gains `toId`, `toLabel` and `why`.
- **The overview.** A Bridge's pair is its start and its `To`, where it has one.
- **Public links.** An uncemented Bridge to a Concept stays off a public link, as an uncemented Bridge to a Loose topic
  does. Once cemented, all its stones and its closing Cross-link show.
- **The map (Claude Code's side).** The closing Hop is drawn as a Hop while the Bridge is uncemented, with its label, even
  while Cross-links are hidden, and as a Cross-link once it is cemented. It may stretch across the map; React
  Flow draws it, and how it looks is for the map to tune. Picking the far Concept lights the way that already joins them.

## Considered

- **A new kind, apart from Bridges.** It would repeat the planning loop, the cap, the checks, Write the bridge,
  cementing and removal, for an end that differs in one field.
- **Keeping the closing Hop on the Bridge (`ToLabel`) instead of a Cross-link.** It keeps "Cross-link" for two explored
  Concepts and isn't hidden by the toggle, but it is a new kind of line to export, import, draw and delete, and once
  cemented the map would hold a line that is neither a Connection nor a Cross-link.
- **Routing through other explored Concepts.** A way through Rance Howard is a real alternative, but its middle would
  need Cross-links into stones that have parents of their own, and a Bridge would no longer be its own stones. Not in
  step 1.
- **Letting the model pick either end.** The reader asked about two Concepts; picking them is the point.

## Choices settled

Sean, 16 December 2026, took the suggested answer in each.

1. **How the way to avoid is found.** Suggested: the shortest way over Connections and Cross-links, the tree's way on a
   tie. Or: always the tree's way, the solid lines the reader sees.
2. **Where it starts.** Suggested: the stones hang from the Concept picked first, and the map offers a swap. Or: the
   model picks the end that gives the better Bridge.
3. **Reach.** Suggested: the same three, with 2 Hops the least. Or: a single reach, since the ends are fixed.
4. **When there is no way.** Suggested: as now, `noBridge` with the model's reason, Reach further, and one more try
   after the cap. Nothing joins the map.
5. **More than one between the same two.** Suggested: allowed, each kept apart from the others' stones. Or: one, with
   Try another to swap it.
6. **A steer.** Suggested: an optional line, kept on the Bridge.
7. **Where it shows.** Suggested: Build a bridge gains "Between two Concepts", from the open Concept to one picked on the
   map, and a stone's menu offers "Another way to…".
8. **Bridge or a new kind.** Suggested: a Bridge with a Concept for its end.
9. **Public links.** Suggested: shown once cemented, as other Bridges are.
