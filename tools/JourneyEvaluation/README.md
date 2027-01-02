# Checking planned journeys

What [Evaluating planned journeys](../../docs/evaluating-journeys.md) checks by a script: the lists, fixed before any
journey is written, and the checks. Nothing here asks a paid model anything. It needs Node and no packages.

| File | What it is |
| --- | --- |
| `colonies.json`, `mathematics.json`, `presidency.json`, `elements.json` | Each journey's starting Concept, Goal, limits and agreed items, with other names each goes by |
| `check.mjs` | Checks an exported journey against its list, and picks what to read |
| `rehearse.mjs` | Writes the four with the scripted model and checks them. It refuses any other model, and any server but this computer's |
| `run.mjs` | Plans, then writes, one journey with a real model. **It spends money.** It refuses to start unless the server has the model and the Daily cap it is told to expect, and no journeys but these. With `dates` at the end it finds the journey's dates too, and saves its Timeline |
| `check.test.mjs` | `node --test tools/JourneyEvaluation` |

## Check a journey

Export it with **Export journey**, import that file, and export the copy. Then:

```powershell
node tools/JourneyEvaluation/check.mjs tools/JourneyEvaluation/colonies.json colonies.json colonies-again.json
```

Each check passes or fails, and it exits with 1 if any fails. Without the third file, Export isn't checked. It ends with
the 8 Concepts to read, the same for every route and model, and up to 10 Cross-links to judge.

**Look at a failure before counting it.** An item passes only by a name in its list, so a good Concept with an unusual name
is reported missing, with names like it to look at. Add the name to `also` if it is the same thing, and say so in the
results. An atomic number is checked only where the text
gives one, and may be told of another element, so look at how many were told. A sequence's steps must run from the
earlier to the later, though the app also takes a Connection the other way round.

## Rehearse

Start the app with the scripted model and a database of its own, as [AGENTS.md](../../AGENTS.md) says, then:

```powershell
node tools/JourneyEvaluation/rehearse.mjs http://localhost:5180 data/rehearsal colonies mathematics presidency elements
```

The scripted model plans the same three topics for anything, so the map is made from the list, in even groups. That tries
the writing, the relationships, the export and the checks, not planning.

## Where the lists come from

Compared on 28 December 2026: the elements with [PubChem's periodic
table](https://pubchem.ncbi.nlm.nih.gov/periodic-table/), and the presidencies and the mathematics codes with Wikipedia's
lists. The 24 areas of mathematics are a proposal until they are agreed.
