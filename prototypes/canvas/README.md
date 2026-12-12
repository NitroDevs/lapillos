# Canvas prototype

Throwaway, front-end-only code. It answers one question:

> Does exploring concepts on a spatial canvas feel good?

## Run it

```powershell
cd prototypes/canvas
npm install
npm run dev
```

Then open http://localhost:5183. Nothing is saved: reloading clears the map.

## Getting around

- Click a Related Topic (dashed outline) to explore it. Ctrl-click explores it without leaving the Concept you are reading.
- Wheel over the text scrolls it. Wheel over the ground zooms, and dragging pans.
- Arrow keys point, Enter opens, Esc steps back to the text and then to the whole map. Up and Down scroll while the text has focus.
- Backspace returns to the previous Concept, F shows the whole map, C toggles cross-links.

## What is faked

- **The AI.** `src/ai.ts` streams hand-written text from `src/canned.ts` with simulated delays. No API calls are made. A real backend would implement the `ConceptAi` interface in that file.
- **Content.** 21 Concepts around photosynthesis are written by hand, from general knowledge and without sources checked. Everything else gets text labelled as placeholder.
- **Sources.** Shown as "Model (simulated)". Assets are left out.
- **Failures.** The fake AI never fails, so the return to Unexplored has no visible design yet.

## Departures from CONTEXT.md, on purpose

- Cross-links join Concepts outside the parent-child tree.
- Exploring a name that is already on the map links to the existing Concept instead of making a second one.
