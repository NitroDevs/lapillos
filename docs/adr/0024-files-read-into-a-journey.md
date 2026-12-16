# Files read into a journey (experiment, step 1)

Accepted, 16 December 2026: Sean took every suggested answer in the choices at the end, topics on the map rather than
Loose topics included. Nothing is built until he says so; it will need the next data version's migration and step up
(ADR 0021). Read against `main` at b112e2b,
`concept-bridges` (ADR 0020) and `database-upgrades` (ADR 0021).

A reader adds a file to a Knowledge Journey, a Markdown note, a PDF or an image, and the model reads it and puts new
topics from it on the map, joined to the journey: "kinda like a bridge but starting from an external source" (Sean).
Step 1 is an experiment, for Sean to find out how it should work in practice, so it is small, and off unless
`Files:Enabled` is `true`. File management (a list to rename, move and tidy, storage off the server, more kinds) is
later.

## A word for it

Sean called it an asset, but **Asset** already means a public file that goes with a Wikipedia article's text, kept only
as an address (CONTEXT.md). And **Picture** is an image given to start a journey, looked at and never kept. So this
draft calls it a **File**:

> **File**: A file a reader adds to a Knowledge Journey, Markdown or plain text, a PDF or an image, which the model reads
> to put new topics on the map. The server keeps it, and the text it read from it, for that journey alone. Its text is
> personal. _Avoid_: Asset (a Source's public file, never kept), Picture (starts a journey, never kept), upload,
> attachment.

The topics it adds have the Origin **File**. (Choice 1.)

## What happens

1. **The reader adds a File at an explored Concept**, the open one by default, from Build (beside Build a bridge). They
   may add one line on what they want from it, such as "the parts about pricing", kept as the File's `Why`, as a Loose
   topic's reason is.
2. **The server checks it and keeps it** (below), and reads its text: Markdown and plain text as they are, a PDF's
   text layer, and no text from an image.
3. **One planning call.** The model is given what a Bridge's planning call is given (the explored map, numbered and
   fenced, the Concept it hangs from, the goal), the `Why`, and the File: its text cut into numbered pieces of about
   1,000 characters, as a Zotero PDF's text is cut, up to `Files:ReadCharacters` (40,000 by default), fenced as
   material; or, for an image, the image itself, through the Picture seam that starting from a picture uses
   (`ILanguageModel.GetJsonAsync` with a `Picture`). It returns JSON: a summary of the File in at most 160 characters,
   and 3 to 8 topics, each with a name, a label that reads "parent, label, topic" as a Hop's does, at most 7 words on
   why it is worth a look, its parent (the Concept it hangs from, or another of the new topics, so at most two deep),
   and, for text, the numbers of the pieces it rests on. Or no topics, with its reason.
4. **The server checks it, then saves it straight onto the map**, Unexplored, with no preview, as a Bridge is: names
   within `MapLimits` (one line, 60 characters, no web address), labels within a Cross-link's 60, no two the same, none
   the hanging Concept's name, parents only those offered, and piece numbers only those handed out (the rest dropped,
   as citations are). A topic named as a Concept already explored becomes a Cross-link from its parent to that
   Concept, as a Related Topic does, since a File's topics are not a chain a Cross-link could cut. Unexplored topics cost
   nothing to throw away, and removing a File does a preview's job.
5. **Writing a File's topic draws on the File.** Exploring it gives the model, as Passages to cite, the pieces the plan
   named for it, then the File's pieces that best match its name and other names (the scoring Zotero's full text uses,
   ADR 0009), within the Passages' share of the budget, beside the journey's other Sources. Tell me more and Questions
   at that topic draw on the File the same way. An image has no text to cite: its topics are told the File's summary,
   marked as the model's own description, as a stone is told its neighbours (ADR 0016), and are written from the model
   and the journey's Sources.

There is no cap-and-retry loop in step 1: one call, within `Files:Cap` (10¢), thinking as every call usually does
(Low, 8,000 tokens). Reading a File is extraction, not a search for a way between two things, as a Bridge is. If the
answer can't be used, the reader asks again. (Choice 10.)

