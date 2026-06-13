# Feature Specification: Concept Explorer

**Feature Branch**: `001-concept-explorer`

**Created**: 2026-06-13

**Status**: Draft

**Input**: User description: "i plan to create an app that helps me explore concepts visually..."

## User Scenarios & Testing *(mandatory)*

### User Story 1 - Start a Knowledge Journey (Priority: P1)

A user launches the app and begins a new knowledge journey by entering a starting concept.
The app generates content for that concept via the configured AI provider and displays it
alongside 4 suggested related topics. The concept appears as the root of a new concept tree.

**Why this priority**: This is the core value loop — without starting a journey and getting
content for a concept, nothing else in the app is useful.

**Independent Test**: Can be fully tested by launching the app, entering a starting concept,
and verifying that content is generated and displayed with 4 related topics, with the concept
tree showing the root node. Delivers a complete read-and-explore MVP.

**Acceptance Scenarios**:

1. **Given** the app is open with no active journey, **When** the user enters a concept name
   and starts a new journey, **Then** the app generates content for that concept, displays it,
   shows the concept in a concept tree as the root node with status "reading", and presents
   4 related topics.
2. **Given** content for a concept was generated, **When** the user views the concept panel,
   **Then** the retrieval date and all sources (URLs or "model") are visible.
3. **Given** a concept has related topics listed, **When** the user requests more related topics,
   **Then** additional related topics are appended to the list.
4. **Given** the user is reading a concept, **When** they request more information on that concept,
   **Then** the app generates and appends extended content for the same concept.

---

### User Story 2 - Explore and Navigate the Concept Tree (Priority: P2)

A user selects a related topic from the current concept to explore further. The app generates
content for that topic, adds it to the concept tree as a child of the current concept, and
displays it. The user can navigate between any visited concept by clicking nodes in the tree,
or scroll around the tree to get an overview. Unexplored related topics appear as nodes in the
tree that have not yet been expanded.

**Why this priority**: The tree navigation and branching exploration is the defining feature
of the app — it transforms linear reading into a structured knowledge map.

**Independent Test**: Can be tested by exploring at least two related topics from the root
concept, verifying the tree shows parent-child connections, and confirming navigation between
nodes works by clicking. Requires User Story 1 to be complete first.

**Acceptance Scenarios**:

1. **Given** a related topic is shown for the current concept, **When** the user selects it
   to explore, **Then** the app generates content for that topic, adds it as a child of the
   current concept in the concept tree with status "reading", and displays its content.
2. **Given** multiple related topics have been explored, **When** the user scrolls and clicks
   on any node in the concept tree, **Then** the content for that concept is displayed without
   a page reload.
3. **Given** the concept tree has several nodes, **When** the user views the tree, **Then**
   nodes with status "reading", "loading", and "unexplored" are each visually distinct.
4. **Given** the user has explored a branch deeply, **When** they click a node higher in the
   tree, **Then** the app navigates to and displays that concept's cached content.

---

### User Story 3 - Manage Knowledge Journeys (Priority: P3)

A user can view a list of all their knowledge journeys, resume a previously created journey,
archive a journey they are done with, or permanently delete a journey. A journey shows its
start date and the date it was last expanded with new concepts.

**Why this priority**: Persistence and organization of journeys enables the app to be useful
beyond a single session and grows its value over time.

**Independent Test**: Can be tested by creating two journeys, archiving one, resuming the
other, and verifying all dates and statuses are displayed correctly.

**Acceptance Scenarios**:

1. **Given** the user has at least one knowledge journey, **When** they open the journey list,
   **Then** each journey shows its name (starting concept), start date, last-expanded date,
   and status (active or archived).
2. **Given** an archived journey exists, **When** the user chooses to resume it, **Then** the
   journey becomes active and the user is taken to its concept tree at the last viewed concept.
3. **Given** an active or archived journey exists, **When** the user deletes it, **Then** all
   journey data including concepts, connections, assets, and cached content is removed.
4. **Given** a journey is active, **When** the user archives it, **Then** it moves to the
   archived state and no longer appears in the active journeys list.

---

### User Story 4 - Configure AI Provider (Priority: P4)

A user configures the app with their own API key and selects their preferred AI provider
(Claude, OpenAI, or Gemini). All AI-driven content generation for concepts and related topics
uses this configured provider.

**Why this priority**: The app cannot function without a valid AI provider configuration;
however, this is a one-time setup step that does not change the core user experience.

**Independent Test**: Can be tested by configuring each of the three supported providers,
generating content for a concept with each, and verifying the source is recorded as "model".

**Acceptance Scenarios**:

1. **Given** the app has no AI provider configured, **When** the user opens settings and
   provides an API key and selects a provider (Claude, OpenAI, or Gemini), **Then** the
   configuration is saved and subsequent content generation uses that provider.
2. **Given** a provider is configured, **When** content generation fails due to an invalid
   API key, **Then** the app displays a clear error message and prompts the user to check
   their configuration.
