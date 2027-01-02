# Using the app

See [CONTEXT.md](../CONTEXT.md) for what the words used here mean.

## Inline Diagrams

When a Section finishes, Lapillos can display a Mermaid flowchart, sequence diagram or timeline in place of
a fenced code block. Choose **Expand diagram** to see it in a scrollable window. Close it with Escape or
**Close**. **Diagram source** shows the original text. The text travels with the Section through earlier
Versions and journey files. This preview neither creates an Asset nor calls the model. The server keeps the latest 100
drawings in memory, so that opening a page again draws nothing anew.

You can ask for one: a Question such as "show this as a diagram" adds a Section with it, and a
[Chat](#chatting-about-a-concept) draws one without adding anything to the topic until you save it. The writer is told
which Diagrams Lapillos draws, and otherwise adds one only where order or flow is much clearer seen than read.

Public links show the source. So do unfinished blocks, unsupported syntax and Diagrams the server cannot
draw within its limits. See [Writing Diagrams](mcp-server.md#writing-diagrams) for examples and limits.

## The example journey

**Try the example journey**, on the start page and in an empty library, opens a journey about Lapillos itself. It explains what the
app does, with screenshots among its [Assets](#assets), and comes up to date with each release. Each time makes a new copy,
the reader's own, to explore, add to or delete as any other. Opening it asks the AI nothing.

Its explored Concepts were written from this documentation by an agent, and say so. Its unexplored ones go further, into what the
features are for and how to extend the app. Exploring one costs what exploring any Concept does. It is written from pages of
this documentation on GitHub, and cites them. A Related Topic that the AI suggests from there has no such pages, so what it says of Lapillos
is the AI's guess.

A copy stays as it was when a newer release changes the example: open it again for the new one.
[Development](development.md#the-example-journey) says how it is written.

| Request | What it does |
| --- | --- |
| `POST /api/journeys/example` | Makes a copy of it the Person's own journey. Answers as an import does |

## Starting from a picture

On the start page, the picture button beside Explore starts a journey from a picture: choose one, paste it into the
field, or drop it on the page. Ask about it, such as "What flower is this?", or leave the field empty, and Explore. The
AI names the Concept the picture shows, or the one that answers your question, and the journey starts there, as if
you had typed that name. Naming it is one more paid call, counted with the starting Concept's cost and against the
[writing limit](costs-and-limits.md).

The browser makes the picture smaller before sending it, with no side over 1,536 pixels, and leaves its metadata
behind, such as where a photo was taken. It goes to the AI provider. Select **Keep this picture with the journey**
to save that copy as an Asset on the starting Concept. This is off by default in both modes.
Previewing a plan saves no picture. The first available image associated with the starting Concept appears
above its text. Select it to open Assets, where you can link it to other Concepts.
A picture the
browser can't read, such as an iPhone's HEIC in some browsers, is refused: save it as a JPEG or PNG first.

## Getting around

- Click a Related Topic to explore it. Ctrl-click explores it while you keep reading. On a touch screen, and in the
  list below the text on a small one, "For later" does that.
- Ask a question below the text, and the answer joins it under your question. "Explore this as its own topic", below
  an answer or anything else you added, opens a Concept about it, and leads back to that one from then on.
- Select words in the text to explore them as a Concept of their own. Ctrl-click explores them while you keep reading.
  The words stay marked and lead to that Concept. Stones that were your idea, not the AI's, say "Yours".
- Select the name of a place in the text and choose **Save place**, a pin on a touch screen, to keep it with the Concept
  as a [place](#map-assets).
- Wheel over the text scrolls it. Wheel over the ground zooms, and dragging pans.
- Return to a journey in the same browser and it opens as you left it. If you closed the text, the map
  centers on the last Concept you pointed to. Otherwise you resume reading.
- Arrow keys point, Enter opens, Esc steps back to the text and then to the whole map.
- Backspace returns to the previous Concept, F shows the whole map, C toggles Cross-links, A toggles Age: how long ago
  you explored each Concept, in place of its summary.
- **Compact**, beside Age, stacks each long run of Concepts downward, where four or more follow one another with nothing
  else explored between them, so that the whole map fits at a larger size. It shows only on a map with such a run, and
  this browser remembers it for every journey. Nothing about the journey changes.
- Large maps open one complete level at a time up to about 32 stones. The first branches and the path to your place
  stay open even if that shows more. At 1,240 pixels of available map width or less, open **Map options** for the
  rest of the toolbar.
- **−** on the edge of a stone hides the branch that grew from it, as B does for the stone pointed to. The stone then says
  how many Concepts it hides, such as **+12**, which shows them again. Related Topics not explored yet aren't counted.
  Following a Cross-link or a name in a Chat to a hidden Concept shows its branch, and a Cross-link to one is drawn to the
  stone it is behind. This lasts while the map is open, and changes nothing about the journey.
- The toolbar runs along the bottom of the window, on the map and on the Timeline. Zoom or move well away from the open
  text, and it has **Return to the text**.
- ? lists every key, as does Keyboard shortcuts in the Menu. Keys typed in a field, or while a window such as Share is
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
  a look at what the sentence draws on. **Sources**, beside Read, lists every article, reference and passage cited. See
  [Sources](sources.md).
- Chat, beside Tell me more and More topics, opens a conversation about the open Concept on the right of the map,
  which only you see. See [Chatting about a Concept](#chatting-about-a-concept).
- On a phone the open Concept fills the screen, with its Related Topics listed below the text. Map shows the stones
  around it. The button at the end of the toolbar opens the rest of it: Timeline, Replay, Chat, Build a bridge,
  Cross-links, Age and Compact. It closes with each choice, shows the map if the choice changes it, and has a
  dot while Age or Compact is on.
- **Map | Timeline**, first in the toolbar, shows a journey with dates by when it all happened. T does too. On a phone,
  **Timeline** is behind the button at the end of the toolbar. See [The Timeline](#the-timeline).
- **My agent**, in the toolbar if the server accepts asks, leaves Explore, Questions, Bridges, Find dates and what else you ask of
  a topic to [your own agent](explore-with-your-own-agent.md). This browser remembers it for every journey. Another browser
  or device has its own choice, and starts with it off. It also decides who [finds dates](#finding-dates).

### A Concept's card

An explored Concept's card has up to four tabs. **Read** is its text, then its Related Topics and Cross-links.
**Sources** is what it cites and the pages added to it, and isn't there in a journey without
Sources. **Assets** is what it keeps. **Events** lists its dates, and is there only when it has some. The arrow keys go between the tabs, and Escape goes back to Read before it goes back to the map. Asking a question or for more goes to Read, where the answer is
written. What can be done with one Section is in the row below it, and what can be done with the whole Concept is in the
card's menu (**…**). **Full height** makes the card reach from the top of the window to the toolbar, and the browser
remembers it. Tooltips show on hover and on keyboard focus, and Escape puts one away.

### The Timeline

A journey seen by when things happened, for one whose Concepts have dated Events. A public link shows it too.

It appears with the first Event. [Find dates](#finding-dates) looks for them, and a
[planned journey](#write-an-approved-plan) can get them as it is written.

![The Timeline of the Magna Carta journey, from 1100 to 1297, beside the list of its Events by Era](screenshots/timeline.webp)

- **The ribbon** is time, winding down the page. Arrows show which way it runs, as every other row runs from right to left.
  Each Era has a colour.
- **A bar** is something that lasted, and **a dot** a day. **A dashed bar or dot** fell somewhere within that time,
  such as in a year or a decade, or is disputed. **A soft edge** is only about there. **An open dot** lasted, but too
  briefly to draw at this scale.
- **Fit** shows all of it, and **+** and **−** stretch and squeeze time. Not every Event has room for a label: stretching
  time gives more of them one, and pointing at any mark names it.
- **The list** has every Event by Era, beside the ribbon, or under it on a phone. A date marked **claim** has
  no supporting quote in a Passage the Concept currently cites. Choose an Event in either view and the other shows it.
  The list then shows the quote or explains why the date is its writer's claim. It also marks the other Events of
  the same Concept.
- **Read on the map** goes to the Event's Concept on the map and opens it. An Unexplored one has **Show on the map**, which
  points to it and opens nothing, as opening it would write it. **Close up** stretches time until a very short Event has
  some length.
- **On a phone** the list is under the ribbon. **The list button**, at the toolbar's end, hides the list so that
  the ribbon has the rest of the screen, and brings it back, as does choosing an Event on a Concept's card. Pressing an Event on the ribbon still names it, and the list
  comes back at the Event you chose.
- **Events**, a tab on an open Concept's card, lists its Events in the order of time. Choose one to open the Timeline at
  it. Esc or T then goes back to the card as you left it, or to the Concept of another Event you chose meanwhile. A
  Concept without dates has no such tab.
- **Edit** corrects an Event by hand: what happened, when, and the words that say so. The app says how it reads the date as you type it, in the forms [Dating a
  journey](mcp-server.md#dating-a-journey) lists. New words must be in a Passage its Concept cites. Agents leave what
  you corrected as it is. **Remove** takes an Event away for good, though an agent that dates its Concept again may
  give it again. In a journey shared to edit, the owner may change every Event, and anyone else those their own agent
  gave.
- **Show on the map**, under an Era's name in the list, rings every Concept with an Event during that Era in the Era's
  colour, even one that was under way as it began, and dims the rest. An Event in a year that two Eras share is only the
  later one's. A bar names the Era and leads to the one before or after it. The Era stays as you open and close
  Concepts, until you close it, press Esc, go to an Event's Concept from the Timeline or build a bridge. What is folded
  away stays so: the stone in front of a Concept is ringed for it, and the bar says how many there are.
- In the list, the up and down arrows choose the Event before or after, and Home and End the first or last. Esc or T goes
  back to the map, which is as you left it, or at the chosen Event's Concept.
- **Concepts without dates**, at the end of the list, leads to each explored Concept that has none.

#### Finding dates

**Find dates**, in the map toolbar or its options and on the Timeline, looks through the whole journey. "(4 new)" on it says
how many topics have something to read: those explored since the last time, those with new text, and those that
couldn't be read then. **My agent** decides who answers:

| The server and you | Pressing **Find dates** |
| --- | --- |
| Agents can't be asked | The in-app model, after you have seen the cost |
| They can, and **My agent** is ticked | [Your agent](explore-with-your-own-agent.md#finding-dates), at once |
| They can, and **My agent** isn't ticked | The in-app model, after you have seen the cost |
| You can edit the journey, and somebody else owns it | Your agent, with **My agent** ticked. Otherwise the button is off, or isn't there if agents can't be asked |

With the in-app model:

- **The cost comes first**, such as "32 topics to read, then the Eras, about $0.17". Nothing is spent until you press
  **Find dates** there, and **Cancel** spends nothing. It is an estimate, from the length of the text and the model's prices.
- **It reads only what it hasn't read before,** and can only add Events to a topic that has some. With nothing new it says
  "Dates are up to date" and spends nothing.
- **Eras** are added at the end, if there are enough Events, and looked at again when Events were added or corrected
  since. Those your agent made, or that came with a file, stay unless you tick **Also revise the 5 Eras your agent made**.
  They are the in-app model's then. The box starts unticked with each new press.
- **Progress** shows on the map and the Timeline, which fills as it goes. **Pause** stops after the step underway, as does leaving the
  page. **Go on**, **Find dates** or **Go on finding dates** on the start page goes on from there, in any browser. The cost shows
  again if there is more to read than you agreed to, or if the page was loaded again since. A topic explored while it
  runs is read in the same go. **Stop here** gives the rest up and keeps what was found.
- **Pause at USD**, chosen for a plan, holds here too, also once the plan has ended. Where it pauses for that, you can
  change it there and go on.
- **Topics that couldn't be read** are named at the end, and the next press tries them again.
- **While a plan is still being written** there is a choice: **Go on with the plan**, which then looks for dates once all of it is written,
  or **Date what is written** now.
- It waits while an agent, yours or another reader's, has an open Ask for the journey's dates.

Your agent's progress shows in the same places. **Cancel** keeps the dates already added. Ask again to continue.

Dates stay in the calendar their Source uses, and years before the common era read as 44 BCE.

## Installing it on a phone
Lapillos can go on a phone's home screen, with its own icon, and open without the browser's bars:

- **iPhone or iPad:** open it in Safari, choose Share, then **Add to Home Screen**. If it offers Open as Web App, leave
  that on.
- **Android:** open it in Chrome, choose the three dots, then **Add to Home screen** or **Install app**. This needs an
  `https://` address.

It is the same app, and needs the server as the browser does: nothing works offline. A public link's page added this way
keeps its own address, and opens that journey.

**Signing in on an iPhone.** The installed app keeps its storage apart from Safari, so it may ask you to sign in again. A
link tapped in an email opens in the browser, and signs in only there. With the app's own sign-in links, do one of these
in the installed app:

- **A passkey.** Choose Sign in with a passkey. One made in Safari works here too when the phone keeps it in its own
  Passwords or another password manager.
- **A link.** Ask for one in the installed app. In the email, touch and hold the link and choose Copy Link: don't open it.
  Then paste it under **Paste a link**, and choose Use this link. An invite works in the same way.

With Cloudflare Access, its own sign-in page comes first. This hasn't been tried in an installed iPhone app yet: if it
doesn't work there, use Safari. If the icon is only a letter or a picture of the page, let `icons/*` and `manifest.webmanifest`
through Access, and nothing more, with a Bypass application made as in
[Public links with Access](deploying.md#public-links-with-access).

## The library

- The mark and the name, at the top left of every page, open the library, All journeys: every journey, by subject
  and by when you last added to it. The AI picks the subject from the starting Concept. The order "Longest untouched first" brings back what you may have forgotten.
- Each journey shows its goal, its subject, how many Concepts it has, when you last added to it, who else can read or
  add to it, and which journey it was started from or led to. Another Person's journey says whose it is. A journey you
  can't open is never named.
- Cards and List, beside Order, choose how journeys are shown, and this browser remembers it. The list has a row for
  each journey, and its Name, Concepts and Last added to headings sort it. On a narrow screen each row folds up and
  leaves out the goal.
- To find something you read, search in the library. Each result is a Concept, and opens its journey there. Search
  matches whole words and the start of the last word typed, with English word endings.
- Search also finds a Concept by its other names: up to five that the AI gives as it writes the Concept, such as a
  synonym, an older name or an abbreviation, so "magma" can find Lava. A result found that way says which other name
  matched. A Concept explored before other names were kept gets them the next time more Related Topics are asked for it.
- Import journey, in the library, opens a journey file as a new journey. See [Sharing journeys](#sharing-journeys).

### Archiving a journey

![The library's Archived journeys: Sourdough, with Bring back](screenshots/archived.webp)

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

- **Journey menu, on the map:** Archive journey for the owner, or Bring back when it is archived. It doesn't ask first.
- **Library:** Archived (n), beside Mine and Shared with me, shown while n is above 0, lists the archived journeys, and
  the address keeps it (`/journeys?archived=true`). Each has Bring back. It sits with Mine and Shared, rather than with
  the Subjects, so that a phone, which shows Subjects as a list to choose from, has it too.
- **Map of an archived journey:** "Archived. Bring back" under the masthead, for the owner.
- **Search results:** "also called Magma" beside the name when `alsoCalled` is set, and a small Archived mark.
- **An explored Concept's card:** "Also called …" under its name. A Concept just explored shows them once the journey
  is opened again, as the `connected` event doesn't carry the explored Concept itself.

## Menu

Menu, at the top right of every page, starts a new journey and leads to the app's own pages. Each has an address, so it
can be bookmarked or opened in a new tab:

| Page            | Address     | For                                                                             |
| --------------- | ----------- | ------------------------------------------------------------------------------- |
| You             | `/you`      | Everyone: name, Diagrams, browsers signed in on, passkeys and agent tokens      |
| Overview        | `/overview` | Everyone. See [A Person's overview](#a-persons-overview)                        |
| Costs           | `/costs`    | Everyone. See [Costs and limits](costs-and-limits.md#knowing-what-it-costs)     |
| People          | `/people`   | Admins, with sign-in on. See [People and signing in](#people-and-signing-in)    |
| AI models       | `/models`   | Admins. See [AI providers](ai-providers.md)                                     |
| Database backup | `/backup`   | Admins. See [Copies of the database](backups.md#putting-one-back-from-the-app)  |

With sign-in off, the owner is an admin. On a wide window the same pages are listed at the side of each. Opened from a
map, a page has "Back to" that journey above its title. The Menu also has Keyboard shortcuts on the map, Sign out with
the app's own sign-in links, and the release the app was built from, such as `v2026.12.25: what's new`, which opens that
release's notes on GitHub.

On the map, **Journey**, beside Menu, holds what acts on the whole journey:

- **Journey overview** and **Costs of this journey**. See [Costs and limits](costs-and-limits.md#knowing-what-it-costs).
- **Assets (n)**, while the journey has any, opens them all in the open Concept's card.
- **Share…**, for the owner, shares it with everyone, turns its public link on or off, and puts it on the Public list. See
  [Sharing journeys](#sharing-journeys).
- **Rename…** lets the owner rename the Start and the journey together. Choose a name that no other Concept on the map uses, up to 200 characters with no web address. Links stay the same. Existing text may still use the old name.
- **Set goal…**, or Change goal…, for the owner. See [A journey's goal](#a-journeys-goal).
- **Archive journey**, or Bring back, for the owner. See [Archiving a journey](#archiving-a-journey).
- **Export journey**, for the owner, downloads the open journey as one JSON file, `lapillos-<name>-<date>.json`: every Concept with all
  its text, the passages each Section cites, and the Cross-links. Related Topics not yet explored are in it too,
  without text. It is meant to be kept, read and shared.
- **Delete journey…** deletes the open journey and everything in it for good, after asking, for the owner.

## A journey overview

The server works out an overview of one journey, for a page about it that can open from the Library without loading the
map: how the journey was set up, what it has become and how the reader has gone through it. It asks the AI nothing.

- **How it began**, kept with each journey from data version 28: from the home screen, with a name typed, a picture or
  a Source's item; from a Chat or a topic, with the link back, and whether it knew where it came from; by an agent,
  with its token's name; or by Import, with when it was imported and when the file was exported. A file doesn't say who
  exported it. Journeys made before version 28 read as started from the home screen with a name typed.
- **Reading is the reader's own.** Visits, Highlights, Questions and Chats count only the reader asking, so each reader
  sees their own reading. A Highlight keeps who made it from version 28; one that came in a journey file belongs to
  nobody, and counts for no one.
- **Costs are the owner's.** Others get `null`.
- **A public link gets no overview.**

| Route | What it does |
| --- | --- |
| `GET /api/journeys/{id}/overview?timeZone=` | The overview. `timeZone`, an IANA name such as `Europe/Paris` and UTC when left out, sets which day each Visit and cost falls on, as `yyyy-MM-dd`. Reading the journey is enough. 400 `timeZoneInvalid`, 404 when the journey isn't there or the reader may not read it |

It answers:

- `setup`: `goal`, `sources` in order, `startedAt`, `models` (each with `provider`, `model`, and the `topics` and
  `sections` it wrote, most first), `writers` (`app`, `people` with `id`, `name` and `topics`, and `agents` with
  `name`, `topics` and `sections`), and `began`: `way` (`home`, `chat`, `topic`, `agent` or `import`), `from` for a
  home start (`name`, `picture` or `item`), `item` (`sourceId`, `key`, `name`), `link` for a Chat or topic start,
  `agent`, `importedAt`, `exportedAt` and `knowsWhereItCameFrom`. `listed` is true while the journey is on the
  [Public list](sign-in-and-sharing.md#the-public-list).
- `facts`: `lastReadAt`, `daysReadOn`, `explored`, `onMap`, `deepest` (`topic` and `depth`), `mostRelated` (`topic` and
  `count`), `crossLinks`, `bridges`, `journeysStarted`, `words` (of the current text, without citations), `passages`,
  `highlights`, `questions`, `chats`, `mostRead` (`topic` and `count` of Visits) and `readLongestAgo` (`topic` and
  `at`). A topic is `{id, name}`. One that doesn't apply is `null`.
- `shape`: each Concept's `id`, `name`, `parent`, `depth`, `origin`, the order it was `explored` in and `exploredAt`, whether it
  was `read`, and its `visits`, `highlights` and `questions` for the reader, for drawing the tree and where attention
  went; and the `crossLinks` and `bridges` as `{from, to}` pairs.
- `readDays`: each day read on, with its `visits`.
- `writtenFrom`: the passages each Source gave in `sources`, the Sections written by the model alone in `modelAlone`,
  and all `sections`.
- `costs`: for the owner, the `total`, by kind in `kinds` as on the Costs page, and by day in `days`.

In the web app it is a page of its own, `/journeys/{id}/overview`. **Journey overview** in the Journey menu on the map
opens it, and so does the ⓘ beside Delete on a journey's row in the Library, without opening the map. **Open journey**
leads from it to the map, and a topic's name to that topic. It shows:

- **How it began**, as a line under the name, linking back to where it was started from.
- **What it has become**: how many topics are explored, words, passages, Cross-links and Bridges, and your days read,
  Highlights, questions and Chats, each left out at zero. Then sentences: the deepest branch, the topic that leads to the
  most, when you last read it, and the topics you opened most and longest ago.
- **Pictures**, each only when it says something. Each enlarges, with more in it, and all but the Sources' can also be
  shown as a table:
  - **Its shape**: the tree drawn the same size for every journey, with the Start in the middle and each step out a
    ring further. Topics you've read are filled, explored ones grey, the rest outlined, with Cross-links dashed and
    Bridges solid. Enlarged, the topics are named where there is room, the first explored first.
  - **Where your attention went**: the same tree, with topics larger the more you visited, highlighted and asked
    about them. Shown once a topic has some attention. Enlarged, those with the most are named.
  - **When you read it**: a strip of weeks, a square a day, the last 26 weeks at most, or 52 enlarged. Shown from the
    second day read.
  - **What it was written from**: one bar split by Source, labelled with each Source's passages, and how many
    Sections cite nothing. Enlarged, a bar and a share for each Source. With one Source there is nothing to enlarge.
  - **What it has cost**, for the owner: the total ("Not priced" when no call had a price), how it grew, and the
    most expensive kinds of request. Enlarged, from the second day with a cost, it has dates, amounts and every kind.
- **How it was set up**: the goal, the Sources, the models with how many topics each wrote, and who added topics.

## A Person's overview

Open **Overview** in the Library header or the Menu. It includes archived journeys, even when the Library
is filtered. The monthly charts use your local calendar. The billing total for this month uses UTC.
The five most expensive journeys are ranked by everyone's requests, with your share alongside.
The busiest month counts starts and imports, and the biggest journey has the most explored topics.

The server works out an overview of a Person's own journeys, all of them together, for a page that answers "Which
journey is my most expensive?", "When did I start journeys this past year?" and "What do I explore most?" It asks the
AI nothing, keeps nothing and needs no data version: it is counted from what each journey, Visit and Model Call already
holds, as [ADR 0022](adr/0022-a-persons-overview-worked-out-from-what-is-kept.md) settles. The server sends a row for each
journey and a few series, and the web app ranks, groups and draws them.

- **Only the Person's own.** Nobody sees another Person's overview, admins included.
- **A journey's whole cost is its owner's to see**, as on the journey's Costs: `cost` counts every Person's requests in
  it, editors' included, and `yourCost` the owner's own.
- **On others' journeys, only what the Person did.** `shared` lists another Person's journey only while the Person may
  still read it, and only once they have read or asked for anything in it, with their own reading and costs there and
  never the journey's total. What they spent in a journey since deleted, or one they may no longer read, counts in
  `spending.deletedJourneys`, without its name.
- **A request counts for the Person who asked**, as on the Costs page, so `spending.total` is `total` of
  `GET /api/me/costs`, and every request of theirs is in exactly one of `journeys[].yourCost`, `shared[].yourCost`,
  `spending.deletedJourneys` and `spending.noJourney`.
- **Totals are for all time; the series for the past year**: 12 months of spending, this one last, and the days read
  on in the past 365.

| Route | What it does |
| --- | --- |
| `GET /api/me/overview?timeZone=` | The signed-in Person's overview. `timeZone`, an IANA name such as `America/New_York` and UTC when left out, sets which day each Visit falls on, as `yyyy-MM-dd`, and which month each request, as `yyyy-MM`. 400 `timeZoneInvalid`. With no sign-in, the one owner's |

It answers:

- `timeZone`, as asked for, or `UTC`.
- `journeys`: the Person's own, archived included, newest first, each with `id`, `name` (its Start's), `subject`
  (`null` for none yet), `startedAt`, `began` (`home`, `chat`, `topic`, `agent` or `import`), `sources` in order,
  `archivedAt`, `sharing` (`private`, `read` or `edit`), `explored` and `onMap` topics, `lastReadAt` (the Person's own
  Visits, `null` when never), `cost` (everyone's requests in it), `yourCost` (the Person's own) and `listed`, true while
  it is on the [Public list](sign-in-and-sharing.md#the-public-list).
- `shared`: others' journeys, most lately read first, each with `id`, `name`, `owner` (`{id, name}`), `lastReadAt`
  (`null` when the Person only asked), `yourCost` and `listed`.
- `spending`, the Person's own requests everywhere: `total`; `thisMonth` (since the 1st, in UTC, as on the Costs page);
  `months`, the past 12 in the time zone, oldest first, each `{month, cost}`, months with nothing included; `kinds` and
  `models` as on the Costs pages; `deletedJourneys`, requests in journeys since deleted or that the Person may no
  longer read; and `noJourney`, Retries, checks of a provider out of credit, and Pictures named before a journey began
  (a Picture's naming stays here once its journey is deleted).
- `readDays`: each day of the past 365 read on, in any journey the Person may still read, oldest first, with its
  `visits`. Days with none are left out.
- `totals`: `journeys` and `archived` of their own, `explored` topics across their own, `sharedWithYou` (as many as
  `shared`) and `daysReadOn`, ever.

Each cost is `{cost, inputTokens, outputTokens, calls, unpriced}`, as in [Costs and limits](costs-and-limits.md). The
web app shows it at `/overview`.

## Writing a Concept afresh

Below each explored Concept's text, the card says when it was written and by which models, such as "Written on
December 13, 2026 by OpenAI · gpt-6.2-sol." A text written a while ago, or by a model you'd rather not trust as much,
may be worth writing again.

A Concept explored a while ago, or with another model or other Sources, can be written again with what is known now.
**Write afresh**, in the menu of an explored Concept's card, rewrites it with the model chosen now and the Sources the journey
uses, Section by Section, keeping each heading and question as it was. Its topics and Cross-links stay as
they are, and its summary, the line under its name, is written again from the new text, but never from a part kept off
public links. The text stays on the card, dimmed, while the new one is written, and is replaced only once all of it is
written and saved; if anything fails, the text stays as it was. Each Section counts against the
[writing limit](costs-and-limits.md).

The text it had is kept as an earlier version. **Earlier versions**, below the text, lists every version with when
it was written and by which model, and **Bring back** makes one the text again, keeping the one shown now. The summary stays
as it is then. Highlights
stay with the version they were made in, and "Tell me more" and questions add to whichever version is current. An
export holds only the text as it is now.

With **My agent** on, [your own agent](explore-with-your-own-agent.md) writes it afresh instead, and the text stays readable
until the new one is there.

The web app uses these endpoints:

| Request | What it does |
| --- | --- |
| `POST /api/journeys/{id}/concepts/{conceptId}/refresh` | Writes the Concept afresh, streamed as one JSON event per line: `rewriting` (the Section's position) before each Section, `text` and `pictured` as when exploring, `rewritten` after each (its Sources, passages, picture and `media`), then `refreshed` (the new version, when, and the new `summary`, or `null` when it is as it was) and `done`, or `failed`, which leaves the text as it was. `409` when the Concept is unexplored or being written, `429` over the writing limit. |
| `GET /api/journeys/{id}/concepts/{conceptId}/versions` | Every version of its text, newest first: `version`, `current`, how many `sections`, when it was written, and its `writers` (model and provider). |
| `GET /api/journeys/{id}/concepts/{conceptId}/versions/{version}/sections` | That version's Sections, as `sections` gives the current ones. |
| `POST /api/journeys/{id}/concepts/{conceptId}/versions/{version}/restore` | Brings that version back, keeping the current one as another. Returns the versions. `409` while the Concept is being written. |

Exports are now version 19. Version 7 added each Section's provider, version 9 names every passage's Source by its
id, keeps each Source's own fields (its locator, link, byline and handle) in the same shape for all of them, and, until
version 48, could leave out text from the reader's own Sources, and version 10
gives a Concept tied to an item in a Source, such as a file in a repository, its `anchor`. Versions 11 to 17
changed only the database, for sign-in, sharing and archiving. Version 18 gives a Concept its `otherNames`, left out
when it has none, and version 19 gives a Section its `media`, also left out when it has none. Files of version 5 to 19
import.

## Checking citations

A small number after a sentence says which passage the sentence draws on, not that the passage says so. With the setting
`Citations:Check` set to `true` (`Citations__Check=true` in an environment variable), the server has that checked, and takes
out the numbers that fail. It is off by default, as it is [one more paid call](costs-and-limits.md#checking-citations) for
each Section that cites anything.

- **What is checked:** what the app writes at a Concept: its first text, Tell me more, answers to questions, from PDFs too,
  text written afresh, what ties merged topics together, and Write the bridge. A Chat's replies aren't, nor what an agent writes, nor anything written before it
  was turned on, imported or brought back.
- **How:** once the text is saved, the model that wrote it is asked for the exact words in each cited passage that support
  the sentence. The server checks that those words are in the passage. A citation with none goes, and the passage goes from
  the list of Sources if nothing else cites it. The words of the text stay as they are.
- **When:** in the background, usually within seconds of the text. You can read, ask and go on meanwhile. An open map shows
  the text without the number the next time it looks for changes, every 8 seconds. A citation's note that is open closes if
  its number has gone, and otherwise stays. If the picture goes too, it folds away. The numbers of later Sections may
  go down, as they count on through the Concept.
- **When it can't be done**, because the provider fails, a daily cap is reached or the server restarts, the text keeps every
  citation it was written with.

A model judges, so a citation that stays is still only cited, not verified: open it to see for yourself. A right one can go
too, when the model misses the support. The server's log gives, for each Section, how many citations were checked and how many
went, and never what they say. [ADR 0030](adr/0030-check-citations-after-the-text-is-saved.md) gives the reasons.

With the scripted model, a Concept with "unsupported" in its name loses its citations, and any other keeps them.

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

## Assets

An Asset is material kept with a journey that can support any number of its Concepts ([ADR
0024](adr/0024-diagrams-and-journey-assets.md)). An Asset can be a [Diagram](#diagram-assets), a [map](#map-assets), or an image or PDF supplied by a reader or an agent
through the [MCP server](mcp-server.md). Images can be JPEG, PNG, GIF or WebP up to 5 MB. Unlike a Section's picture, which
stays on Wikimedia, its file is kept on the server, beside the database, as in
[Where the journeys are kept](hosting-at-home.md#where-the-journeys-are-kept), and is never sent to the AI. The words of a PDF
are, only when a question is [asked of it](#citing-a-pdf).

The **Assets** tab of a Concept's card holds its images, PDFs, Diagrams and places, and counts them. On the map, its stone
carries a small picture mark with the same number. **Whole journey** also shows Assets linked to other
Concepts and those with no links left. **Assets**, with their number, in the journey's menu goes straight there. Choose
an Asset to see its title, who supplied it when known and which Concepts it supports. Open the image itself to see it at
full size.

**Add an image or PDF** opens the file picker. Choose a file, change its title if you like, and **Save** it with the
current Concept.

A PDF up to 5 MB stays in its original form. Choose **Open the PDF** to read it in a new tab. Before adding it to a public journey,
check the whole file, including annotations and metadata. Uploading a PDF leaves the Concept text unchanged and
does not send the document to AI or build a Bridge.

For images, the browser saves a still WebP
(or PNG if WebP encoding is unavailable), keeping transparency and removing photo metadata. It resizes the
longest side to at most 1,536 pixels. Animations lose their motion. Give the image a title or use its file name.

**Rename…** gives an Asset another title. For a PDF, both that and the title asked for as it is added suggest a light
citation, as its quotes show it.

To reuse it, choose another Concept and **Link**. **Unlink** removes just that Association. **Delete…** lists the
affected Concepts before permanent deletion.
On a public link, the **Assets** tab shows the Assets that what the link shows uses, whose files can be opened and
downloaded, and isn't there when there are none.

- **Supplying one.** Anyone who may add to the journey, and isn't kept out by another reader's lock. The server reads
  the file's own bytes to find what it is and its size, whatever its name or type says, and refuses anything else,
  SVG included, or a damaged image, or one wider or taller than 16,384 pixels. A journey keeps at most 50 Assets and
  12 MB of them, so that its export can still be imported, and the server at most `Assets:TotalMegabytes` (200) of all
  of them, counted from the files in its folder too, so that one left behind still counts. Its title is what the reader typed, or the file's name.
- **Who sees it.** Everyone who can open the journey, and its exports and agents hold it too. While the journey has a
  public link, anyone with that link sees an Asset linked with a Concept the link shows, or that the text there draws on,
  with no reader's name: see [Asset rules](asset-rules.md). The app says so before you save a file or a place there, link an Asset, or save a Chat's Diagram. Keep what
  others shouldn't see in a journey of its own.
- **Linking.** Anyone who may add to the journey links an Asset with any of its Concepts, explored or not, and unlinks
  it. A link grants no access of its own.
- **What stays.** Unlinking it, deleting a Concept or its branch, or writing a Concept afresh or bringing back an
  earlier version, leaves the Asset with the journey. Deleting the journey deletes its Assets and their files.
- **Renaming one** is for the journey's owner, or whoever supplied it, and only they see **Rename…**. Every quote from a PDF names it by its title, so
  one renamed is called so there too, in the text now and in earlier Versions. A paper kept as a PDF reads well as a light
  citation: "Smith et al., 2024, Trust in the news". The PDF's own words aren't changed, and nothing is written again.
- **Deleting one** is for the journey's owner, or whoever supplied it. One that supports Concepts goes only when the
  request says how many, as the reader was told: otherwise it is refused, with the Concepts it supports.
- **Exports** carry each Asset the export may hold, with its file in base64 and the Concepts it supports, and an import
  takes each again only if it is an image or PDF the server would take itself, of the kind the file says. An Asset whose file is missing from the server,
  as after putting back the database alone, says `fileMissing` in the app's answers. It goes in the export by its title with
  `data` null, and an import leaves it out and names it in its answer, under `assetsLeftOut`. The MCP server's `export_journey` gives
  the same file with `withFiles`, and otherwise names each image and PDF by a `reference`, which an import follows only
  where the Person may read it. [Who sees, copies, exports and imports an Asset](asset-rules.md) has the rules, with examples.
  The app says so too: Assets names the file as missing in place of the picture or PDF, the Journey menu says under each export which
  files it goes without, and when it is over 20 MB, more than an import takes. The library names what an import left out before the journey is opened.

| Request | What it does |
| --- | --- |
| `GET /api/journeys/{id}/assets` | The journey's Assets, oldest first, each as below. `?concept=c12` gives only those that support that Concept. For anyone who may read the journey. |
| `GET /api/journeys/{id}/assets/{assetId}` | One Asset, with the Concepts it supports: what to tell the reader before it is deleted. |
| `GET /api/journeys/{id}/assets/{assetId}/file` | Its file, as its own `mediaType`, inline and named by its id with its kind's extension (such as `….pdf`), with `X-Content-Type-Options: nosniff`, a sandboxing content security policy and an `ETag` of its hash, so a browser that has it is answered `304`. |
| `POST /api/journeys/{id}/assets` | Supplies an image or a PDF, as `multipart/form-data`: `file`, and optionally `title` and any number of `concept` (such as `c12`). `201` with the Asset. `400` `notAnImage` (neither), `documentInvalid` (a damaged PDF), `documentEncrypted`, `assetTitleInvalid` or `assetFileMissing`, `413` `assetTooLarge`, `404` `conceptNotFound`, `409` `assetsFull`. Needs a journey the Person may add to. |
| `PUT /api/journeys/{id}/assets/{assetId}/concepts/{conceptId}` | Links it with the Concept, and answers with the Asset. Linking again changes nothing. `404` `conceptNotFound`. |
| `DELETE /api/journeys/{id}/assets/{assetId}/concepts/{conceptId}` | Unlinks it, and answers with the Asset. Unlinking again changes nothing. `404` `conceptNotFound` for a Concept not in the journey. |
| `PUT /api/journeys/{id}/assets/{assetId}/title` | `{ "title": "Smith et al., 2024, Trust in the news" }`, one line of at most 120 characters with no web address, for the owner or whoever supplied it. Answers with the Asset. `400` `assetTitleInvalid`, `403` `assetNotYours`, `423` `locked`. |
| `DELETE /api/journeys/{id}/assets/{assetId}?uses=2` | Deletes it and its file. Without `uses`, or with a number other than how many Concepts it supports, one that supports any is refused with `409` `assetInUse` and `concepts`, the Concepts it supports. Answers `deleted` and `unlinked`, the Concepts it no longer supports. `403` `assetNotYours` for someone who neither owns the journey nor supplied it. |
| `GET /api/public/{token}/assets` | On a public link: the Assets that what it shows uses, with only the Concepts it shows, no `reader` or `agent`, and `url` the link's own. |
| `GET /api/public/{token}/assets/{assetId}/file` | The file of one of those. |

An Asset, as each answers it:

```json
{
  "id": "0193f6c2-…",
  "kind": "Image",
  "origin": "Upload",
  "title": "Lava flow at night",
  "mediaType": "image/jpeg",
  "width": 1600,
  "height": 1200,
  "size": 412345,
  "addedAt": "2026-12-20T06:00:00Z",
  "reader": "Ada",
  "agent": null,
  "concepts": [{ "id": "c1", "name": "Lava" }],
  "url": "/api/journeys/…/assets/0193f6c2-…/file"
}
```

One whose file is missing from the server also has `"fileMissing": true`, in the list and on its own. In the list, one the
reader may rename also has `"mayRename": true`.

### Document Assets

A reader or an agent can keep a PDF with a journey as a Document Asset (issue 92), up to 5 MB, within the same 50
Assets and 12 MB a journey keeps. The server takes it for what its bytes are, whatever its name or type says: it
follows the PDF from its end through its cross-reference sections to its catalogue and every page its page tree lists,
and refuses one that is damaged, cut short or missing a page (`documentInvalid`) or encrypted (`documentEncrypted`). A page
is checked only to be there: what is on it isn't read then. A 5 MB PDF of thousands of pages is within the check's limits, which
stop a file made to take the server long. It keeps the file exactly as supplied, beside images,
and never draws it. It reads its text only when a question is asked of it or an agent searches it, as
[below](#citing-a-pdf). Like any Asset it links with any number of
Concepts, shows on a public link where what the link shows uses it, and goes in and out of exports as its own bytes.
It is answered with `kind` `Document`, `mediaType` `application/pdf`, `width` and `height` 0, and its `size` in bytes,
and its file is sent as a PDF, inline.

### Map Assets

A reader or an agent can keep a place, a point or an area with a journey as a Map Asset, which opens in Google Maps (issue
203, [ADR 0033](adr/0033-a-place-is-kept-and-its-link-is-built.md)). It needs no key and no setup. The app calls one a
**Place**, as its map is the one of Concepts.

- **In the app.** **Add a place**, in the **Assets** tab, takes a place, coordinates or a Google Maps link. It then shows what
  it read, each part of which can be changed, and a title. **Try it in Google Maps** opens it before it is saved; after a
  change, **Check the changes** makes that link again. **Save** links it with the current Concept. Choose it later for
  **Open in Google Maps**, which opens a new tab.
- **From the text.** Select up to 100 characters in a Concept's text, and **Save place** beside **Explore** opens that form
  with them filled in, to add the town or country. No Model Call is made. **Cancel** there goes back to the text.
- **What is kept** is the place, never a link: `place`, a name or address as Google Maps is searched for it, or
  `latitude` and `longitude`, or both, with `zoom` (0 to 21) and `googlePlaceId`, Google's id for one exact place, when
  they are known. All of it is kept, even what the link doesn't use, so that a map can be drawn in the app later with no
  change to what is stored.
- **The link** is built by the server for each answer, as `mapUrl`: a search for the place, by its id too when there is
  one; a pin at coordinates alone; or a view of an area, for coordinates with a zoom and neither a place nor its id. Nothing is asked of
  Google until the reader opens it.
- **A name shared by several places** may open another one: give its town or country too.
- **Pasting a Google Maps link** gives the same. It is read, not opened: a link to a place, a search, a point or an area, by
  Google's own rules for links, or copied from the browser's address bar, whose layout Google doesn't promise, so it is read as
  far as it can be. From a place's own page, the point kept is where the place is, or else the middle of the view. A
  satellite view has no zoom to keep. Anything else in the link is dropped.
- **What is refused**, whole and saying what to do instead: a shortened link (`maps.app.goo.gl`, as Google's Share gives), as it
  doesn't say where it leads and the server doesn't ask Google; directions, Street View and photos, maps made in My Maps,
  and saved lists.
- **Like any Asset** it links with any number of Concepts, and shows on a public link where what the link shows uses it.
  That gives away the exact place, which may be someone's home. It counts among the 50 Assets a journey
  keeps, and takes almost none of the 12 MB.
- **Exports** carry it whole, as `map`, with `data` null, and an import takes it on any server, by the same rules as one
  given here. The link isn't in the file.

| Request | What it does |
| --- | --- |
| `POST /api/maps` | `{ "link": "https://www.google.com/maps/…" }` or `{ "map": { "place": "…" } }`. Keeps nothing: answers `map`, as it would be kept, `mapUrl` to try, and the `title` it would have. For the app to show before it is saved. `400` as below. |
| `POST /api/journeys/{id}/assets/maps` | `{ "map": { "place": "Mount Etna, Sicily" }, "title": "…", "concepts": ["c12"] }`, or `link` in place of `map`; `title` and `concepts` optional. `201` with the Asset, named for its place or coordinates when untitled. `400` `mapInvalid` (neither a place nor coordinates, something out of range, or both `map` and `link`), `mapLinkInvalid` (not Google Maps, or nothing in it to keep), `mapLinkShortened`, `mapLinkNotSupported` or `assetTitleInvalid`, `404` `conceptNotFound`, `409` `assetsFull`. Each has a `message` for the reader. Needs a journey the Person may add to. |

It is answered as any Asset is, with `kind` `Map`, `width` and `height` 0, and no `url`, as it has no file:

```json
{
  "id": "0193f6c2-…",
  "kind": "Map",
  "origin": "Upload",
  "title": "Mount Etna, Sicily",
  "mediaType": "application/vnd.lapillos.map+json",
  "width": 0,
  "height": 0,
  "size": 85,
  "addedAt": "2026-12-27T21:00:00Z",
  "reader": "Ada",
  "agent": null,
  "concepts": [{ "id": "c1", "name": "Lava" }],
  "map": { "place": "Mount Etna, Sicily", "latitude": 37.7510042, "longitude": 14.9934349, "zoom": 12 },
  "mapUrl": "https://www.google.com/maps/search/?api=1&query=Mount%20Etna%2C%20Sicily"
}
```

### Citing a PDF

A question at a Concept can be answered from up to three of the journey's PDFs, chosen for that question (issue 60, [ADR
0026](adr/0026-cited-answers-from-a-journeys-pdfs.md)). The answer cites them like any Source, each citation with its
page.

- **In the app.** When the journey keeps a PDF, **Answer from a PDF** is beside the question box. It lists them, those
  linked with the Concept first. Choosing one checks that it can be read, and says so when it can't be cited or only its
  first pages can. The choice is for one question. Choosing a citation shows the words, and **Open the PDF at this page**
  opens the file there in a new tab.
- **Choosing.** Any PDF the journey keeps, whether or not it is linked with the Concept, by anyone who may change the
  journey. Nothing else is written from a PDF: supplying or linking one still spends nothing.
- **What the AI is given.** The start of each PDF and the parts that share most words with the question, not the whole
  file, up to about 24,000 characters, or half of that when the journey also uses Sources. It is told they are parts, and
  to say when they don't answer.
- **The page** is counted from the first, as a PDF viewer counts, which may not be the number printed on it.
- **Who sees it.** The answer is as any other text of the journey. On a public link it shows with the PDF's title, page
  and words, and the PDF can be opened and downloaded there, even where it is linked with no Concept. The app says so
  beside the choice of PDFs.
- **Written afresh**, such an answer is written from the PDFs it cites. Where a PDF has been deleted or can't be read now,
  it is written without it.
- **A deleted PDF** leaves the answers that cite it as they are, with the words they cite.
- **No text to read.** A scan is pictures of pages, perhaps with page numbers put on. The question is refused before anything is written or spent, and
  the message says why. The PDF stays with the journey, to open and link. Lapillos doesn't read words from pictures.
- **Limits.** The first 500 pages or a million characters of a PDF are read, one PDF at a time. One that couldn't be read
  is tried again after 5 minutes.

| Request | What it does |
| --- | --- |
| `POST /api/journeys/{id}/concepts/{conceptId}/question` | Takes `documents`, the PDFs' Asset ids, beside `question`. Refused, with `code` and a `message` for the reader, before anything is written: `400` `documentsTooMany`, `404` `documentNotFound`, `422` `documentNoText` or `documentUnreadable`, `503` `documentBusy` |
| `GET /api/journeys/{id}/assets/{assetId}/text` | Whether a PDF can be cited: `{ citable, pages, pagesRead }`, with `code` and `message` as above when it can't. `pagesRead` is fewer than `pages` for a very long one. The first time takes a second or two. For anyone who may change the journey |

A Passage from a PDF has `sourceId` `documents`, the PDF's title, `heading` such as "Page 3", and its `assetId` and `page`,
for a link to the file at `#page=3`. The Asset may have been deleted since.

### Diagram Assets

A reader can keep an [Inline Diagram](#inline-diagrams) from a Section as a Diagram Asset, which then lives on whatever
happens to the Section ([ADR 0024](adr/0024-diagrams-and-journey-assets.md), issue 56). Saving it is Extraction: the
Section, its Versions and the map stay exactly as they were, and no AI is asked.

When you can edit a journey, choose **Save as Asset** beside **Diagram source** on a rendered Diagram.
The saved copy opens immediately. You can expand it, see where it came from and link it to other Concepts.
Saving the same occurrence again opens that copy. To find it later, open the **Assets** tab of the Concept's card.
**Delete…** removes the saved copy and leaves the original Section intact. Public links show the Mermaid
source without the original Section’s details.

Under **Menu → You → Diagrams**, turn on **Automatically save diagrams as Assets** to keep supported Diagrams
when you or your agents finish writing a Section. It starts off and follows you into shared journeys. Each
collaborator uses their own preference. Turning it on leaves earlier writing alone. Turning it off keeps the
Assets you already saved. You can always use **Save as Asset** on an editable journey.

- **Which Diagram.** The web app names one occurrence: the Section's `id`, where its opening fence starts in the
  Section's text (`at`, counted in UTF-16 code units, as the Markdown parser's `position.start.offset` gives it) and the
  Diagram's text as it read it. The server reads the stored Section itself, finds its completed Mermaid fences by the same
  rules as `src/web/src/mermaidFence.ts`, and keeps the one starting at `at` only if its text is the one sent. Anything
  else, such as a Section changed since it was read, is refused with nothing kept. Only a Diagram the server's preview
  draws is kept, so that it can always be shown.
- **Once for each occurrence.** Asking again for the same occurrence answers `200` with the Asset it became, so a retry
  never keeps two. Two identical fences at different places are two occurrences. Once its Asset is deleted, the
  occurrence can be kept again.
- **Across Versions.** When an agent writes one Section again, the Concept's other Sections are carried, unchanged, into
  the new Version under new ids. Each records the Section it was carried from, so a Diagram kept from one copy is the
  Asset found from every copy, by Save as Asset, `list_diagrams` and `extract_diagrams` alike, while `derivation` still
  says where it was first found. Text written afresh is new, and so are its Diagrams. Sections carried before version 33
  are found by their Concept, place, text, model and time of writing.
- **What it is.** Its Mermaid text, `text`, is the Diagram: the web app draws it through `POST /api/diagrams`,
  as for an Inline Diagram, and its `file` is that text, as `text/vnd.mermaid`. It is linked with the Section's Concept,
  and can be linked with others, unlinked and deleted like any Asset, and counts toward the same limits.
- **Where it came from.** `derivation` says the Concept and Section it was found in, while they are kept, the Concept's
  name, where it was, which Version, and the model, provider or agent that wrote that Section: who wrote it, apart from
  `reader`, who kept it. Writing the Concept afresh, bringing back an earlier Version or deleting the branch leaves it.
- **On a public link** it shows without its `derivation`, which may name a Concept the link doesn't show.
- **Room.** Its text counts toward the same limits as images, in the journey and on the server, though it is kept in the
  database rather than on the disk.
- **Exports** carry it with its `text` and `derivation` and no `data`, and an import takes it only if the server's
  preview would draw it, linked again with the imported Concept and Section it came from.

| Request | What it does |
| --- | --- |
| `POST /api/journeys/{id}/assets/diagrams` | `{ "sectionId": 41, "at": 128, "text": "flowchart LR\nA --> B", "title": "…" }`, `title` optional. `201` with a new Diagram Asset, `200` with the one this occurrence became before. `400` `diagramRequestInvalid` (no `sectionId`, `at` or `text`, or `text` over 4,000 characters), `assetTitleInvalid` or `diagramNotSupported`, `404` `sectionNotFound`, `409` `diagramStale` or `assetsFull`, plus the usual `readOnly` and `423` `locked`. Needs a journey the Person may add to. |

Untitled, it is named for its kind and Concept, such as "Flowchart from Lava". A Diagram Asset, as each request about
Assets answers it:

```json
{
  "id": "0193f6c2-…",
  "kind": "Diagram",
  "origin": "Extraction",
  "title": "Flowchart from Lava",
  "mediaType": "text/vnd.mermaid",
  "width": 0,
  "height": 0,
  "size": 34,
  "addedAt": "2026-12-20T16:00:00Z",
  "reader": "Ada",
  "agent": null,
  "concepts": [{ "id": "c1", "name": "Lava" }],
  "url": "/api/journeys/…/assets/0193f6c2-…/file",
  "text": "flowchart LR\nA[Lava] --> B[Pumice]",
  "derivation": {
    "conceptId": "c1",
    "conceptName": "Lava",
    "sectionId": 41,
    "at": 128,
    "version": 1,
    "model": "claude-…",
    "provider": "Anthropic",
    "agent": null,
    "writtenAt": "2026-12-20T15:00:00Z"
  }
}
```

### Keeping Diagrams as you write

Each Person can choose to keep the Diagrams in their own new writing as Diagram Assets as it is written (issue 58). It
is off until they turn it on, and it is theirs alone: on a shared journey, each writer's own choice applies to what they
write, and the owner's never applies to anyone else's writing. An agent writing through a Person's
[agent token](mcp-server.md#agent-tokens) follows that Person's choice.

- **What counts as new writing.** A Section once it is complete: exploring a Concept, Tell me more, an answer to a
  question, each stone of a Bridge, writing a Concept afresh (each of its new Sections), and an agent's `add_section` or
  `revise_section` (only the Section it wrote, not the others carried into the new Version). Text cut short, cancelled or
  failed is not saved, so nothing of it is kept.
- **What doesn't.** Turning the choice on keeps nothing already written. Reading, bringing back an earlier Version and
  importing a journey keep nothing either.
- **How.** It is the same operation as Save as Asset: each completed Mermaid fence the app draws, within 4,000
  characters, in the new Sections is kept, with who wrote it in `derivation`, the writer in `reader`
  and their agent in `agent`. No AI is asked and no Version is made. Saving one by hand afterwards opens the copy kept.
- **When it can't.** The writing is saved first and stays whatever happens. If the journey keeps as many Assets as it
  may, the Diagrams of that writing after the first that doesn't fit aren't kept, and if keeping one fails, the rest of
  that writing's aren't tried. Either is noted in the server's log, and the reader isn't told. Each can still be saved by
  hand with **Save as Asset** once there is room.

| Request | What it does |
| --- | --- |
| `GET /api/me/automatic-diagram-extraction` | `{ "enabled": false }`: the signed-in Person's choice, or the one Person's when sign-in is off. Off by default |
| `PUT /api/me/automatic-diagram-extraction` | `{ "enabled": true }`, a required boolean. Answers the choice now kept, in the same shape. `400` `extractionSettingInvalid` without `enabled` |

## Deleting a Concept

The owner of a journey can delete one Concept from it for good. Everything that grows from it goes too: its Related
Topics, explored or not, and theirs, with all their text, earlier versions, Cross-links, highlights and Visits. Nothing
else on the map changes, except that:

- a Section elsewhere that was made into a topic in the branch stays, no longer leading anywhere, and words highlighted
  elsewhere that led into the branch are no longer highlighted;
- a Cross-link with either end in the branch goes;
- anyone whose reading stopped in the branch picks up again at the Concept it grew from;
- an [Asset](#assets) linked with a Concept in the branch stays with the journey, without that link.

What the AI cost for the branch stays in Costs, under the journey but no longer under a topic. Search stops finding it.
The starting Concept can't be deleted, only the whole journey, and nothing can be deleted while any Concept in the
branch is being written. A Person the journey is shared with, even to add to, can't delete a Concept. A topic of the
same name can be explored again later, and is written afresh.

| Request | What it does |
| --- | --- |
| `DELETE /api/journeys/{id}/concepts/{conceptId}` | Deletes the Concept and its branch. Returns `deleted`, the ids of every Concept that went, the one asked for first, `openId`, the Concept it grew from, and `returned`, the Loose topics that went back to the tray. `409` with `conceptIsRoot` for the starting Concept, `409` with `conceptBusy` while any of the branch is being written; owner only. |

In the web app:

- **Delete…, for the owner, in the menu of its card** on an explored Concept, and as a small bin on an
  unexplored Related Topic's stone, which shows when pointed at, or always on a touch screen. Not on the starting
  Concept. It asks first, saying how many Concepts grew from it and how many of those are explored, counted from the
  map.
- **After deleting**, the `deleted` Concepts and their Cross-links leave the map, a Section or highlight that led into
  the branch leads nowhere, and `openId` opens.
- **On `conceptBusy`**, it says part of the branch is being written, and to try again once it's done.

## Merging two Concepts

A journey can hold the same topic twice, under two names. Its owner can merge one into the other for good, and chooses
which is kept. The kept Concept keeps its name, its summary and its place, and takes in everything kept at the other:

- the other's Sections, after its own, the first headed by the other's name, with their citations, highlights and media,
  and the other's earlier versions after its own;
- its Related Topics and everything that grew from it, its Cross-links and Bridges, and a Cross-link from the Concept it hung
  from;
- its [Assets](#assets), pages, Visits, costs, everyone's Chats, and the journeys started from it;
- its name, as another name that search finds the kept one by. A topic by that name, still suggested elsewhere or suggested
  again, leads to the kept one instead of coming back.

A kept Concept that grew from the other takes the other's place, the start's included. A Related Topic that both offered, with
nothing explored on it, becomes one. Nothing is written, and the AI isn't asked. Then the reader can leave the two texts as they
are, have a Section added that says how the Concept bears on what it was joined to, or have the whole text written afresh as
one, which keeps the two texts as an earlier version. [ADR 0031](adr/0031-merging-two-concepts.md) gives the reasons.

A Concept on a Bridge can't be merged away, only kept, and two unexplored Concepts can't be merged. Nor can a Concept be merged
into one further down its own branch that is written from an item of a [Source](sources.md) tied to a Concept between them, as
the kept one would be cut off from that item. If the kept Concept isn't explored, it becomes so with the other's text.

| Request | What it does |
| --- | --- |
| `POST /api/journeys/{id}/concepts/{kept}/merge` with `{ "conceptId": "c12" }` | Merges `c12` into `kept`. Answers `{ conceptId, removed, joined }`: the kept Concept, every Concept that went, the merged one first, and the explored Concepts it is joined to now and wasn't before. Read the journey again for the map. |
| `POST .../concepts/{kept}/tieTogether?joined=c5,c7` | Streams a new Section on how it bears on those, as `tellMeMore` streams one. `409` when it is joined to none of them. |
| `POST .../concepts/{kept}/refresh?joined=c5,c7` | Writes the text afresh as one, with those links in mind, streamed as any refresh. An empty `joined=` only makes one text of the two. Without `joined`, a refresh is what it was. |

A refused merge says why by its `code`: `mergeSame` (400), and `mergeNothingWritten`, `mergeNameTaken`, `mergeOnBridge`,
`mergeLeavesItem`, `mergeBridgeBetween`, `mergeTooMuch` and `conceptBusy` (409). `ownerOnly` and the Lock's refusals are as elsewhere.

In the web app:

- **Merge with another Concept…**, in the menu of an explored Concept's card, is for the journey's owner. A dialog asks which
  other one, from a list of every Concept and Related Topic on the map, which of the two names and places to keep, and what to
  do with the text: **Keep both texts**, **Add a Section** or **Write it all afresh**. It says what goes, and that it can't be undone.
- **A refused merge** says why in the dialog, where the reader can keep the other one instead, or choose another.
- **Once merged**, the kept Concept opens and says so. Then the AI writes, if the reader asked for that. When merging brought
  no new link, there is no Section to add, and the card says that too.
- **If the writing fails**, or a writing limit or a cap refuses it, the card says that the two are merged all the same, and
  offers the writing again until something else is asked for there or the page is left.
- **Other pages the journey is open on** follow within a few seconds. Whoever was reading the one that went is at the one
  it went into. After a delete, they are at the nearest Concept above it that is left.
- **A Replay** shows each Concept in its place now, and a Bridge's stones, unexplored, from when the Bridge was made.

## Pages added to a topic

A Concept can keep up to 10 web pages, for what the journey's Sources don't cover. Its card's **Sources** tab lists them under **Pages
added**. Questions, Tell me more, Write afresh and Chats there read up to four of them, the newest first, beside the journey's
Sources, or without any, and cite them like any Source. Write afresh also reads, for each Section, the pages added to the
topics made from that Section or from words highlighted in it, after the Concept's own: a question the text couldn't answer,
and that became a topic with a page, can then be answered from it. Adding or removing a page changes no text and asks no AI. What
was written from a page keeps its citations when the page is removed. Only a page's address and title are kept, so each
use reads it as it is then. The list travels in the journey file, and never shows on a
public link; a passage the text cites shows there as any Source's does, with its address.

| Request | What it does |
| --- | --- |
| `POST /api/journeys/{id}/concepts/{conceptId}/pages` with `{url}` | Reads the page, then adds it. `201` with `id`, `url`, `title`, `reader` and `addedAt`, `200` with the one there already. `400` `pageAddressInvalid`, `404` for a Concept that isn't there or explored, `409` `pagesFull`, `422` `pageUnreadable`, or `pagesOff` where the server doesn't read them. Needs edit access, and counts against the writing limit |
| `DELETE .../pages/{pageId}` | Takes it away. `204`, or `404`. Needs edit access |

A Concept in `GET /api/journeys/{id}` has its `pages`, or `null`.

## Chatting about a Concept

![The Coffee card beside the Chat panel, with a question about dark roasts and caffeine and its reply](screenshots/chat.webp)

Chat, beside Tell me more and More topics, opens a panel on the right of the map: a conversation about the open Concept,
for asking about it, going deeper or wandering off. Nothing said there joins the Concept's text. Each Person has their own
Chat at each Concept, which nobody else sees, not even the journey's owner. Anyone signed in who can read the journey
may chat, including on a journey shared only to read; a public link can't.

- **What the model is given:** the Concept's text, the route to it, the journey's goal, the names and summaries of the
  Concept it grew from, those that grow from it and those it shares a Cross-link with, then the Chat so far, up to about
  24,000 characters with the oldest messages left out first, a quarter of that at a time, and the new message. All of it
  is fenced as material, never instructions. The server can be set to send less: see
  [Long Chat replies](costs-and-limits.md#long-chat-replies).
- **Draw on Sources:** a switch in the panel, off until the Person turns it on, and kept with their Chat. Off, replies
  cite nothing, and the panel says so. On, each message first reads the journey's Sources, as the Person may use them,
  with what they said as what to look for, as a Question does; the reply cites the passages with the same small numbers
  as a Concept's text, and keeps the passages it cites. Only replies written from then on change. Reading the Sources
  makes a reply start a few seconds later, and its passages make it dearer. The switch shows only on a journey written
  from Sources.
- **A Concept from a reply:** with edit access, select words in a reply to explore them as a Concept of their own. One
  naming call, a Model Call of the kind Chat topic, names the topic and picks the explored Concept it fits under best, which may
  be another than the one the Chat is about. It joins the map Unexplored there, with the Origin Chat, and leads to the
  Concept the map has when it has one by that name. A note below the reply says where it went, with Explore it now.
- **A journey from a reply:** select words in a reply to start a journey of your own from them, apart from this map.
  Anyone who may chat may, even on a journey shared only to read, as it changes nothing in this one. One naming call,
  of the kind Chat topic as for a topic, names its Start. The new journey takes this journey's Sources, as far as you may use
  them, and its goal when this journey is yours; it is tied to the Source item this Concept, or the nearest Concept
  above it, is tied to. Its Start is written straight away in the background, so it is ready to read when you open it,
  and costs what exploring a Start costs. The same words started from the same Concept again lead to the journey they
  started. See [Journeys started from a Chat](#journeys-started-from-a-chat).
- **A Diagram from a reply:** ask for one, and for changes to it, until it is right. Each is drawn in the Chat. With edit
  access, **Save as Asset** beside one keeps it as a [Diagram Asset](#diagram-assets) linked with the Concept the Chat is
  about, and **Open it** shows it there. Only that Diagram leaves the Chat: its record says it came from a Chat about the
  Concept, which model wrote it and when, and nothing else that was said. It adds no Section or Version, asks no AI,
  and stays when the Chat is cleared. Saving the same one again finds the Asset it became.
- **A page you give:** paste a link, and the server reads that page before the reply, which cites it, whether or not the
  Chat draws on Sources. Later replies read it again, so you can go on asking. **Add to topic** below the reply, with edit
  access, keeps the page with the Concept: see [Pages added to a topic](#pages-added-to-a-topic). A page that can't be
  read is said to be so. See [Pages readers give](sources.md#pages-readers-give) for which can.
- **A topic for a Bridge from a reply:** with edit access, words of at most 60 characters selected in a reply can be
  kept as they are in Build a bridge, as a Loose topic, to find a way to later. No AI is asked, so the words are its
  name. See [Loose topics and Bridges](#loose-topics-and-bridges).
- **What is kept:** both messages, once the reply is whole. A reply that fails, or is stopped by the time limit, keeps
  nothing, and the message goes back in the box. A reply still being written when the reader moves on carries on, and
  is there when they come back.
- **What it costs:** each reply is a Model Call of the kind Chat, and naming a topic or a journey from its words one of
  the kind Chat topic, so Costs shows them apart. Both are counted at the Concept, in the Person's own costs, and against
  the writing limit like a Question. Where the provider can, what each message sends again is kept from the one before,
  which makes a long Chat cheaper.
- **When it goes:** with its Concept or its journey, when its Person is removed, or when they clear it. Before deleting
  a journey, its owner is told how many other People have Chats in it, never what they said.

| Request | What it does |
| --- | --- |
| `GET /api/journeys/{id}/concepts/{conceptId}/chat` | The Person's own Chat there: `drawOnSources`, `replying`, true while a reply is being written, and `messages`, oldest first, each with `id`, `speaker` (`reader` or `model`), `text`, `at` and, for a reply, `model` and, when it was written from Sources, the `passages` it cites. A reader's message has the `pages` it gave, by address. Empty before anything is said |
| `POST .../chat` with `{message}` | Says something, at most 2,000 characters, and streams the reply as NDJSON: `text` chunks, then `replied` with both messages as kept, then `done`, or `error`. `409` while a reply is being written in this Chat, or before the Concept is explored |
| `PUT .../chat/sources` with `{on}` | Turns drawing on Sources on or off for the Person's own Chat there. `204` |
| `POST .../chat/topic` with `{entry, words}` | Makes `words`, at most 1,000 characters, selected in the reply `entry`, a topic on the map. `200` with `topic`, the Concept, and `under`, `{id, name}` of the one it went under; `404` for no such reply of the Person's own; `502` with `message` when the AI fails or names nothing new. Needs edit access |
| `POST .../chat/journey` with `{entry, words}` | Starts a journey of the Person's own from `words`, at most 1,000 characters, selected in the reply `entry`, and writes its Start in the background. `200` with `link`, as in a journey's `journeys` below, and `started`, false when these words had started a journey from here before and it was found again; `404` for no such reply of the Person's own; `502` with `message` when the AI fails. Counts twice against the writing limit, for the name and the Start |
| `POST .../chat/diagram` with `{entry, at, text, title}` | Keeps the Diagram whose opening fence starts at `at` in the reply `entry` as a Diagram Asset, `title` optional. `201` with a new Asset, its `origin` `Chat`, `200` with the one it became before. `400` `diagramRequestInvalid`, `assetTitleInvalid` or `diagramNotSupported`, `404` `chatReplyNotFound` for no such reply of the Person's own, `409` `diagramStale` or `assetsFull`. Needs edit access |
| `DELETE .../chat` | Clears the Person's own Chat there, for good. `409` while a reply is being written |
| `GET /api/journeys/{id}/chats` | `{others}`: how many People other than the owner have said something in a Chat in the journey. Owner only |

In the web app:

- **The panel follows the open Concept**, showing its Chat. On a wide screen the map gives way, so that the open card
  stays in view beside it. On a phone it fills the screen, as the card does.
- **Enter sends, and Shift+Enter starts a new line.** Escape closes the panel and goes back to the text, as does its
  close button. Chat on the card closes it too.
- **Replies are markdown, without links or images**, as the card's text is. A reply's citations are small numbers, and
  "Drawn from 2 passages" below it lists them, each with a link to its page.
- **Selecting words in a reply** shows Explore "…" below it, for anyone who may add to the journey, and Start a journey
  from "…" for anyone who may chat. Starting one says "Started a journey: Pillow lava" below the reply, with Open it,
  and doesn't leave the map. **Keep for a bridge**, for those who may add and for words short enough to be a name,
  says "Kept Pillow lava in Build a bridge." with **Bridge it now**, which swaps the Chat for Build a bridge with that
  topic's choices open. A name already explored on the map offers to open it instead.
- **Clear chat…** asks first, as it can't be undone.
- **Delete journey** says "2 other people have Chats in it, which go too." when they do.
- **Costs** can show Chat replies and Topics named from a Chat apart, from the journey's `kinds`: see
  [Knowing what it costs](costs-and-limits.md#knowing-what-it-costs).

### Chatting about the whole journey

**Chat** in the map's toolbar opens the same panel for a conversation about the whole journey: what it covers, how its
parts relate, what it leaves out, and where to go next. **This topic** and **Whole journey**, at the panel's top, switch
between the two. Each Person has one Chat about each journey, as private as the others, and what is said above holds for it
too, except:

- **What the model is given:** an outline of the map, up to about 24,000 characters: each explored topic's name and
  summary, the Cross-links, and the names of the topics that wait. When a message names explored topics, their text comes
  too, for up to four, up to about 8,000 characters each. When the journey is too large
  for that, a note below the reply says how many topics were left out or cut short, which one whose Cross-links didn't all
  fit is too.
- **Topics in a reply are links.** The first mention of each topic on the map leads to it: one explored opens, and one that
  waits, its line broken, is shown on the map. Nothing is explored, and nothing is paid. The Chat stays open, except on a
  phone, where it covers the map.
- **Suggested topics:** a reply may suggest up to three, each with a reason and the explored topic it would go under. With
  edit access, **Add to map** puts one there, unexplored, with no call to the AI. One that the map has already offers
  **Show it** instead. Others aren't offered any.
- **What is made from it goes with the Start:** a Diagram saved as an Asset, and a journey started from its words. A page
  can be given and read, but not added to a topic from here.
- **What it costs** is in the journey's total, and at no topic of its own.
- **When it goes:** with the journey, when its Person is removed, or when they clear it.

Its requests are those above, at `/api/journeys/{id}/chat` in place of `/api/journeys/{id}/concepts/{conceptId}/chat`. A
reply also has `topics`, `{words, id}` for each topic on the map it names, `suggested`, `{name, why, under, onMap}` for each
it suggests, `under` being `{id, name}` and `onMap` the id of the Concept with that name, if there is one, and `leftOut`.
There is one more:

| Request | What it does |
| --- | --- |
| `POST /api/journeys/{id}/chat/suggestion` with `{entry, name}` | Adds the topic `name`, which the reply `entry` suggests, to the map. `200` with `topic`, `under` and `isNew`, false when the map had it already; `404` for no such reply of the Person's own, or one that doesn't suggest it. Asks no AI. Needs edit access |

[ADR 0032](adr/0032-a-chat-about-the-whole-journey.md) has the reasons.

## Journeys started from a Chat

A journey started from words in a Chat is linked to the Concept it came from, both ways: that Concept leads to it, and
its Start leads back. A link shows only to a Person who may read the journeys at both ends. The new journey is private
to whoever started it until they share it, so until then only they see the link; once they share it, everyone who may
read both sees it, and so knows it came from a Chat at that Concept. Deleting either journey, or the Concept, takes the
link away and leaves the other journey as it is. Links are kept in the database only: a journey's file doesn't carry
them, and the public link doesn't show them.

A journey has `journeys`: its links that the reader may follow, each with `way` (`started`, a journey started from one of
this journey's Concepts, or `startedFrom`, where this journey was started), `concept` (the Concept here it is at: the
one it was started from, or this journey's Start), `journey` (the other journey's id), `journeyConcept` (the Concept to
open there: its Start, or the one this journey was started from), `name` (that Concept's name), `journeyName` (the other
journey's name, its Start's) and `at`. Empty when there are none.

In the web app:

- **In a Chat**, selecting words in a reply offers "Start a journey from this" beside "Explore", and to those who can
  only read, alone. A note under the reply says the journey was started, or was started from these words before, with
  "Open it".
- **On the map**, a stone joined to another journey has two blue ripples round it, as from a stone dropped in water: a
  Concept a journey was started from, marked ↗ (with a count when there are several), and the Start of a journey
  started from a Chat, marked ↙.
- **A Concept a journey was started from** has "Journeys started here" on its card, listing each by name; each opens
  that journey at its Start.
- **A journey started from a Chat** has "Started from Lava, in Volcanoes" on its Start's card, opening that journey at
  that Concept.
- **The library** needs nothing new: the new journey is in Mine like any other.

## Journeys started from a topic

Anyone who may read a journey can also start a journey of their own from a topic on the map, without a Chat: for a
tangent that would crowd the first journey, or for the same topic with another goal. It follows the same rules as one
started from a Chat, and makes the same link, so its ripples and "Started from …" are the same. A lock on the first
journey doesn't stop it. The differences:

- **The reader names it**, starting from the topic's name, and picks its Sources, starting from the first journey's that
  they may use, and its goal, empty to start with. The Source item the topic, or the nearest topic above it, is tied to
  carries over while its Source is among those picked, and that Source then comes first. A film, show or person from
  [Films and TV](sources.md#starting-from-a-film-show-or-person) carries over only from the topic tied to it, not to a topic
  below, and its article's title is then the name to start from.
- **Each start makes a new journey**, as each may have its own goal.
- **Knows where it came from**, off by default: on, the Start is written knowing the topic's name and summary, and the
  first journey's goal when the reader owns it, so that it says how they connect and leaves out what the reader has
  just read. Off, it is written as if started from the home screen.
- **What it costs:** writing the Start, which counts once against the [writing limit](costs-and-limits.md) and is costed in the new journey as
  exploring a Concept is.

In the web app, the menu of an explored topic's card has **Start a journey from here…**, for anyone
but a reader of a public link. It opens a form:

- **Starts with**, the topic's name, to change.
- **What do you want this journey to help you understand?**, the goal, empty and where the typing goes.
- **Write it from**, the Sources: the first journey's ticked, then the others the reader may use. "Starts from …, as
  this topic does" names the item that carries over, while its Source is ticked.
- **Knows where it came from**, unticked.
- "You started 1 journey from this topic", naming each, when they have before.

**Start the journey** says "Started a journey: …", with **Open it** and **Stay here**. The card lists it under "Journeys
started here" straight away.

| Route | What it does |
| --- | --- |
| `GET /api/journeys/{id}/concepts/{conceptId}/journey` | What the New journey form starts with: `name` (the topic's, or the title of the film, show or person it is tied to), `sources` (the journey's Sources the reader may use, in its order) and `item` (`sourceId`, `itemKey` and `name` of the item that carries over, or null). Reading the journey is enough. 404 `topicGone` when the topic isn't on the map |
| `POST /api/journeys/{id}/concepts/{conceptId}/journey` | Starts a journey from the topic, from `{name, sources, goal, knowsWhereItCameFrom}`, all optional: `name` is the form's when empty, and `sources` the journey's that the reader may use when left out. Answers `{link}`, the link the first journey now shows, with the new journey's id in `journey` and its Start in `journeyConcept`; the Start is written in the background. Reading the journey is enough. 400 `goalInvalid` or `startNameInvalid`, 404 `topicGone`, 429 over the writing limit. Counts once against it, for the Start |

## Loose topics and Bridges

A Loose topic is a topic a reader names apart from the map, to join to it later. It waits in the tray beside the map,
costing nothing, until someone who may add to the journey asks the model for a Bridge to it: a short chain of new
Concepts from an explored Concept on the map, one stone for each Hop but the last, which is the Loose topic itself.
Each Hop's label reads as a sentence from the stone before to the next. The stones join the map Unexplored, and are
explored like any Related Topic; exploring one whose name is explored elsewhere by then leads to that Concept. A Loose
topic stays its maker's, wherever it is.

When Wikipedia is among the journey's Sources, Lapillos looks for a direct link in either direction between the
two articles for each Hop, including a closing Cross-link. Select the mark beside a Hop's label for its meaning.
An arrow means one article links to the other. They may link for a different reason than the label gives.
A hollow circle means there is no link evidence. The explanation distinguishes a missing link from an unavailable
check. Older Bridges have no check. This adds no Model Call and the Bridge still joins the map if Wikipedia is slow.

Admins can open **Menu → Settings → Bridges** to choose who can **Check Hops against Sources**. This starts
**Disabled**. Choose **Admins only** to try it, or **Everyone** to include readers who can edit the journey.
**Save changes** applies the choice to the next request, without a restart. The page shows who last saved it
and when. Disabling checks leaves previously saved evidence in place.

When a check finds no support, the AI gets one chance per Bridge try to repair just those stretches before
the Bridge joins the map. Each stretch keeps its endpoints and the whole Bridge
must fit the chosen reach. Every replacement Hop needs a supporting quote from a fresh check. If any are
missing, or time or spending limits prevent another check, the original Bridge keeps its marks.
A missing Wikipedia link or an unavailable check alone never starts a repair.

A quotation mark means a Source supplied a supporting quote. Select it to read the words and see where they
came from. A question mark means the model examined Passages but found no supporting quote. Neither result
settles whether the Hop is true. If the check cannot run or finishes without a usable answer, the Wikipedia
mark or hollow circle remains. These checks can add time and Cost. They use the same limits as the rest of
the Bridge. Everyone who can open the journey sees the saved evidence, on its public link too.

On the map, **Build a bridge** in the toolbar opens a panel beside the map, where the Chat goes and in its place, for
anyone who may add to the journey; it shows how many Loose topics are waiting. It isn't there on public links or in
Replay, and Escape from within it closes it. Its **Topics** tab lists the Loose topics as ghost stones, each with
**Bridge it** and **Remove**; its **New topic** tab takes a name and, if the reader likes, why it interests them, and
opens first when there are none. A name already explored on the map opens that Concept instead. Adding one goes back to
Topics, already asking where to start, wherever it fits on the map or the stone open, and how far it may reach: three
tracks of stepping stones, close, middling and far, with no numbers. The button's tooltip guesses what one costs.

While the model works, its steps show under the topic. When it finds a Bridge the panel closes, and the Bridge grows
across the whole map one stone at a time, the map widening to keep it in sight (all at once when the reader asks for
less motion). Until any of its stones is explored, a Bridge is drawn as a way across: its stones in a line, each far
enough from the one before for the Hop's label on the dotted path between them, with a blue outline, lighting up
together when one is pointed at. Exploring any one of them cements it: its labels fade, its paths become branches like
any other and its stones close up, now Related Topics like the rest (at once when the reader asks for less motion). A
cemented Bridge can't be swapped for another; it goes as any branch does, by deleting a Concept, which still puts its
Loose topic back in Build a bridge. When the model finds
no bridge, the panel stays open and says why, offering **Reach further** when it can reach further still, and **Try
again…** to start from another stone. **Bridge it** says, when pointed at, what a Bridge may cost: "about 1¢ to 10¢",
from `GET .../bridge-costs`, or only the cap where the model writing now has no price set. Each step shows what the try
has spent so far, where a price is set. A try that spends its cap with no Bridge asks once: "It needs more thinking to
find this one. Let it spend up to 30¢ more?" **Let it** asks for one more try with the same choices, which ends in a
Bridge or in why there is none; **No** lets it go.

With **My agent** on, [your own agent](explore-with-your-own-agent.md#building-a-bridge) looks for the Bridge instead, here
and for **Try another** and **Reach further** below. Nothing is spent on the in-app model, so there is no cap or one more try, and its
new stones appear on the map without the panel closing. It [writes the Bridge](explore-with-your-own-agent.md#writing-a-bridge) too, with **Write the bridge**: the bar says how that goes, with
**Cancel**, and each stone shows its text as it is written.

With the cursor on a stone of a Bridge not cemented yet, or of a cemented one with stones still Unexplored, a bar at
the bottom right names where it goes from and to, and who asked for it when that wasn't the reader, with buttons below.
Its close button hides it until the cursor leaves that Bridge. **Write the bridge**, filled, explores its Unexplored
stones in turn, each shown as it is written as exploring it would be; the bar stays while it runs, saying "Writing the
bridge…", and goes once nothing is left to write, or stays to say why a stone failed. A second reader, or a reload,
sees it running from the Bridge's `writing`. **Try another** asks for another Bridge in its place, at the same
reach, and **Reach further** at a further one; when that spends its cap, the bar asks the same one question as the
panel. **Remove bridge**, in red at the far end, takes it off the map, puts its
Loose topic back in Build a bridge and leaves the reader on the map at the stone it started from. If removing or
replacing a Bridge would also delete other stones, the bar asks first and shows the total number of stones and
any other Bridges that would go. If another reader explored one of its stones first, the bar stays to say so in the server's
words, keeping only Write the bridge, and the map catches up. A cemented Bridge's bar has only Write the bridge.
Its reach sets how many Hops a Bridge aims for: `close` 1 to 2, `middling` 2 to 4 (the default) and `far` 4 to 6, as
the settings `Bridge:Reach:Close`, `Bridge:Reach:Middling` and `Bridge:Reach:Far` say, such as `2-4`, at most 8. The most is a limit and the least
only an aim: a Loose topic nearer than that gets a shorter Bridge, never one padded with another name for it. The
model thinks harder about a Bridge than about writing: `Bridge:Effort` (`Low`, `Medium`, the default, or `High`) and
`Bridge:MaxOutputTokens` (16,000 by default) set how much. Planning one is a call of its own kind in Costs, `bridge`,
counted at the stone it starts from, and takes one permit of the writing limit. It finishes, and is saved, if the
reader leaves, and gives up after three minutes.

**Write the bridge** explores a Bridge's Unexplored stones in order, from the first to its Loose topic, one at a time,
each written once the one before is. However a stone of a Bridge is explored, through Write the bridge or on its own,
its text knows where it stands: the model is given the Hop into it ("from, label, to"), the Hop out of it and the stone
it leads to, the Loose topic the Bridge ends on with why its maker wanted it, if they said, and the start of the text of
the stone before, when that is explored. It covers the topic in its own right and says how it links the two sides, as a
journey's goal steers the writing ([ADR 0011](adr/0011-a-journey-goal-steers-the-prompts.md)). Writing a stone afresh
keeps it in mind too. Each stone is explored as any Concept is, its costs counted at it as `explore`, and each counts
once against the writing limit. Write the bridge finishes, and is saved, if the reader leaves; a stone written stays
written if a later one fails, and stones explored already are skipped. While it runs, nothing on the Bridge can be
deleted, and the Bridge says `writing`. It is the usual next step on a cemented Bridge with stones still Unexplored.

When the model's Bridge doesn't fit the map (too many Hops, a name used twice, a stone already explored), the server
asks it again, showing it its latest answers and why each didn't fit, until one does or it says there is none. Each try
may spend up to a cap, by the prices set for the model, added up as each call comes back: `Bridge:Cap`, 10¢ by
default, and at most three asks. Once past it, it asks no more, and the first try ends with `capReached`: nothing joins
the map, but what it found is kept, for 30 minutes and for whoever asked, for one more try. That one more try thinks
harder, with `Bridge:MoreEffort` (`High` by default) and `Bridge:MoreMaxOutputTokens` (32,000), from where the first
got to, under `Bridge:MoreCap`, 30¢ by default, and at most two asks. If it finds none either, it says why, and nothing
more is offered. Both count as `bridge` calls in Costs. A cap is in US dollars, above 0 and at most 5. Where no price
is set, only the asks limit a try.

Removing a Bridge takes its stones and everything grown from them off the map, and puts its Loose topic back in the
tray. Deleting any Concept above a Loose topic does the same. A Bridge is cemented once any of its stones, its Loose
topic included, is no longer Unexplored: the server then refuses to replace or remove it, the Owner too, and it goes
only as any branch does, by deleting a Concept on it. Until then the Owner can always remove a Bridge, and whoever
asked for it can while nothing has grown from its stones. A Loose topic in the tray can be deleted
by its maker or the Owner. A journey's file keeps its Loose topics, in the tray or not, and its Bridges; its public
link shows a Bridge's stones only where something explored lies beyond them, and never the tray.

A journey has `looseTopics`, its tray: the Loose topics no Concept points at, oldest first, each with `id`, `name`,
`why`, `reader`, `readerId` and `createdAt`. Empty to those who can only read. It has `bridges` too, each with `id`,
`fromId` (the Concept it starts from), `readerId`, `reader`, `reach`, `createdAt`, `cemented`, true once any of its
stones is no longer Unexplored, `writing`, true while Write the bridge runs for it, and, while it isn't cemented,
`removesConcepts` and `removesBridges`: how many Concepts removing or replacing it deletes, and how many other Bridges go
with it, for a warning before Remove or Try another (both empty once cemented). Removing a Concept takes each Bridge not
yet cemented that ends on what goes, with its stones, and so on. A Bridge ends only on an explored Concept, and exploring
a stone cements its Bridge, so another Bridge goes with one not yet cemented only when it ends on a topic an agent
explored beneath that Bridge's stones. A Concept on a Bridge has
`bridgeId` and `hopLabel` (how the stone before leads to it), and the Loose topic at its end `looseTopicId` too, with
`origin` `Bridge` or `Loose`. Replay's history has `bridged`: each stone, `{ conceptId, bridgeId, at }`, when its Bridge
was made.

| Request | What it does |
| --- | --- |
| `POST /api/journeys/{id}/loose-topics` | `{ name, why?, entry? }`, `entry` being the reply in the Person's own Chat it is kept from, puts a topic in the tray: `201` with it, or `200` with the one of that name already there. `409` with `alreadyOnMap` and `conceptId` when a Concept of that name is explored, `409` with `trayFull` at 50, `400` with `looseTopicInvalid` for a name or reason that isn't one short line. Calls no model. |
| `DELETE /api/journeys/{id}/loose-topics/{looseId}` | Deletes a Loose topic in the tray: `204`. `409` with `looseTopicJoined` once it is on the map, `409` with `bridging` while a Bridge to it is being made, `403` with `ownerOnly` for anyone but its maker and the Owner. |
| `POST /api/journeys/{id}/loose-topics/{looseId}/bridge` | `{ reach?, from?, replacing? }` asks for a Bridge, from the explored Concept `from`, or from where the model picks. Streams `step` lines (`{ text, spent }`, `spent` being what it has cost so far in US dollars), then `bridged` (`{ bridgeId, concepts, replaced, deleted, returned }`: the new Concepts, from the start to the Loose topic, already saved; with `replaced`, `deleted` holds the ids of every Concept that went with the old Bridge, and `returned` the Loose topics among them back in the tray, both empty when nothing was replaced) or `noBridge` (`{ reason }`) or `capReached` (`{ spent, more }`: it spent its cap with no Bridge, and one more try may spend up to `more`), then `done`, or `error`. With `replacing`, the Bridge that ends on this Loose topic now, Try another: the old one goes only once the new one is saved, and `replaced` names it. `409` with `looseTopicJoined` when it is on the map and nothing is replaced, `409` with `bridging` while one is being made, `409` with `alreadyOnMap` and `conceptId`, `400` with `fromInvalid` for a start that isn't explored, `409` with `bridgeCemented` to replace a cemented Bridge, `403` with `ownerOnly` to replace a Bridge that isn't the reader's to remove. |
| `POST /api/journeys/{id}/loose-topics/{looseId}/bridge/more` | One more try, after `capReached`, with the same body: the same events, thinking harder, from where the first try got to, under `Bridge:MoreCap`. If it finds no Bridge it answers `noBridge`, never `capReached`. `409` with `noMoreTry` when nothing is kept: the first try didn't reach its cap, the one more try was used, 30 minutes went by, or someone else asked; the other refusals as for the first. |
| `GET /api/journeys/{id}/bridge-costs` | `{ low, cap, moreCap }` in US dollars, for the estimate beside Bridge it: what a Bridge costs at the low end by the price set for the model writing now (3,000 tokens in, 2,000 out; `null` with no price set), and each try's cap. For those who may add to the journey. |
| `POST /api/journeys/{id}/bridges/{bridgeId}/write` | Write the bridge: explores its Unexplored stones in order. For each, streams `writing` (`{ conceptId }`), then what exploring it streams (`text`, `asset`, `textComplete`, `connected`, or `alreadyOnMap` for a stone whose name is explored elsewhere by then, which stays Unexplored), then `written` (`{ conceptId }`) once it is saved; then `done`, or `error` when a stone fails, the stones before it kept. Just `done` when every stone is explored already. A stone someone else started exploring meanwhile is waited for and skipped. `404` for no such Bridge, `409` with `bridgeWriting` while it runs for that Bridge ("This bridge is being written. Its topics will appear as each is written.") or the reader's own agent is asked to write it, `409` with `conceptBusy` while one of its Unexplored stones is being explored, `429` past the writing limit, one permit for each stone it would write. |
| `DELETE /api/journeys/{id}/bridges/{bridgeId}` | Removes a Bridge: as deleting a Concept answers, with `returned`, the Loose topics back in the tray. `409` with `bridgeCemented` once it is cemented ("This bridge is part of the map now: delete one of its topics to take it away."), for the Owner too; `403` with `ownerOnly`, `409` with `conceptBusy` while any of it is being written, Write the bridge included. |

Deleting a Concept answers with `returned` too. Every change here answers `423` with `locked` while someone else holds
the journey's lock.

### A Bridge between two Concepts

A Bridge may also end on a Concept already explored on the map, as another way between two Concepts than the one the
map shows ([ADR 0020](adr/0020-bridges-between-two-concepts.md)). In the web app it is asked for on Build a bridge's
**Between two** tab, from **Another way to…** in the menu of an explored Concept's card, which starts it there, or from the
tab itself, which starts it at the Concept open. Pick the Concept it ends on, swap the two if it should hang from the
other, and give it a steer if you like. Its stones hang from where it starts, and its last Hop is a Cross-link from the last stone to the
Concept it ends on, so it has at least two Hops. The model is shown the shortest way the map already joins the two,
through Connections and Cross-links, and its stones may not be on it, under any name; nor may they be another Bridge's
stones between the same two Concepts, so a pair may have several Bridges that share no stone. The reader may say, in
one line of at most 80 characters, which way they'd like it to go, and each stone is written knowing it. Reach, caps,
one more try, Write the bridge, cementing and removing work as for a Bridge to a Loose topic. Until it is cemented,
its closing Cross-link is drawn as its last Hop, dotted and labelled, even with Cross-links hidden; then it is a
Cross-link like any other. Deleting the Concept it ends on takes a Bridge that isn't cemented with it, and the question
before deleting says so; a cemented one stays, its stones on the map as any branch, with
`toId` empty. A public link shows it once cemented, as any explored branch, and until then shows neither it nor anything
an agent wrote beneath its stones. In the journey's file it is a Bridge with
`toId` and `why`; the Overview counts it as a pair, from its start to its end.

Such a Bridge has `toId`, the Concept it ends on, `toLabel`, the closing Cross-link's label, and `why`, the steer.

| Request | What it does |
| --- | --- |
| `POST /api/journeys/{id}/bridges` | `{ from, to, reach?, why?, replacing? }` asks for a Bridge from the explored Concept `from` to the explored Concept `to`. Streams as asking for a Bridge to a Loose topic does; `bridged` also has `closing`, the Cross-link from the last stone to `to`. With `replacing`, a Bridge between the same two Concepts, Try another, which keeps its steer when none is given. `400` with `fromInvalid` or `toInvalid` for an end that isn't an explored Concept, or the same one twice, `400` with `whyInvalid` for a steer that isn't one short line, `400` with `reachTooShort` for a reach set to a single Hop at most (its most is kept, never raised), `409` with `bridging` while one is being made between them, and the refusals to replace as for a Loose topic. |
| `POST /api/journeys/{id}/bridges/more` | One more try, after `capReached`, with the same body, as for a Loose topic. |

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

## Preview a journey plan

Add a starting Concept or a picture and enter a Goal. A model with vision can plan from the picture and an optional hint.
Check proposed identifications before approving. Expand **Sources for writing** to change what the writer can consult.
Choose **Plan a journey** to try a grouping or let the model suggest one. **Preview plan** makes a Model Call subject to
the writing limits and Daily cap. Each new preview may cost money. The planning cost shown covers every preview being
compared.

The start counts as one Concept at depth zero. **Children** limits the number of direct Connections from each parent.
Cross-links have a separate limit. A limit left at **Recommended** is for the model to choose, with its reasons. One you
set is kept: a plan that can't fit it says what it needs, and **Use the limits this plan needs** raises them. The limits
are ceilings, so a small subject gets a small map.

**Discovery effort** starts at **Standard**, one planning pass. **Thorough** sends the draft names and the original
settings (including a picture, if supplied) to the model for another look. Allow roughly twice the planning time
and Cost. Switch between **Original** and **Reviewed** to choose what to write. **What changed in review?** compares
names, so renaming also appears as a removal and addition. Review uses model knowledge and cannot verify completeness.
If the second call fails, the first draft is still available. Stopping planning cancels the preview.

**Must include** takes topics the plan has to cover, one on each line. The model can add others, and the preview names any of
yours it left out. The names must match, so "Topology" doesn't count as "General topology". Without a list, only the model
has judged whether the coverage is complete, and it can miss whole areas.

Review the topic tree and open the explanations for grouping, writing suggestions and limitations. Where the subject has
an established list, the plan names it, with how many items it has beside how many the plan covers. Planning uses the model
alone, which names that list from memory and can miss items, so check it.

- **Edit topics** renames, moves, adds and removes topics. Each change is checked at once for missing coverage, names used
  twice and limits, without asking the AI. Removing a topic takes it out of the agreed coverage too.
- **Group the same topics another way** lists other groupings with what each gains and loses. Previewing one keeps the
  same coverage and puts the plans side by side to compare. It asks the AI, so it may cost money.

**Edit settings** returns to the same form. Changing Sources affects writing only. **Return to preview** reopens the plan
without another call while the planning inputs stay the same. Leaving planning mode or reloading discards the preview.

### Write an approved plan

Once there are no missing inventory items or limit conflicts, choose a Section length and review the selected Sources.
The estimate uses the planning model's prices and approximate token counts, shown under **How this is estimated**.
**Find dates for the Timeline** is ticked where the plan says the subject has a history, and the line below says what it
adds. What you choose stays when you edit topics or group them another way.
An unknown price is shown as unknown. **Create and write journey** saves the whole tree and its plan, then asks the
current model to write one Concept at a time using the selected Sources. Writing the plan adds no extra Related Topics.

Once every Concept has been tried, one more Model Call looks at the whole map. It joins the steps of a Sequence, and
adds Cross-links that say something the map doesn't, the most useful first, within the approved limit. One
that would only say that two Concepts differ or are alike is left out. A relationship
that needs explaining is offered as a Concept of its own, for you to add or leave out.

**Progress by Concept** shows what is written, waiting or couldn't be written, and why. A Concept whose Source didn't
answer is written without it and counts as written. It is marked there, with a button to write it again. One failure doesn't stop the
rest. Writing stops when the provider refuses, as when it is out of credit, or after two failures in a row. **Try again**
goes back to what failed, and looks again for the steps of a Sequence not joined yet. The journey is called written only
once the agreed coverage has finished Sections, each Concept has its one-line summary, and a Sequence has every step. A
Connection between two steps joins them, whichever grew from the other. Until then the dialog lists what is missing.
Exploring a planned Concept from the map counts too.

With **Find dates for the Timeline** ticked, the in-app model then reads the finished text, up to eight Concepts at a time,
and gives them Events for [the Timeline](#the-timeline). One last call divides the journey into Eras, if there are enough Events.
It needs no agent, and leaves alone any Concept that has Events already. The journey counts as written without its dates,
and the end says how many Events and Eras there are, and how many Concepts have none. An Event says which model dated it.

If a call for dates fails, the rest goes on, unless two fail in a row. The Concepts it was for are listed at the end.
**Try dates again** reads each in a call of its own, and looks for Eras again if that failed. **Leave undated** ends the plan
without them. While paused, you can also untick the box to end without the rest. What was read is remembered, so ticking it
again reads nothing twice.

**Pause at USD** is optional and can be changed while paused. Before each step, the server checks what the Owner has
already spent on this journey. With a threshold set it also pauses if a previous call has no price. A Concept already
underway and background citation checks can take the total past the threshold. The separate planning call counts toward the
Daily cap but is outside the journey total.

**Pause** or close the dialog to stop after the current step. The server keeps the plan with the journey, so choose
**Resume planned journey** on the start page in any browser to continue. It says "finding dates" when only those are left.
**Go on finding dates** there is for a press of [Find dates](#finding-dates) instead.
Completed Concepts are skipped. **Stop and keep
map** forgets the plan and keeps the journey, which can be explored by hand either way. An export doesn't carry the plan.

## A journey's goal

![The start page with a goal: "Plan a trip to see one erupting safely", under Volcanoes](screenshots/start.webp)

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
| `POST /api/journeys` | `concept`, the name it starts with, is one line of at most 200 characters with no web address, as an import requires. A name such as `Node.js` is fine. `400` with `startNameInvalid` otherwise |
| `PUT /api/journeys/{id}/goal` | `{"goal": "..."}` sets the goal, `{"goal": ""}` or `null` clears it. `204`; `400` with `goalInvalid`; owner only |

A journey, opened, in the library or on its public link, has `goal`, empty for an organic journey.

![Plate tectonics open, with "Goal: Understand why earthquakes happen where they do" under the masthead](screenshots/goal.webp)

In the web app:

- **Start page:** below the starting Concept, fill in the Goal field: "What do you want this journey to
  help you understand?" Left empty in **Explore as I go**, the journey explores organically. Near the end it
  says how many of the 300 characters are left, and it shows the server's message on `goalInvalid`.
- **Map, under the masthead:** "Goal: ..." in a quiet line, at most two lines long, for everyone who can open the
  journey and on its public link. Nothing for an organic journey. A phone leaves it out, having no room beside the menus.
- **Journey menu, on the map, owner only:** Set goal…, or Change goal… when it has one, opening the same line with Save and, when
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

## Films and TV

Under **Use films and TV data**, choose **Start from something in films and TV data**. Type the name of a film,
show, person, genre or studio and press Enter or **Search**. Compare the details of up to six matches or open
their Wikidata records. **Explore** starts a journey from that record using its Wikipedia title when available.
Related Topics can lead straight to other records, such as the film's director.

Everyone shares a limit of 20 searches per minute. If a search fails or finds nothing, you can still type the
name on the New Journey form.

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

On the start page, under **Use my Plex library**, "Titles and summaries only, never what you watched." says what it
reads, as the library is the reader's own. For an admin, a line below it says how it was read, such as "Plex: read 3
libraries, 4,210 items, 2 hours ago", or Plex's problem when it couldn't be, with **Read again**. That shows "Reading…"
until the read is done, and the server's words when it is being read already or was read less than a minute ago.

**Start from something in your Plex library** opens its libraries. Open a library to see its items by title, with
their year and genres, and an artist or a show to see their albums or seasons; the trail above goes back up. Each has
**Explore**, which starts a journey tied to it, and **Open in Plex**. A library cut short says "Only the first 20,000
items were read." Any Source that can be explored, such as code repositories, is offered the same way.

A Plex passage is drawn as a Record: its title and byline, then its lines as a small table, with its summary as
ordinary text below. Its link is always called **Open in Plex**, never its address. Under a Concept's Sources, "Quoted
from a Plex library."

## Agent tokens

Where the server has `Mcp:Enabled` on, an agent such as Claude Code can read your journeys, and build new ones, with an
agent token you make for it: one to read, or one to write too where `Mcp:Write` is on. A token works as you, for 1 to
365 days, and is shown once. It reads all of every journey you can open. What an agent writes is marked with the token's name. The routes, the tools and what the web app shows
are in [Lapillos as an MCP server](mcp-server.md).

In the web app, **Agent tokens** in Menu, You lists your tokens: what each may do, whether it searches your own Sources, until
when it works and when it was last used, with **Revoke**. **Make a token** asks for a name, Read or Read and write (the
second only where the server lets agents write), how many days it works, and, where the server lets agents search Sources, **Search my own Sources**. The
token is then shown once, with Copy, and the `claude mcp add` line that connects Claude Code to this app. In development
the web app passes `/mcp` on to the server, as it does `/api`, so that line works there too. An admin sees in People how
many agent tokens each Person has, and **Revoke their agent tokens**.

What an agent wrote is marked as its own. Each of its Sections starts "Written by" the token's name (with "Ann's
agent" where it isn't yours), and the card's last line names it with the model it said it was. A topic an agent added
carries an **Agent** mark on the map, as a topic you thought of carries Yours. A public link shows these marks without
anyone's name.

An agent's text is part of the journey as any other is: everyone who can open the journey sees it, and anyone with its
public link. An agent is told when a journey it reads is public.

An open journey keeps up with an agent writing to it. While the tab is in view, the page asks the server every 8 seconds
whether the journey changed, and is answered 304 with nothing more while it hasn't. When it has, new topics appear on the
map, and each card whose text is loaded reads it again. A public link doesn't ask. **Export for a repository**, in the
Journey menu beside Export journey, downloads the journey as a file to commit beside the code: its text and its Assets with their files, and
nothing about who read it. An agent's `export_journey` with `forRepository` gives the same file.

## Sharing journeys

![The Share dialog for Coffee, shared with everyone to read and add to, with its public link](screenshots/share.webp)

With sign-in on, the owner of a journey can share it from Share… in its Journey menu: with everyone to read, or with everyone
to read and add to. Everyone means every Person who can sign in, including those invited later. Sharing can be widened
but never narrowed or undone, so Lapillos asks before each step. Under All journeys, Mine lists your own and Shared
with me those others shared, with whose each is; search looks in both. On another Person's journey the Journey menu has no
Share or Delete, and the masthead says whose it is. Shared to read, a journey can be read, its Versions and Replay
seen, but nothing in it can be explored, asked or written again. Only its owner exports it. Shared to add to, it works as
your own, at your own cost. Each Person keeps their own place and Visits in it.

Share… also has a public link: an address anyone can read the journey at, without signing in, to send to someone who
has no sign-in. It shows the whole journey: the map, each Concept's text with every quote, from your own Sources such as
Zotero too, and the files it uses, which can be downloaded. It has nothing that writes and nothing of who read it. What is
added later shows there at once. Before you turn it on, Share… says what would show. To share only part of a journey, make
another one that holds just that. Turn
off… stops the address working for good; turned on again, the link has a new address.

While the public link is on, Share… can also put the journey on the **Public list**, which anyone who visits this
Lapillos sees beside the sign-in, or below it on a phone, and on a page of its own at `/p`. It shows the journey's name,
summary, goal, Subject, dates and how many topics, connections and cross-links it has, never whose it is, and opens it
at an address of its own. From there **All public journeys** leads back. Nothing is listed until its owner chooses so.
**Take it off the list** ends that address and leaves the public link working. Turning the link off or archiving the
journey takes it off too, and undoing either doesn't put it back. While it is listed, everyone who may open the journey
is told: in the library, under the masthead on the map, and on its overview.
See [the Public list](sign-in-and-sharing.md#the-public-list).

![Coffee on its public link: the same card and map, saying "A journey shared by its link, to read", with nothing that writes](screenshots/public.webp)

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

In the web app:

- **Journey menu, on the map:** "Lock for editing", for anyone who may add to the journey while nobody holds the lock, once it
  is shared with everyone to add to, where a lock means something. Its title says "Only you can change it until you
  unlock it. It unlocks by itself after 12 hours without a change." "Unlock" for the lock's holder, and "Unlock…" for
  the owner while someone else holds it, which first asks "Bea is working on this journey. Unlock it anyway?"
- **Masthead:** a padlock and "Locked by Bea until 9:40 PM", in the reader's own clock, while someone else holds the
  lock, with Unlock for the owner; or "Locked by you" with Unlock while the reader does. A phone leaves it out, having no
  room beside the menus, and the card says why it can't be added to.
- **While someone else holds it:** the controls that change the journey are gone, as on a journey shared to read, and
  the card says "Bea locked it for editing, so it can't be added to until it is unlocked." Set goal and deleting a
  Concept go too. Reading, Versions, Replay, the owner's export and the Chat stay.
- **`423 locked` anywhere:** the server's message shows where the request was made, and the journey is loaded again,
  as the lock may have been taken since the page last looked.
- **Loaded again** when the page comes back into view, and when the lock runs out, so a lock taken, renewed or let go
  elsewhere shows.

## People and signing in

![The People page, for an admin: the three People with their roles, and the invites](screenshots/people.webp)

With sign-in on (`SignIn:Mode` of `Access` or `Links`, as in [Sign-in and sharing](sign-in-and-sharing.md)), the app
first asks the server who is signed in. Someone signed out is told to ask an admin for a link; someone Cloudflare Access
let in, but who has no invite, is told which address that is. A setup, invite or sign-in link opens a page that says
what the link is, and nothing happens until its button is pressed.

You, in the Menu, changes the name others see and, with the app's own links, lists the browsers you are signed in on,
to sign out of one or all the others. Sign out is beside it. Admins also have People. **Invite someone…** makes an invite link, as a
reader or an admin, with a note, an address and how many days it works. An open invite can be given a new link, which stops
the old one, or be revoked. Each Person's role is in their row, and the three dots beside it change their name or
address, copy a sign-in link for 24 hours, sign them out everywhere, take away their passkeys or agent tokens, or
remove them. Each Person's row says what their requests have cost this month. A link is shown only once, when made. The only admin can't become a reader or be
removed: Lapillos needs one. Readers don't see AI models or the choice of model, and Costs shows them only their own. With no sign-in, there is only
the owner, so there is no People.

With the app's own links, at an `https://` address or `localhost`, a passkey signs you in again without a link: the
device's fingerprint, face or PIN does it. Just after signing in by a link, Lapillos offers to add one, and You in the
Menu lists your passkeys, with when each was added and last used and whether it is synced to your other devices, to
add, rename or remove them. A passkey can be added only within 10 minutes of signing in. The sign-in page then has
"Sign in with a passkey". People shows how many passkeys each Person has, and an admin can remove them all, for a lost
device.
