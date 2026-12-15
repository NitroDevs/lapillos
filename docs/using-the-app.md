# Using the app

See [CONTEXT.md](../CONTEXT.md) for what the words used here mean.

## Starting from a picture

On the start page, the picture button beside Explore starts a journey from a picture: choose one, paste it into the
field, or drop it on the page. Ask about it, such as "What flower is this?", or leave the field empty, and Explore. The
AI names the Concept the picture shows, or the one that answers your question, and the journey starts there, as if
you had typed that name. Naming it is one more paid call, counted with the starting Concept's cost and against the
[writing limit](costs-and-limits.md).

The browser makes the picture smaller before sending it, with no side over 1,536 pixels, and leaves its metadata
behind, such as where a photo was taken. It goes to the AI provider, but Lapillos doesn't keep it. A picture the
browser can't read, such as an iPhone's HEIC in some browsers, is refused: save it as a JPEG or PNG first.

## Getting around

- Click a Related Topic to explore it. Ctrl-click explores it while you keep reading. On a touch screen, and in the
  list below the text on a small one, "For later" does that.
- Ask a question below the text, and the answer joins it under your question. "Explore this as its own topic", below
  an answer or anything else you added, opens a Concept about it, and leads back to that one from then on.
- Select words in the text to explore them as a Concept of their own. Ctrl-click explores them while you keep reading.
  The words stay marked and lead to that Concept. Stones that were your idea, not the AI's, say "Yours".
- Wheel over the text scrolls it. Wheel over the ground zooms, and dragging pans.
- Arrow keys point, Enter opens, Esc steps back to the text and then to the whole map.
- Backspace returns to the previous Concept, F shows the whole map, C toggles Cross-links, A toggles Age: how long ago
  you explored each Concept, in place of its summary.
- ? lists every key, as does Keyboard shortcuts in the Menu. Keys typed in a field, or while a window such as Costs is
  open, are that field's or window's own.
- The MiniMap, bottom right while a Concept is open, moves the map where you click or drag in it. Zoomed right out, a
  journey of about 100 Concepts fits on a laptop's screen.
- The small arc and number on a Concept count its Cross-links. Point at it, by pointer or arrow keys, to bring them
  forward while the rest of the map dims.
- Replay, on the whole map, shows how the map grew and where you were at each step. It plays by itself, unless your
  system asks for less motion. Drag the slider or use the left and right arrows to step, Space to play or pause, and
  Esc to leave. Click a stone to open it.
- On the whole map, Esc or a click on the ground lets go, so that the map shows evenly again.
- A small number after a sentence is a citation, in a journey that uses Wikipedia or your Zotero library. Select it for
  a look at what the sentence draws on. Sources, below the text, lists every article, reference and passage cited. See
  [Sources](sources.md).
- On a phone the open Concept fills the screen, with its Related Topics listed below the text. Map shows the stones
  around it.

## The library

- The mark and the name, at the top left of every page, open the library, All journeys: every journey, by subject
  and by when you last added to it. The AI picks the subject from the starting Concept. The order "Longest untouched first" brings back what you may have forgotten.
- To find something you read, search in the library. Each result is a Concept, and opens its journey there. Search
  matches whole words and the start of the last word typed, with English word endings.
- Search also finds a Concept by its other names: up to five that the AI gives as it writes the Concept, such as a
  synonym, an older name or an abbreviation, so "magma" can find Lava. A result found that way says which other name
  matched. A Concept explored before other names were kept gets them the next time more Related Topics are asked for it.
