# Quickstart Validation Guide: Concept Explorer

**Feature**: 001-concept-explorer
**Date**: 2026-06-13

This guide describes how to validate that the implemented feature works end-to-end.
It is not an implementation guide — for code structure see [plan.md](plan.md),
for data shapes see [data-model.md](data-model.md).

---

## Prerequisites

- .NET 10 SDK installed (`dotnet --version` shows `10.x`)
- A valid API key for at least one supported provider (Claude, OpenAI, or Gemini)
- A modern desktop browser (Chrome, Edge, or Firefox)

---

## Setup

```powershell
# From repo root
cd src/ConceptExplorer
dotnet run
```

The app runs on `http://localhost:5000` (or the port shown in the terminal).
Open the URL in a browser.

---

## Scenario 1: Configure AI Provider (User Story 4)

**Goal**: Verify provider configuration is saved and used.

1. Navigate to **Settings** (`/settings`)
2. Select a provider (e.g., Claude)
3. Enter a valid API key
4. Click Save
5. Verify: no error shown; settings saved to `data/settings.json`

**Expected**: `data/settings.json` contains `{ "Provider": "Claude", "ApiKey": "..." }`

---

## Scenario 2: Start a Knowledge Journey (User Story 1)

**Goal**: Verify the core content generation loop.

1. Navigate to **Home** (`/`)
2. Enter a starting concept (e.g., `Quantum Entanglement`) and click **Start Journey**
3. Verify: journey appears in the journey list with today's start date and status `Active`
4. Verify: app navigates to `/journey/{id}`
5. Verify: the concept tree (left panel) shows `Quantum Entanglement` as the root node
6. Verify: the root concept is in `Loading` status while content generates
7. Verify: once content is ready:
   - Concept status changes to `Reading`
   - Content is displayed in the right panel with a retrieval date visible
   - 4 related topic chips are shown below the content
   - At least one source is listed (value: `"model"`)
8. Verify: `data/journeys/{id}/concepts/{root-id}/content.txt` exists and contains the generated content

**Expected outcome matches SC-001**: Journey started and content visible in under 60 seconds.

---

## Scenario 3: Explore and Navigate the Concept Tree (User Story 2)

**Goal**: Verify tree branching and node navigation.

1. From Scenario 2, click one of the 4 related topic chips (e.g., `Bell's Theorem`)
2. Verify: `Bell's Theorem` appears as a child node of `Quantum Entanglement` in the tree with `Loading` status
3. Verify: content generates and the node transitions to `Reading`
4. Click a second related topic from the original concept's panel (navigate back to `Quantum Entanglement` first)
5. Verify: a second child node is added to the tree
6. Click `Quantum Entanglement` in the tree
7. Verify: its cached content loads instantly (SC-003) with no new generation

**Expected**: Tree shows root + 2 children; clicking any node displays its content immediately.

---

## Scenario 4: Request More Related Topics

**Goal**: Verify the "request more" flow.

1. On any `Reading` concept, click **Show more related topics**
2. Verify: additional topic chips appear (beyond the original 4)
3. Verify: new unexplored nodes appear in the concept tree for the new topics

---

## Scenario 5: Request More Information

**Goal**: Verify content expansion.

1. On any `Reading` concept, click **Tell me more**
2. Verify: the concept transitions briefly to a loading state
3. Verify: additional content is appended to the existing content in the panel
4. Verify: retrieval date updates

---

## Scenario 6: Manage Knowledge Journeys (User Story 3)

**Goal**: Verify journey lifecycle operations.

1. Navigate to Home — verify the journey from Scenario 2 is listed with start date and last-expanded date
2. Create a second journey with a different concept
3. Archive the second journey
4. Verify: it no longer appears in the active list (or is clearly marked archived)
5. Resume the archived journey — verify it returns to Active status
6. Delete the first journey
7. Verify: the journey is removed from the list
8. Verify: `data/journeys/{first-journey-id}/` folder no longer exists on disk

---

## Scenario 7: Refresh Cached Content (User Story 5)

**Goal**: Verify manual refresh updates content and date.

1. On any `Reading` concept, note the current retrieval date
2. Click **Refresh**
3. Verify: concept transitions to `Loading` then back to `Reading`
4. Verify: retrieval date is updated to the current time
5. Verify: `content.txt` on disk has been overwritten

---

## Scenario 8: Asset Display

**Goal**: Verify asset metadata and accessed tracking.

1. After generating content for a concept, look for the asset list below the content
2. Verify: each asset shows its type icon, reason, and retrieval date (SC-004)
3. Click an asset link
4. Verify: the link opens in a new browser tab
5. Verify: the asset is now shown with a "visited" style in the panel

---

## Validation Checklist

| Scenario | Success Criteria Reference |
|----------|---------------------------|
| 1 — Configure provider | FR-023, FR-024 |
| 2 — Start journey + generate content | SC-001, FR-001, FR-007, FR-011, FR-017 |
| 3 — Tree navigation + cached revisit | SC-002, SC-003, FR-008, FR-009 |
| 4 — More related topics | FR-018, FR-019 |
| 5 — Expand content | FR-016 |
| 6 — Journey lifecycle | FR-003, FR-004, FR-005, FR-006 |
| 7 — Refresh content | FR-015, SC-003 |
| 8 — Asset display + access tracking | FR-021, FR-022, SC-004 |