3. **Given** content was generated with a specific provider, **When** the user views the
   concept's sources, **Then** the source is recorded as "model".

---

### User Story 5 - Refresh Cached Content (Priority: P5)

A user can request a manual refresh of cached content for any concept in their journey.
The app re-generates or re-retrieves the content, updates the retrieval date, and replaces
the cached version.

**Why this priority**: Content freshness is secondary to exploration; most users will be
satisfied with cached content during a session. Refresh is a utility feature.

**Independent Test**: Can be tested by generating content for a concept, noting the retrieval
date, requesting a refresh, and verifying the date updates and new content is displayed.

**Acceptance Scenarios**:

1. **Given** cached content exists for a concept, **When** the user requests a refresh,
   **Then** the app re-generates content via the AI provider, replaces the cached version,
   and updates the retrieval date displayed on the concept.
2. **Given** an asset is associated with a concept, **When** the user requests a refresh,
   **Then** the asset is re-retrieved and its retrieval date is updated.

---

### Edge Cases

- What happens when the AI provider returns no related topics? The app MUST display a message
  indicating no suggestions are available and allow the user to request more.
- What happens when content generation fails mid-journey? The concept remains in "unexplored"
  status and the error is shown; the rest of the journey is unaffected.
- What happens when a concept tree becomes very large? The tree MUST remain scrollable and
  navigable regardless of the number of nodes.
- What happens when the user selects the same related topic from two different parent concepts?
  Each occurrence is treated as a fully independent concept node with its own generated content,
  its own connections, and its own retrieval date. No content sharing or deduplication occurs
  within a journey. The concept tree is always a pure tree (no shared nodes, no DAG).
- Offline / connectivity loss is out of scope. The server runs locally and is assumed to always
  be available; no connectivity handling is required.

## Requirements *(mandatory)*

### Functional Requirements

**Knowledge Journeys**

- **FR-001**: System MUST allow users to create a new knowledge journey by entering a starting concept.
- **FR-002**: System MUST record a start date when a journey is created and update the last-expanded
  date each time a new concept is added to the journey.
- **FR-003**: System MUST allow users to archive a knowledge journey, making it inactive but preserving all data.
- **FR-004**: System MUST allow users to resume an archived knowledge journey.
- **FR-005**: System MUST allow users to permanently delete a knowledge journey and all associated data.
- **FR-006**: System MUST display a list of all journeys (active and archived) with name, start date,
  last-expanded date, and status.

**Concept Tree**

- **FR-007**: System MUST display concepts as nodes in a visual concept tree, with connections
  representing exploration paths between concepts.
- **FR-008**: System MUST allow the user to navigate the concept tree by scrolling and clicking nodes.
- **FR-009**: System MUST visually distinguish concepts by exploration status: "unexplored",
  "loading" (content generation in progress), and "reading" (content available and displayed).
  A concept transitions to "reading" only once its content has been fully generated and is
  shown to the user.
- **FR-010**: System MUST track connections between concepts, preserving parent-child relationships
  within each knowledge journey.

**Concept Content**

- **FR-011**: System MUST generate content for a concept using the user's configured AI provider.
- **FR-012**: System MUST display the retrieval/generation date for each concept's content.
- **FR-013**: System MUST record all sources used for a concept: URLs for web-retrieved content,
  or "model" for AI-generated content.
- **FR-014**: System MUST store all generated concept content as files on the local server.
  When a user revisits a concept node or resumes a journey, content MUST be read from the
  stored files rather than re-generated. Re-generation only occurs on explicit user request.
- **FR-015**: System MUST allow users to manually refresh cached content for a concept,
  updating the retrieval date upon refresh.
- **FR-016**: System MUST allow users to request more detailed information on the currently
  viewed concept, appending it to the existing content.

**Related Topics**

- **FR-017**: System MUST suggest 4 related topics when content for a concept is first generated.
  Related topics MUST be derived from the content of the concept.
- **FR-018**: System MUST allow users to request additional related topic suggestions beyond
  the initial 4.
- **FR-019**: System MUST represent unselected related topics as "unexplored" nodes in the
  concept tree connected to their parent concept.

**Assets**

- **FR-020**: System MUST support associating assets (images, audio, video, PDF) with a concept.
  Assets are AI-suggested public URLs displayed inline within the concept panel; the app does not
  download or store asset files locally.
- **FR-021**: System MUST record the following metadata for each asset: type (image, audio,
  video, or PDF), public URL, retrieval date (when the AI identified the asset for inclusion),
  accessed status (whether the user has opened/viewed the asset), and reason (a short description
  of why the asset was included in the concept).
- **FR-022**: System MUST display the retrieval date and reason for each asset associated with
  a concept. The accessed status MUST be updated when the user opens the asset.

**AI Provider**

- **FR-023**: System MUST allow users to configure an AI provider by entering an API key and
  selecting from Claude, OpenAI, or Gemini.