## The File as a Source

The pieces are Passages of a Source built in like any other (ADR 0004), id `files`, named **Your files**:
`DataKind.Personal`, `ToModel.Text`, `SourceHosting.Anywhere`, presentation `Prose`, roles `[Complements]`. It needs
nothing from outside, so its wait is short and it can't be unreachable. Each Passage keeps the File's id as its
`ItemKey`, the File's name as its `Title`, and, for a PDF, its pages as its `Locator` ("pp. 4-5"). Its link is the
File itself, `/api/journeys/{id}/files/{fileId}`, for those who may read the journey; never on a public link.

The Source is given the journey's File through the Concept: `SourceQuery` gains the Concept's `FileId`, and the
Source reads only that File. So in step 1 a File speaks only for its own topics, not for every Concept on the journey.
(Choice 8.)

## Kinds, and how each is read

| Kind | Taken when | Read as | Most |
| --- | --- | --- | --- |
| Markdown, plain text | `.md`, `.markdown` or `.txt`, valid UTF-8 (a strict decoder), no NUL bytes | Its text, as it is. Links and images in it are words, as in any Passage | 1 MB |
| PDF | Starts `%PDF-` in its first 1,024 bytes | The text layer of up to `Files:MostPages` pages (100), with PdfPig. No password, no OCR | 10 MB |
| Image | JPEG, PNG, WebP or GIF, by its first bytes, as a Picture is | Looked at by the model in the planning call, never as text | 5 MB, as a Picture |

The type is decided by the file's first bytes and its checks, never by what the browser says it is or its name. Not
taken in step 1: Word, HTML, SVG (it can carry script), audio, video, archives. The web app shrinks an image before
sending it, as it does a Picture, which also drops its EXIF data, such as where a photo was taken. (Choice 2.)

**PDFs need a reader, and .NET has none.** The suggestion is **PdfPig** (`PdfPig` on NuGet, 0.1.16, 22 August 2026,
Apache-2.0, all managed code, no other packages on .NET 8 and later), under the package rules: exact version, at least
7 days old, lock file. It is the one new dependency this needs. The other way is to send the PDF to the provider, which
all three read (Gemini, Anthropic and OpenAI take a PDF as content); that needs no package, but the server would have no
text of its own to cut into Passages, so a topic's text couldn't cite the File, against ADR 0003. (Choice 3.)

A PDF with fewer than 200 characters of text in it is refused as "no text to read, perhaps a scan", rather than sent to
the model as images.

## Where the File is kept

- **The original, on the data disk**, in `Files:Folder` (by default `files` beside the database, so `/data/files` on
  Fly), as `{journeyId}/{fileId}`, with no extension and never the reader's file name. It is kept so that the reader can
  open it again, an image can show beside its topics, and a later step can read it again with a better prompt.
- **Its text, in the database**, in the File's row, up to 500,000 characters; the planning call reads the first
  `Files:ReadCharacters`. A longer File's topics come from its start in step 1, and the reader is told so.
- **Limits**: `Files:MaxBytes` 10 MB a File (the kinds above have their own), `Files:PerJourney` 20, and
  `Files:MaxTotalBytes` 250 MB for the whole app, counted from the rows. The disk on Fly is 1 GB, shared with the
  database and the copies an upgrade keeps (ADR 0021), which are a few megabytes each today.
- **Not in the daily copies.** [Copies of the database](../backups.md) copy the database alone, so the text read from
  every File, and every Passage cited from one, is copied, but the originals are only in Fly's 5-day snapshots. Moving
  them to the same R2 bucket, with `StorageBucket` (which would gain a get), is file management's first step, not
  this one's. (Choice 6.)
- **Deleted with its journey**, and when the File is removed (below).

## Who, and when

- Off unless `Files:Enabled`. With it on, in step 1 only an **admin** may add a File, to a journey they may edit and
  that no one else has locked; anyone who may read the journey sees its topics and may open the File. (Choice 5.)
- Reading a File takes one permit of the writing limit, as a Bridge's planning does, and its calls are counted as the
  kind `file`, at the Concept it hangs from.