- Import journey, in the library, opens a journey file as a new journey. See [Sharing journeys](#sharing-journeys).

### Archiving a journey

A journey you are done with for now can be archived. It leaves the library's main list and its Subjects, and Archived,
with how many there are, lists it instead. Nothing in it changes or is lost: it opens, reads and works as before, search
still finds it (each result says when its journey is archived), and archiving doesn't count as adding to it. Bring it
back to put it in the main list again; only that does, so writing in an archived journey leaves it archived. Only the
owner archives or brings back a journey, and the choice is the owner's alone: a Person it is shared with sees it where
it was. An export doesn't say whether a journey was archived, and an imported journey starts in the main list.

| Request | What it does |
| --- | --- |
| `PUT /api/journeys/{id}/archived` | `{"archived": true}` archives the journey, `{"archived": false}` brings it back. `204`; `400` with `archivedInvalid` without a true or false; owner only. |
| `GET /api/journeys?archived=true` | The library's archived journeys, with the same paging, Subjects and ages as the main list. Every page has `archived`, how many of the chosen journeys (Mine or Shared) are archived, whatever Subject or age is picked. |

A search result found by another name has `alsoCalled`, the other name that matched, and a Concept on the map has
`otherNames` once it has any.

A journey, in the library or opened, has `archivedAt`, empty while it isn't archived, and a search result has
`archived`.

In the web app:

- **Menu, on the map:** Archive journey for the owner, or Bring back when it is archived. It doesn't ask first.
- **Library:** Archived (n), beside Mine and Shared with me, shown while n is above 0, lists the archived journeys, and
  the address keeps it (`/journeys?archived=true`). Each has Bring back. It sits with Mine and Shared, rather than with
  the Subjects, so that a phone, which shows Subjects as a list to choose from, has it too.
- **Map of an archived journey:** "Archived. Bring back" under the masthead, for the owner.
- **Search results:** "also called Magma" beside the name when `alsoCalled` is set, and a small Archived mark.
- **An explored Concept's card:** "Also called …" under its name. A Concept just explored shows them once the journey
  is opened again, as the `connected` event doesn't carry the explored Concept itself.

## Menu

Menu, beside the mark at the top left of every page, holds what can be done from there. AI models and Costs are on every page,
and New journey on the library and the map. On the map it also holds what acts on the whole journey:

- **Keyboard shortcuts** lists every key the map answers to.
- **Export journey** downloads the open journey as one JSON file, `lapillos-<name>-<date>.json`: every Concept with all
  its text, the passages each Section cites, and the Cross-links. Related Topics not yet explored are in it too,
  without text. It is meant to be kept, read and shared.
- **AI models** lists the providers that can write, and switches between them. See
  [AI providers](ai-providers.md#switching-while-it-runs).
- **Costs** shows what the AI has cost: this journey so far, its dearest topics and each model's share, and below it
  what you asked for, this month and in all. An admin also sees every journey's, each model's share and, with
  sign-in on, each Person's. See [Knowing what it costs](costs-and-limits.md#knowing-what-it-costs).
- **Delete journey** deletes the open journey and everything in it for good, after asking.

## Writing a Concept afresh

Below each explored Concept's text, the card says when it was written and by which models, such as "Written on
December 13, 2026 by OpenAI · gpt-6.2-sol." A text written a while ago, or by a model you'd rather not trust as much,
may be worth writing again.

A Concept explored a while ago, or with another model or other Sources, can be written again with what is known now.
**Write afresh**, below an explored Concept's text, rewrites it with the model chosen now and the Sources the journey
uses, Section by Section, keeping each heading and question as it was. Its map, summary, topics and Cross-links stay as
they are. The text stays on the card, dimmed, while the new one is written, and is replaced only once all of it is
written and saved; if anything fails, the text stays as it was. Each Section counts against the
[writing limit](costs-and-limits.md).

The text it had is kept as an earlier version. **Earlier versions**, beside Write afresh, lists every version with when
it was written and by which model, and **Bring back** makes one the text again, keeping the one shown now. Highlights
stay with the version they were made in, and "Tell me more" and questions add to whichever version is current. An
export holds only the text as it is now.

The web app uses these endpoints:

| Request | What it does |
| --- | --- |
| `POST /api/journeys/{id}/concepts/{conceptId}/refresh` | Writes the Concept afresh, streamed as one JSON event per line: `rewriting` (the Section's position) before each Section, `text` and `pictured` as when exploring, `rewritten` after each (its Sources, passages, picture and `media`), then `refreshed` (the new version and when) and `done`, or `failed`, which leaves the text as it was. `409` when the Concept is unexplored or being written, `429` over the writing limit. |
| `GET /api/journeys/{id}/concepts/{conceptId}/versions` | Every version of its text, newest first: `version`, `current`, how many `sections`, when it was written, and its `writers` (model and provider). |
| `GET /api/journeys/{id}/concepts/{conceptId}/versions/{version}/sections` | That version's Sections, as `sections` gives the current ones. |
| `POST /api/journeys/{id}/concepts/{conceptId}/versions/{version}/restore` | Brings that version back, keeping the current one as another. Returns the versions. `409` while the Concept is being written. |

Exports are now version 19. Version 7 added each Section's provider, version 9 names every passage's Source by its
id, keeps each Source's own fields (its locator, link, byline and handle) in the same shape for all of them, and can
leave out text from the reader's own Sources, as in [Sources](sources.md#how-sources-fit-together), and version 10
gives a Concept tied to an item in a Source, such as a file in a repository, its `anchor`. Versions 11 to 17
changed only the database, for sign-in, sharing and archiving. Version 18 gives a Concept its `otherNames`, left out
when it has none, and version 19 gives a Section its `media`, also left out when it has none. Files of version 5 to 19
import.

## Sound, film and documents

Besides its picture, the first text of a Concept written from Wikipedia can come with up to three of the article's own
recordings, films and PDFs, such as a bird's call or a video of an eruption. Only files on Wikimedia Commons with a
licence named are kept, only when the text cites the article, and only as addresses: your browser loads them from
Wikimedia when you play or open them, and Lapillos never stores the files. "Tell me more" and questions add none.

Each Section's `media`, in `sections`, the `written` event and an export, lists them, or is null when there are none.
Each has the same fields as its `asset`, the picture, and two more:

- `kind`: `Audio`, `Video` or `Document`. The picture's own `kind` is always `Image`.
- `mediaType`: the file's type as Wikimedia gives it, such as `audio/ogg`, `video/webm` or `application/pdf`.

`width` and `height` are 0 where there is none, as for sound. `pageUrl` is the file's page on Wikipedia, with who made
it and its licence. A public link shows them too, since Wikipedia's are anyone's to see. The content security policy
lets sound and film play from Wikimedia's hosts only.

In the web app, below the picture of a Concept's first text:

- **A player for each sound or film**, with the browser's own controls and `preload="none"`, so nothing loads until it
  is played, its file name, and a credit line as the picture has: Sound or Film, linking to `pageUrl`, then author and
  licence.
- **A document as a link** with its file name and "PDF", opening `url` in a new tab with `rel="noopener noreferrer"`,
  never in a frame.
- **"This browser can’t play it. Open it on Wikipedia"**, linking to `pageUrl`, in place of a player whose `error`
  event fires, as for Ogg in Safari.
- The card is the same on the public page and in a Replay. Earlier versions lists versions without their text, so it
  shows no pictures or players.

## Deleting a Concept

The owner of a journey can delete one Concept from it for good. Everything that grows from it goes too: its Related
Topics, explored or not, and theirs, with all their text, earlier versions, Cross-links, highlights and Visits. Nothing
else on the map changes, except that:

- a Section elsewhere that was made into a topic in the branch stays, no longer leading anywhere, and words highlighted
  elsewhere that led into the branch are no longer highlighted;
- a Cross-link with either end in the branch goes;
- anyone whose reading stopped in the branch picks up again at the Concept it grew from.

What the AI cost for the branch stays in Costs, under the journey but no longer under a topic. Search stops finding it.
The starting Concept can't be deleted, only the whole journey, and nothing can be deleted while any Concept in the
branch is being written. A Person the journey is shared with, even to add to, can't delete a Concept. A topic of the
same name can be explored again later, and is written afresh.

| Request | What it does |
| --- | --- |
| `DELETE /api/journeys/{id}/concepts/{conceptId}` | Deletes the Concept and its branch. Returns `deleted`, the ids of every Concept that went, the one asked for first, and `openId`, the Concept it grew from. `409` with `conceptIsRoot` for the starting Concept, `409` with `conceptBusy` while any of the branch is being written; owner only. |

In the web app:

- **Delete…, for the owner, beside Write afresh and Earlier versions** on an explored Concept, and as a small bin on an
  unexplored Related Topic's stone, which shows when pointed at, or always on a touch screen. Not on the starting
  Concept. It asks first, saying how many Concepts grew from it and how many of those are explored, counted from the
  map.
- **After deleting**, the `deleted` Concepts and their Cross-links leave the map, a Section or highlight that led into
  the branch leads nowhere, and `openId` opens.
- **On `conceptBusy`**, it says part of the branch is being written, and to try again once it's done.

## Chatting about a Concept

Chat, beside Tell me more and More topics, opens a panel on the right of the map: a conversation about the open Concept,
for asking about it, going deeper or wandering off. Nothing said there joins the Concept's text. Each Person has their own
Chat at each Concept, which nobody else sees, not even the journey's owner. Anyone signed in who can read the journey
may chat, including on a journey shared only to read; a public link can't.

- **What the model is given:** the Concept's text, the route to it, the journey's goal, the names and summaries of the
  Concept it grew from, those that grow from it and those it shares a Cross-link with, then the Chat so far, up to about
  24,000 characters with the oldest messages left out first, and the new message. All of it is fenced as material, never
  instructions.
- **Sources:** not yet. Replies cite nothing, and the panel says so. A "Draw on Sources" switch is to come (see
  [ideas](ideas.md#a-side-chat-about-a-concept)).
- **What is kept:** both messages, once the reply is whole. A reply that fails, or is stopped by the time limit, keeps
  nothing, and the message goes back in the box. A reply still being written when the reader moves on carries on, and
  is there when they come back.
- **What it costs:** each reply is a Model Call of the kind Chat, counted at the Concept, in the Person's own costs, and
  against the writing limit like a Question.
- **When it goes:** with its Concept or its journey, when its Person is removed, or when they clear it.

| Request | What it does |
| --- | --- |
| GET /api/journeys/{id}/concepts/{conceptId}/chat | The Person's own Chat there: drawOnSources and messages, oldest first, each with id, speaker (
eader or model), 	ext, t and, for a reply, model. Empty before anything is said. |
| POST .../chat with {message} | Says something, at most 2,000 characters, and streams the reply as NDJSON: 	ext chunks, then 
eplied with both messages as kept, then done, or rror. 409 while a reply is being written in this Chat, or before the Concept is explored. |
| DELETE .../chat | Clears the Person's own Chat there, for good. 409 while a reply is being written. |

In the web app:

- **The panel follows the open Concept**, showing its Chat. On a wide screen the map gives way, so that the open card
  stays in view beside it. On a phone it fills the screen, as the card does.
- **Enter sends, and Shift+Enter starts a new line.** Escape closes the panel and goes back to the text, as does its
  close button. Chat on the card closes it too.
- **Replies are markdown, without links or images**, as the card's text is.
- **Clear chat…** asks first, as it can't be undone.

## Default Sources

Each Person can make the Sources they usually tick their defaults, and the start page ticks those for them. A journey
copies its Sources when it starts, so changing the defaults never changes a journey. Defaults are each Person's own,
and only Sources they may use: a reader can't make a personal Source, such as Zotero, a default. A default the server
has since switched off is skipped.

| Request | What it does |
| --- | --- |
| `GET /api/sources` | Also gives `defaults`: the reader's default Sources among those offered, in order, or `null` when they have never chosen |
| `PUT /api/me/default-sources` | Takes `{ "sources": ["wikipedia", "websites"] }` and makes those the reader's defaults, in that order, keeping only Sources offered to them. An empty list means the model alone. Returns `defaults` as saved. `400` for a Source this build doesn't know, or more than 20 |
| `POST /api/journeys` | With no `sources`, `useWikipedia` or `useZotero` at all, the journey starts with the reader's defaults. `"sources": []` still means none |

In the web app:

- **The start page ticks `defaults`** when it isn't `null`, and otherwise what this browser last ticked.
- **"Make these my defaults"** below the tick-boxes, shown only when the ticks differ from `defaults`, and before any
  defaults only once something is ticked. It saves the ticked Sources in their order, then reads "Saved as your
  defaults" until the ticks change again.
- **The web app still sends `sources`** when it starts a journey, so what is ticked is what the journey gets.

## A journey's goal

A journey can have a goal: one line on what its owner wants it to help them understand, such as "Understand the overall
architecture patterns, infrastructure technologies and code relationships of the repo". The AI keeps it in mind as the
journey grows: each Section gives most room to what helps toward it, Related Topics lead toward it, and the trusted
websites search prefers pages that help with it. Without a goal, a journey explores organically, as before, and that is
the default. See [ADR 0011](adr/0011-a-journey-goal-steers-the-prompts.md).

Only the owner sets the goal, when starting or later, or clears it. Changing it shapes only what is written from then
on. People it is shared with, and the public link, see it but can't change it. It goes with an export and comes back
on import.

| Request | What it does |
| --- | --- |
| `POST /api/journeys` | Also takes `goal`, one line of at most 300 characters with no web address. Empty or left out for an organic journey. `400` with `goalInvalid` otherwise |
| `PUT /api/journeys/{id}/goal` | `{"goal": "..."}` sets the goal, `{"goal": ""}` or `null` clears it. `204`; `400` with `goalInvalid`; owner only |

A journey, opened, in the library or on its public link, has `goal`, empty for an organic journey.

In the web app:

- **Start page:** below what to explore, "Give it a goal (optional)" opens one line: "What do you want this journey to
  help you understand?" Left empty, or closed again with No goal, the journey explores organically. Near the end it
  says how many of the 300 characters are left, and it shows the server's message on `goalInvalid`.
- **Map, under the masthead:** "Goal: ..." in a quiet line, at most two lines long, for everyone who can open the
  journey and on its public link. Nothing for an organic journey. A phone leaves it out, having no room beside the Menu.
- **Menu, on the map, owner only:** Set goal, or Change goal when it has one, opening the same line with Save and, when
  there is a goal, Clear goal, with "This shapes what is written from now on." under it.
- **Library card:** "Goal: ..." in small text under the summary.
- **Public link panel:** "The journey’s goal shows there too." when it has one.

## Trusted websites and MCP servers

A server can offer two more Sources on the start page: **Trusted websites**, pages from a short list of websites its
admin trusts, and **Trusted MCP servers**, documents from MCP servers its admin trusts. Each is one tick-box for its
whole list. See [Sources](sources.md#trusted-websites).

In `GET /api/sources`, each has `includes`: the sites it searches, or the names of its servers. Every other Source has
none. A passage from either has the page's or document's address as its `link`, or none, and its `byline` is the site,
or the server's name.

In the web app:

- **Under each tick-box, what it includes**, from `includes`: "britannica.com, usgs.gov and 7 more", where "7 more"
  shows the whole list.
- **Under Trusted websites, "Text starts a few seconds later."**, as the text waits for a web search and then the pages.
- **Each passage's byline** in Sources below the text, before the address unless the address already says it, as a
  website's does, and after the title where there is no address, as for an MCP server's document. A citation's look
  shows it after the title, as Zotero's authors are shown.

## Plex

A server can offer **Your Plex library** on the start page, once its admin has set the Plex server's address and token.
It is a personal Source: with sign-in on, only admins see it unless the server lets everyone use it. A journey can be
written from it, as "Film noir" cites the films in the library, or start from a library, a film, a show, an artist or
an album in it. See [Sources](sources.md#plex).

A Plex passage has `presentation` `Record`, a `byline` such as "1974, Roman Polanski" or "Simon & Garfunkel, 1968", and
a `link` to the item in Plex Web, on `app.plex.tv`. Its text is lines such as `Genres: Crime, Drama`.

| Request | What it gives |
| --- | --- |
| `GET /api/sources/plex/items`, `?parent=section/{key}`, `?parent=item/{key}` | The libraries, a library's items by title, or an item's albums, seasons, episodes or tracks, as for a repository |
| `GET /api/sources/plex/libraries` | How the libraries were read: `status`, `readAt`, `problem`, and each library's `name`, `kind`, `items` and `capped` |
| `POST /api/sources/plex/update` | Reads the libraries again. Admins only. `409` `running`, `429` `tooSoon` |

In the web app:

- **Under the tick-box, "Titles and summaries only, never what you watched."**, as the Plex library is the reader's
  own and they may wonder.
- **The note under a Concept's Sources**, as for Zotero: "Quoted from your Plex library for your own reading."
- **A Plex passage as a Record:** its heading and byline, then each `Label: value` line as a small table, with the
  Summary line as ordinary text below it.
- **"Open in Plex"**, a fixed label on each Plex passage and item with a link, opening it in a new tab. Never the link
  itself as the label.
- **Starting from Plex:** the libraries, then a library's items by title with their detail, such as "1974, Crime,
  Drama", then an artist's albums or a show's seasons, each with Explore to start a journey tied to it, as for a
  repository's files. A library with `capped` says "Only the first 20,000 items were read."
- **Admin, in Sources or settings:** "Plex: read 3 libraries, 4,210 items, 2 hours ago" from `/libraries`, or its
  `problem` when `Failed`, and **Read again**, which shows "Reading…" until `status` is `Ready`, and the server's
  message on `409` or `429`.

## Sharing journeys

With sign-in on, the owner of a journey can share it from Share… in its Menu: with everyone to read, or with everyone
to read and add to. Everyone means every Person who can sign in, including those invited later. Sharing can be widened
but never narrowed or undone, so Lapillos asks before each step. Under All journeys, Mine lists your own and Shared
with me those others shared, with whose each is; search looks in both. On another Person's journey the Menu has no
Share or Delete, and the masthead says whose it is. Shared to read, a journey can be read, its Versions and Replay
seen and it can be exported, but nothing in it can be explored, asked or written again. Shared to add to, it works as
your own, at your own cost. Each Person keeps their own place and Visits in it.

Share… also has a public link: an address anyone can read the journey at, without signing in, to send to someone who
has no sign-in. It shows the map and each Concept's text, with nothing that writes and nothing of who read it. Text
cited from your own Sources, such as Zotero, is left out, though the AI's own words may still say what it said. Turn
off… stops the address working for good; turned on again, the link has a new address.

### Locking a journey for editing

Anyone who may add to a shared journey can lock it while they work on it. Then only they can explore, ask, write
afresh or restore in it, and everyone else who may add to it, its owner too, can read it, see who locked it, and pick up
where they were, until it is unlocked. Whoever locked it unlocks it, and the owner can unlock anyone's lock. A lock runs
out by itself 12 hours after it was taken or after its holder last changed something, and goes when an admin removes
its holder. See [ADR 0012](adr/0012-locking-a-journey-for-editing.md).

| Request | What it does |
| --- | --- |
| `PUT /api/journeys/{id}/lock` | Locks it, or renews your own lock. `200` with `{ by: { id, name }, since, until }`; `423` with `locked` when someone else holds it; `403` with `readOnly` on a journey shared to read |
| `DELETE /api/journeys/{id}/lock` | Unlocks it. `204`, also when it isn't locked; `423` with `locked` when someone else holds it and you aren't the owner |

A journey, opened, has `lock`, the same `{ by, since, until }`, or null. While someone else holds it, every request that
changes the journey is `423` with `locked` and a `message` that names them.

In the web app, still to build:

- **Menu, on the map:** "Lock for editing" for anyone whose `access` is `owner` or `edit` while there is no `lock`, with
  "Only you can change it until you unlock it. It unlocks by itself after 12 hours without a change." Best offered only
  once the journey is shared to edit, where it means something. "Unlock" for the lock's holder, and for the owner while
  someone else holds it, which then asks first: "Bea is working on this journey. Unlock it anyway?"
- **Masthead:** a padlock and "Locked by Bea until 9:40 PM" while someone else holds the lock, or "Locked by you" with
  Unlock beside it while the reader does. The time in the reader's own clock.
- **While someone else holds it:** the controls that change the journey (Explore, Tell me more, more topics, Question,
  own topic, highlight, write afresh, restore, delete a Concept, Set goal) are off, as for a journey shared to read,
  with the padlock line saying why. Reading, Versions, Replay and export stay.
- **`423 locked` anywhere:** show the server's `message`, then load the journey again, as the lock may have been taken
  since the page last looked.
- **Refresh:** load the journey again when the page comes back into view, so a lock taken or let go elsewhere shows.
A journey exported from one Lapillos can be imported into another, or into the same one. Import journey, under All
journeys, takes the file and opens it as a new journey of its own. Nothing in it is written again, and the model is not
asked. A file that isn't a journey, that is damaged, or that a newer version of Lapillos exported is refused, and the
app says why. A file can be at most 20 MB. The importing server makes its own addresses, ignores the ids in the file,
and keeps only Wikimedia's images, sound, film and documents. A journey that used Zotero keeps its citations, but goes on without Zotero where the
server has no library.

Stones that a reader thought of, not the AI, carry that reader's name: the name of the Person who signed in, at most
100 characters, as in [Sign-in and sharing](sign-in-and-sharing.md). With no sign-in, it is the name in `Reader:Name`
(in Docker, `Reader__Name`) until a name is given in the app. Without a name, the stone keeps none. A stone shows
"Yours" when its name is the reader's own, or has none, and shows the other reader's name otherwise. The name goes into
the export and comes back on import. In a shared journey, a stone made by a Person is Yours when you made it, and
otherwise carries their name.

## People and signing in

With sign-in on (`SignIn:Mode` of `Access` or `Links`, as in [Sign-in and sharing](sign-in-and-sharing.md)), the app
first asks the server who is signed in. Someone signed out is told to ask an admin for a link; someone Cloudflare Access
let in, but who has no invite, is told which address that is. A setup, invite or sign-in link opens a page that says
what the link is, and nothing happens until its button is pressed.

Under the Menu, You changes the name others see and, with the app's own links, lists the browsers you are signed in on,
to sign out of one or all the others. Sign out is beside it. Admins also have People: they make invite links, as a
reader or an admin, with a note, an address and how many days they work; give an open invite a new link, which stops
the old one, or revoke it; change someone's role, name or address; copy someone a sign-in link for 24 hours; sign them
out everywhere; or remove them. Each Person's row says what their requests have cost this month. A link is shown only once, when made. The only admin can't become a reader or be
removed: Lapillos needs one. Readers don't see AI models or the choice of model, and Costs shows them only their own. With no sign-in, there is only
the owner, so there is no People.

With the app's own links, at an `https://` address or `localhost`, a passkey signs you in again without a link: the
device's fingerprint, face or PIN does it. Just after signing in by a link, Lapillos offers to add one, and You in the
Menu lists your passkeys, with when each was added and last used and whether it is synced to your other devices, to
add, rename or remove them. A passkey can be added only within 10 minutes of signing in. The sign-in page then has
"Sign in with a passkey". People shows how many passkeys each Person has, and an admin can remove them all, for a lost
device.