- **FR-024**: System MUST use the configured AI provider for all content generation and
  related topic suggestions.
- **FR-025**: System MUST display a clear error when content generation fails due to provider
  or API key issues.

### Key Entities

- **Knowledge Journey**: An independent exploration session. Has a name (derived from its
  starting concept), start date, last-expanded date, and status (active or archived). Contains
  one concept tree.
- **Concept**: A topic within a knowledge journey. Has a name, generated content, exploration
  status (unexplored or reading), and a retrieval date. Belongs to exactly one knowledge journey.
- **Connection**: A directed link between two concepts within a knowledge journey, representing
  the exploration path (parent → child).
- **Related Topic**: A suggested concept for further exploration, derived from the content of a
  concept. Appears as an "unexplored" concept node in the tree until the user selects it, at
  which point it transitions to "loading" while content is generated, then to "reading" once
  content is available.
- **Asset**: A media item (image, audio, video, or PDF) associated with a concept. Identified by
  the AI model as relevant and represented as a public URL displayed inline. Has a type, public
  URL, retrieval date (when the AI identified it), accessed status (whether the user has opened
  it), and reason (why it was included).
- **Source**: A record of the origin of content or an asset. Either a URL (web-retrieved) or
  "model" (AI-generated). Associated with a concept or asset.

## Success Criteria *(mandatory)*

### Measurable Outcomes

- **SC-001**: A user can start a new knowledge journey and view generated content for their
  starting concept within 60 seconds of opening the app for the first time.
- **SC-002**: After exploring a concept, the user can see the concept tree update with the new
  node and navigate to any other node in the tree without a page reload.
- **SC-003**: When a user revisits a concept node or resumes a journey, content is served
  immediately from server-side stored files with no re-generation. Re-generation only occurs
  when the user explicitly requests it.
- **SC-004**: The retrieval/generation date is visible for every concept and asset without any
  additional interaction (no hover or click required to reveal it).
- **SC-005**: The user can switch between Claude, OpenAI, and Gemini as AI providers without
  losing any existing journey data.
- **SC-006**: The concept tree remains scrollable and all nodes remain reachable regardless of
  the number of concepts in the journey.

## Assumptions

- The app is a single-user web application; no authentication, accounts, or multi-user sync are
  required.
- Asset discovery (finding images, audio, or video relevant to a concept) is handled by the AI
  model suggesting public URLs; the app does not independently scrape the web for assets.
- Mobile and tablet support are out of scope for the initial version; the app targets desktop
  browsers.
- The AI provider API keys are entered by the user and stored locally on the server; the app does
  not validate key permissions beyond attempting a generation and reporting errors.
- A "knowledge journey" with the same starting concept as a previous journey is treated as a
  completely separate journey with its own concept tree; no automatic deduplication or merging
  of concepts across journeys occurs.
- Related topics are always generated by the AI from the concept's content; there is no manual
  tagging or linking of concepts by the user in v1.

## Technical Constraints

- **Runtime**: C# ASP.NET Core with Blazor Server. All rendering, file I/O, and AI API calls
  occur server-side; the browser communicates via SignalR. Blazor Server is chosen over Blazor
  WASM because it keeps API keys server-side, makes file system access straightforward, and
  eliminates the need for a separate API layer — with the app running on localhost, SignalR
  latency is negligible.
- **Data storage**: File/folder-based storage on the local machine. A data access abstraction
  layer MUST be used so the storage mechanism can be swapped (e.g., to SQLite or another store)
  without changing application logic.
- **Data location**: All journey data is stored on the local machine (server process); no cloud
  sync is in scope.

## Clarifications

### Session 2026-06-13

- Q: How are assets sourced and what metadata do they carry? → A: Assets are AI-suggested public URLs displayed inline (not downloaded locally). Each asset carries: type (image, audio, video, PDF), public URL, retrieval date, accessed status (true/false), and reason (short description of why it was included).
- Q: What is the local persistence approach? → A: Local server (ASP.NET Core + Blazor Server). File/folder-based storage with a data access abstraction layer. Blazor Server chosen over Blazor WASM: file I/O and AI API calls stay server-side, API keys never leave the server process, SignalR over localhost is effectively instant.
- Q: When the same concept name is explored from two different parent concepts, are the nodes shared or independent? → A: Fully independent — each occurrence is its own node with its own generated content, retrieval date, and connections. The concept tree is always a pure tree; no DAG or deduplication.
- Q: What does "cached" content mean, and is offline use in scope? → A: Content is stored as files on the local server (not browser cache). Revisiting a concept reads from stored files instead of re-generating. Offline use is out of scope — the server runs locally and is always assumed available.
- Q: When does a concept node transition from "unexplored" to "reading"? → A: Via a transient "loading" state — transition to "loading" on selection, then to "reading" once content is fully generated and displayed. Three distinct visual states: unexplored, loading, reading.