- **Removing a File** is the Owner's, and its adder's. It deletes the original, its text, and its topics that are still
  Unexplored with nothing grown from them. A topic already explored stays, with the Passages its Sections cite (each
  keeps its own copy of the text), and its `FileId` is emptied. (Choice 11.)

## Visibility, public links and exports

- **A File's text is personal**, as any personal Source's is. A Passage from it never shows its text on a public link,
  and an agent sees it only with a token that includes personal text.
- **A Section that cites a File starts personal**, so a public link leaves it out until the Owner makes it public. A
  File may be private in ways the Section's own words repeat; today a Section that cites Zotero starts public, and
  this is stricter. (Choice 7.)
- **A File's Unexplored topics stay off a public link**, as an uncemented Bridge's stones do, since their names alone
  can tell what a private File holds. Once explored, a topic shows as any Concept does.
- **The original is never served on a public link**, to an agent, or in a journey file.
- **The journey file** carries a File's topics with the Origin `file`, and their Passages as personal Source text,
  under the export's choice to include personal text. It carries no File: an imported journey has the topics and
  their citations, and no File to read again. (Choice 9.)

## Safety

- **Untrusted text.** A File's text reaches the model as Passages do, fenced and marked as material, never
  instructions, and the model has no tools. The worst a File can do is slant its topics and their text, as a page can.
  What reaches the map is checked as a Bridge's answer is.
- **Size and type** are checked on the server, as above. The request is `multipart/form-data` with a
  `RequestSizeLimit` of `Files:MaxBytes` plus a margin, written to a temporary file in `Files:Folder`, hashed, checked,
  then moved into place; a refused file is deleted at once. The cross-site request check applies as to every write.
- **Parsing a PDF** runs in the server's process, so a crafted PDF could spend its CPU or memory. Step 1 bounds it:
  10 MB, 100 pages, 20 seconds under a cancellation token checked page by page, one PDF read at a time, and any error
  from PdfPig is "couldn't read this PDF". PdfPig is managed code, so a bad PDF can throw but not run code.
- **Serving it back**: `GET /api/journeys/{id}/files/{fileId}`, to People who may read the journey, with the media type
  its check found, `X-Content-Type-Options: nosniff`, and `Content-Disposition: attachment` for PDFs and text, so the
  browser downloads them rather than open them in the app's origin. Images show inline. Nothing in a File is ever run.
- **The provider sees it.** A File's text, or the image, goes to the AI provider, as a personal Source's text does. The
  web app says so where the File is added.

## Where it goes

- **One migration, at the next data version when it merges** (version 30 if Concept-to-Concept Bridges, 29, merges
  first), with its step up, as ADR 0021 asks: a table **Files** (`Id`, `JourneyId` cascading, `PersonId`, `Reader`,
  `HangsFromId` the Concept it was added at, `SetNull`, `Name` the reader's file name for display, at most 200
  characters, `Kind`, `MediaType`, `Size`, `Sha256`, `Why`, `Summary`, `Text`, `Pages`, `AddedAt`) and two columns on
  **Concepts**: `FileId` (`SetNull`) and `FilePieces`, the pieces the plan named, such as `3,4,9`. `ConceptOrigin`
  gains `File`. The step creates the table and columns with EF Core's SQL and moves no data. docs/database-versions.md,
  `DataVersion.Current`, the export test's version in src/web/e2e/journeys.spec.ts, and docs/journey.schema.json
  (`LAPILLOS_WRITE_SCHEMA=1`, for the Origin `file`) move with it.
