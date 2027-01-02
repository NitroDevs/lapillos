# Lapillos

A local, single-user app for exploring topics: the AI writes about a Concept, suggests where it leads,
and the reader branches outward, building a map of everything explored.

## Language

**Knowledge Journey**:
An independent exploration session that begins at one starting Concept and grows into a map of Concepts
joined by Connections and Cross-links.
_Avoid_: Session, project, exploration (as a noun)

**Library**:
All of an Owner's Knowledge Journeys, at `/journeys`, and apart from them those other People shared: browsed by Subject
and age, searched, and, for the Owner, archived or deleted. An archived journey is listed apart, under Archived, and
keeps everything.
_Avoid_: Dashboard

**Subject**:
The broad field a Knowledge Journey belongs to, one of a fixed list. The AI judges it once, from the starting
Concept. Branching into other fields does not change it.
_Avoid_: Topic, category, tag

**Concept**:
A topic on a Knowledge Journey's map. A name appears as an explored Concept at most once per journey:
following a Related Topic whose name is already explored leads to the existing Concept and adds a
Cross-link. The owner can delete a Concept other than the starting one; its branch, everything that grows from it,
goes with it. Two that are the same topic can be merged.
_Avoid_: Node (unless specifically talking about rendering), topic (use Concept unless specifically
referring to a Related Topic before it's explored)

**Section**:
One piece of a Concept's text, written in one go. The first explains the Concept; each "Tell me more" and
each Question adds another. Text that never finished is not a Section and is not kept. Any Section after the first can
be made a Concept of its own, once: it stays in the text, and leads to that Concept from then on.

**Version**:
One whole text of a Concept. Writing the Concept afresh, with the model and Sources of now, makes a new Version of every
Section, in order and under the same headings, and keeps the one before. The reader can bring any Version back; "Tell
me more" and Questions add to whichever is current. Highlights belong to the Version they were made in.
_Avoid_: Revision (Wikipedia's word for an article's version)

**Question**:
What the reader asks about the open Concept. It heads the Section that answers it.

**Chat**:
A conversation beside the map about one Concept, or about the whole journey, private to the Person who has it: each Person
has their own at each Concept, and one about each journey. Unlike a Question, nothing said in it joins a Concept's text,
and it stays out of the journey file, the public link and search. Each of its messages is a Chat Entry, said by the reader
or by the model. A Diagram in a reply can be kept as an Asset of the Concept, or of the Start when the Chat is about the
whole journey, which takes nothing else said with it. A reply about the whole journey may suggest topics, which join the
map only when the reader adds them.

**Journey Link**:
Where a journey was started from: a Concept in another journey, from words in a reply in a Person's Chat there, or from
the Concept itself on the map. It shows only to those who may read both journeys, and stays out of journey files.

**Loose topic**:
A topic a reader names apart from the map, which waits in the tray beside it until a Bridge joins it to the map. It has
no text, and stays its maker's. The tray holds at most 50. Deleting the Concept it became, or anything above it, puts it
back in the tray. It travels in the journey file, but never shows on a public link while it waits.

**Bridge**:
A short chain of new Concepts the model makes, on a reader's ask, from an explored Concept to a Loose topic: one stone
for each Hop but the last, which is the Loose topic itself. Its reach, Close, Middling or Far, sets the most Hops it may
have, and how many it aims for; a nearer Loose topic gets fewer. Removing it takes its stones and everything grown from
them, and puts the Loose topic back in the tray; the Owner may, and whoever asked for it while nothing has grown from
its stones, until it is cemented. A stone named as a Concept explored elsewhere leads to that Concept. A Bridge may
instead end on an explored Concept, as another way between two Concepts than the one the map shows: its last Hop is
then a Cross-link from its last stone to that Concept, it has at least one stone, and it may carry the reader's steer.
_Avoid_: Path, chain, link

**One more try**:
A second try at a Bridge, offered once when the first spent its cap with no Bridge the map could take. It thinks harder,
from what the first found, under a bigger cap of its own; if it finds none either, nothing more is offered.
_Avoid_: Retry, second attempt

**Cemented**:
A Bridge once any of its stones, its Loose topic included, is no longer Unexplored. It is then part of the map: it can't
be replaced by another or removed as a Bridge, by anyone, and goes only as any branch does, by deleting a Concept on it.
Its stones keep their Bridge and Hop labels.

**Write the bridge**:
Exploring a Bridge's Unexplored stones in order, from the first to its Loose topic, each written knowing the stones
either side of it on the Bridge, so that its text says how it links them.

**Hop**:
One step of a Bridge: a Connection whose label reads as a sentence from the stone before to the next, such as "Basalt
cools into columns of Giant's Causeway".

**Highlight**:
Words the reader selects in a Concept's text to make a Concept of. The AI names what they stand for. If the map has
that Concept already, they lead there by a Cross-link. They stay marked in the text, and lead to it from then on. A
Highlight keeps the Person who made it, though not in a journey file, so one that came in a file is nobody's.

**Origin**:
How a Concept came to be on the map: the journey's Start, Suggested by the AI, made by the reader from a Section, a
Highlight or a Chat's reply, a Bridge's stone, a Loose topic at a Bridge's end, or an Agent's. It never changes. The map marks the reader's own as Yours.

**Reader**:
Who made a Concept that is not Suggested: their sign-in email with Access on, otherwise the name in the settings, or
nobody. It never changes, and travels with a shared journey. A Concept also keeps the Person who made it, though not in
a journey file. The map marks a Concept as Yours when that Person is the one reading, or, with no Person kept, when its
Reader is the one reading or nobody, and shows the other Reader's name otherwise.

**Visit**:
One time the reader opened a Concept. Opening the same one again within the hour is the same Visit.

**Replay**:
The map shown again as it grew, one Moment at a time, with where the reader was. It shows explored Concepts, and a Bridge's stones
from when it was made, each in its final place, and changes nothing.

**Moment**:
One step of a Replay: a Concept came to the map, the reader made a Visit, or both at once.

**Timeline**:
A journey seen by when things happened: its Dated Events in the order of time, divided into Eras. A Mermaid one in a
Concept's text is a timeline Diagram.

**Dated Event**:
Something in time that a Concept's text describes, such as a battle, with its date as the Source gives it. An "Event" in
the app. It is cited while the words given for it are in a Passage the Concept cites, and otherwise its writer's claim.
A Person may correct one by hand, and agents then leave it as it is.
_Avoid_: Verified

**Era**:
A named stretch of a journey's time. Eras don't overlap, and aren't the map's branches.

**Owner**:
The Person a Knowledge Journey belongs to. With no sign-in, the one admin made with the database.

**Sharing**:
A journey's choice of private, shared to read, or shared to edit, with every Person, those invited later too. It only
ever widens, and the Owner alone chooses it. Each Person keeps their own Visits and place to pick up again.

**Lock**:
A journey's lock for editing, taken by a Person who may edit it. Until it is unlocked, or runs out after 12 hours, only
they may change what the journey holds, its Owner included. Its holder or its Owner unlocks it.

**Passkey**:
A way for a Person to sign in again on this site without an email or a link, kept by their device or password manager.
Links mode only; a Person still joins by an invite.

**Agent**:
A program outside the app, such as Claude Code, that reads and writes a Person's journeys through `/mcp` with an
Agent token. A Section it writes, and a Concept it adds, are marked as its own, by the token's name. It can also search
the Sources the app holds, such as Plex or a Zotero library, as its Person may, and never gets their setup.
_Avoid_: Bot, client

**Agent token**:
A secret a Person makes for one Agent, to read, or to write too, as them, for 1 to 365 days. It reads personal text
only if made to.
_Avoid_: API key

**Ask**:
Something a Person leaves to their own Agent by pressing it in the app, instead of to the in-app model: Explore, or
Find dates. It waits for an agent, is taken by one, and ends as done, declined, failed, cancelled or expired. Only an
Agent of the Person who asked ever hears of it.
_Avoid_: Task, job, request

**Visibility**:
Whether a Section or a Passage is public or personal. A public link, and an Agent whose token doesn't include personal
text, leave personal text out. Text from a personal Source is personal whatever it says.

**Public link**:
An address that shows a journey's public text to anyone, read-only, with no sign-in and no AI. The Owner turns it on
and off; turning it on again makes a new address. Text from personal Sources is left out.

**Public preview**:
What a Public link shows, and what it leaves out, as its Owner can read it before turning the link on and at any time
after: how much there is, what it quotes, which files it shows and which agents wrote parts of it.
_Avoid_: overview, which is the whole map

**Public list**:
The journeys that anyone who visits can see and open, each put there by its Owner. Only one with a Public link can be
Listed. A Listed journey has an address of its own on the list, which shows what its Public link shows and ends when it
is taken off.
_Avoid_: Catalogue, gallery, directory

**Person**:
Someone who can use the app, an admin or a reader, with a name and, to sign in, an email address. With no sign-in
there is one, the owner. See docs/sign-in-and-sharing.md.
_Avoid_: user, account, member

**Invite**:
A one-time link that makes a Person, with a role. The setup link, printed in the server's log, is the one that makes
the first admin.

**Merge**:
Bringing two Concepts that are the same topic under two names together, for good. The owner chooses which is kept: it takes
in the other's text, links and all that is kept there, and the other's name becomes another name of it, by which the map knows it. **Tie together** then
adds, if the reader asks, a Section on how it bears on the Concepts that merging joined it to.
_Avoid_: Combine, deduplicate

**Exploration Status**:
A Concept's place in its content lifecycle: Unexplored (no text yet) → Loading (text being written) →
Reading (text complete). Its Related Topics arrive shortly after it reaches Reading. A Concept whose
text fails to generate goes back to Unexplored.
_Avoid_: State (use Status)

**Related Topic**:
An Unexplored Concept suggested by the AI from its parent's text. Becomes an ordinary Concept once the
user explores it.

**Connection**:
The parent → child link between two Concepts, recording the path taken to get from one to the other.
Connections always form a tree, which determines the layout of the map.

**Cross-link**:
A labelled relationship between two explored Concepts that are not parent and child. Reads as a
sentence: "from, label, to". Never affects the layout.
_Avoid_: Connection (that is the path taken)

**Source**:
Where a Section's text came from. Every Section is written by the `Model`. In a Knowledge Journey that uses
Wikipedia, or the reader's Zotero library, a Section can also draw on Wikipedia articles or on the library's
references, through the Passages it cites. Each Section records what each Source gave it (its `SourceUse`): off,
cited, nothing suitable, or why it gave nothing (unreachable, too slow, limited).

**Tie**:
What joins a Concept to one item of a Source, such as a project in a repository, an album in a Plex library or a film on
Wikidata, so that it is written from that item. A journey started from an item has its first Concept tied to it, and Related
Topics are tied to items near it that they name. `Anchor` in code.
_Avoid_: Link (an address), Connection

**Default Sources**:
The Sources a Person usually writes from, which the start page ticks for them and a new journey copies when it names
none. Each Person's own; changing them never changes a journey.

**Goal**:
What a Knowledge Journey's owner wants it to help them understand, in one line of their own words, which the AI keeps in
mind as it writes each Section and offers Related Topics. A journey without one explores organically, the default.
_Avoid_: Mode, purpose

**Journey Plan**:
The map a Knowledge Journey is to have, agreed before anything is written: its Concepts and their Connections, the
coverage they must reach and the limits they must fit. The server keeps it with the journey until every part is written.
_Avoid_: Outline, queue, run

**Passage**:
A numbered piece of a Source, such as part of a Wikipedia article or a reference's abstract in Zotero, that the
server fetches and gives the model before it writes. The model cites it by its number, and the server keeps only
numbers it handed out. A Section keeps the Passages it cites, numbered from 1 in each Section, Wikipedia's first. A PDF
kept with the journey gives Passages too, each from one page, for a Question its reader asks of it.
_Avoid_: Snippet

**Reference**:
A paper, book or other item in the reader's Zotero library, known by its citation key, such as smith2024concrete.
Its abstract, and with full text on, parts of its PDF, are Passages. The reader's notes and annotations are never read.
_Avoid_: Item (Zotero's word, which also covers notes and attachments)

**Linked page**:
A web page a reader added to a Concept, by its address. The server reads it again for whatever is written there, and its
parts are Passages. Only its address and title are kept. A journey file can also give one to a Concept not explored yet, as
the example journey does.
_Avoid_: Reference (an item in the reader's Zotero library)

**Asset**:
Material kept with a Knowledge Journey that can support one or more Concepts. A Section can show a freely usable
Wikipedia image and up to three recordings, films or PDFs, of which Lapillos keeps the URLs, authors and licences. A
journey also keeps the images readers and agents supply, files and all, each linked with any of its Concepts by an
Association, and personal until its owner makes one public. [ADR 0024](docs/adr/0024-diagrams-and-journey-assets.md)
describes the rest of supplied and extracted Assets.

**Map Asset**:
A place, a point or an area on the earth kept as an Asset, which opens in Google Maps. The place itself is kept, never a
link to it. The app calls it a place.
_Avoid_: Map alone (the map of Concepts), location

**Diagram**:
A visual explanation defined in a language such as Mermaid. An **Inline Diagram** is written directly in a Section.

**Extraction**:
Keeping existing material from a Section or document as an independent Asset, retaining its origin when known.

**Association**:
A link between an Asset and a Concept it supports in the same Knowledge Journey.
_Avoid_: Connection, Cross-link (both join Concepts)

**Embed**:
A reference within a Section that displays an existing Asset. An Inline Diagram contains its own definition instead.

**Picture**:
An image the reader gives when starting a Knowledge Journey, alone or with a question about it, such as "What flower
is this?". The AI names the starting Concept from it, and the journey goes on as if that name had been typed. The
Picture is transient by default. In either creation mode, the reader may keep a resized copy as a personal
Asset associated with the starting Concept when the journey is created.
_Avoid_: Asset (kept with the journey), upload, photo

**Model Call**:
One call to an AI provider: its provider, model, tokens in and out, and its Cost. A request at a Concept can make
several. Kept when its journey is deleted, so the app's totals still count it.

**Cost**:
What Model Calls cost by the prices set for their models, in US dollars. An estimate: the provider's bill is what
counts.

**Daily cap**:
The Cost at which writing stops for the rest of the day, for the whole app or for each Person. Set by whoever runs the
server, or not at all. The day is in UTC, or in the one time zone they set for everyone.
_Avoid_: budget, quota (the provider's)