- **The API.** `POST /api/journeys/{id}/files` (form fields `file`, `from`, `why`), streaming the events a Bridge
  streams: steps, `added` (the File and its topics' ids), `noTopics` with the model's reason, `done` or `error`.
  Refusals: `filesOff`, `fileTooBig`, `fileKind`, `fileUnreadable`, `filesFull` (the journey's 20 or the app's 250 MB),
  `noPictures` (the model chosen can't look at images), and `fromInvalid`, the lock's and the writing limit's refusals as
  now. `GET /api/journeys/{id}/files` lists them; `GET .../files/{fileId}` is the original; `DELETE .../files/{fileId}`
  removes it. The journey's view gives each Concept its `fileId`.
- **Settings**: `Files:Enabled` (false), `Files:Folder`, `Files:MaxBytes`, `Files:PerJourney`, `Files:MaxTotalBytes`,
  `Files:ReadCharacters`, `Files:MostPages`, `Files:Topics` (`3-8`), `Files:Cap`. The server won't start with any it
  can't use.
- **Costs.** `kinds` gains `file`, shown as "Files".
- **The MCP server.** `get_journey` shows the Origin `file`. Agents don't add Files in step 1.
- **The map (Claude Code's side).** Add a file in Build, a picker, the optional line, progress as a Bridge's, the
  File's topics marked as from it, the File's name and, for an image, the image, at the Concept it hangs from, and
  Remove this file.

## Considered

- **A Bridge with a File at its far end.** A Bridge is a chain to one topic; a File gives several, side by side. It
  would keep Bridge's words (stones, cemented) for something that isn't one. The planning call and the checks are
  borrowed instead.
- **Topics into the tray as Loose topics.** No new map logic: the reader would bridge to each. But every topic would
  cost a Bridge to join the map, and the File would be forgotten by the time it was written from. A later step could
  offer it as "Add to the tray" beside "Add to the map".
- **The provider reads the PDF.** No package, but no Passages, so no citations (above).
- **Keeping the original in the database.** One place to back up, but it grows the database, its daily copy, and every
  copy an upgrade keeps on a 1 GB disk.
- **R2 from the start.** Off the disk and backed up, but it makes the experiment depend on a bucket that hasn't been
  tried against R2 yet (docs/backups.md). Step 2.
- **No original kept at all, as a Picture.** Simplest, but an image's topics would have nothing to show, and nothing
  could be read again with a better prompt, which is what an experiment needs.

## Later (file management and beyond)

The Files of a journey listed and renamed; reading a File again; Files that speak for every Concept on a journey (a
"Your files" Source ticked per journey); starting a journey from a File, as from a Picture; originals in R2 and in a
journey file; more kinds (Word, web pages, audio with a transcript); OCR for scans; agents adding Files.

## Choices settled

Sean, 16 December 2026, took the suggested answer, given first, in each.

1. **The word.** Suggested: File, since Asset already means Wikipedia's public files. Or: Document, Attachment.
2. **Kinds in step 1.** Suggested: Markdown and plain text, PDFs with a text layer, and images. Or: text and Markdown
   alone first, no new package.
3. **Reading PDFs.** Suggested: PdfPig, the one new dependency, so the File can be cited. Or: send PDFs to the provider
   and give up citations for them.
4. **Where the topics go.** Suggested: on the map, 3 to 8, hanging from the Concept the File was added at (the open
   one by default), at most two deep. Or: into the tray as Loose topics.
5. **Who may add a File.** Suggested: admins only while it is an experiment. Or: anyone who may edit the journey.
6. **Where the original is kept.** Suggested: the data disk, 10 MB a File, 20 a journey, 250 MB in all, and not in the
   daily copies. Or: R2 now.
7. **Visibility.** Suggested: a File's text personal; a Section citing it starts personal; its Unexplored topics off
   public links; the original never public. Or: as Zotero now, Sections start public.
8. **Which Concepts draw on a File.** Suggested: only its own topics, and Tell me more and Questions at them. Or: every
   Concept on the journey, as a ticked Source.
9. **Journey files.** Suggested: the topics travel with the Origin `file` and their Passages under the personal-text
   choice; the File doesn't. Or: they travel as Suggested topics, and the schema stays as it is.
10. **Cost.** Suggested: one planning call within 10¢, at usual thinking, no one more try, counted as `file`. Or: the
    Bridge's loop of three asks and one more try.
11. **Removing a File.** Suggested: the Owner's and its adder's; it takes its Unexplored topics with nothing grown from
    them, and explored ones stay with their citations. Or: explored topics go too.
