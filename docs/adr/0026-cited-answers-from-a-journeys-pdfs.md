# Read a journey's PDF when a reader asks a question of it

Amended by [ADR 0045](0045-a-journey-is-private-or-public.md): nothing in a journey is personal any more, so what is said of
that below is how it was.

Accepted, 25 December 2026, for [issue 60](https://github.com/NitroDevs/lapillos/issues/60). See
[ADR 0003](0003-fetch-sources-before-writing.md), [ADR 0024](0024-diagrams-and-journey-assets.md) and
[Citing a PDF](../using-the-app.md#citing-a-pdf).

A journey can keep a PDF as a Document Asset, and until now nothing read it. A reader should be able to have a question
answered from one, with citations they can check on its pages. A PDF is a file from outside, often private, and the
server may have 512 MB of memory.

## Decided

- **The reader chooses, for one Question.** A Question names up to three of the journey's PDFs. Nothing else is written
  from them: not Explore, Tell me more, a Chat, Related Topics or a Bridge. Supplying one still spends nothing. Whether a
  PDF should suggest Concepts or Bridges is a separate decision.
- **Not a Source a journey uses.** A PDF belongs to a journey, not to the server, so it isn't on the start page or in
  `GET /api/sources`. Its Passages carry the source id `documents`. Whoever may change the journey may ask with it, even
  one who may use no personal Source, because the journey already lets them open the file.
- **Passages with pages.** Each Passage is a piece of one page, about 1,000 characters at most, and its locator is the
  page counted from the first, as a PDF viewer counts. The model is given each PDF's start and the pieces that share most
  words with the question, rare words counting for more. That is no search by meaning, as in
  [ADR 0009](0009-search-by-other-names-before-embeddings.md). Chosen PDFs get half the room for Passages when the journey
  also uses Sources, and all of it when it doesn't.
- **Personal at first.** An answer written from a PDF starts personal, whether or not it cites it and even if the PDF is
  public, and only the journey's owner makes it public. Its Passages stay personal after that: where text is kept back,
  as on a public link, one says neither its words, its page nor which PDF it is from. Text written later at the Concept
  for everyone isn't given a personal answer to go on from, so it can't repeat it. Only the owner can have a topic named
  from one, or from a Chat that was told of one, as the map shows its name and reason. Written afresh, an answer from a PDF is personal again, even once the PDF has gone.
- **Read on request, and not stored.** The text of the last few PDFs stays in memory. The database and the journey file
  need no new version, and a better reader later serves every PDF already kept. Cited Passages are saved with the answer,
  as any are, so they outlive the PDF.
- **PdfPig, in a process of its own.** It is written in C#, needs no native library, and is under the Apache 2.0 licence.
  A PDF can be made to take much time or memory, so the server starts itself again to read one, with no settings or keys,
  a 96 MB .NET heap and at most 40 seconds, one PDF at a time.
- **No text is said, not guessed at.** A scan has pictures of words. The Question is refused before any Model Call, with
  what is wrong, and the PDF stays an Asset. There is no optical character recognition.

## Considered

- **Reading the text when a PDF is supplied, and keeping it.** Quicker for the first question, but it needs a data
  version, spends time on PDFs nobody asks about, and keeps a second copy of private text to protect and delete.
- **Sending the file to the model.** Some providers read PDFs themselves. The server couldn't then say which words an
  answer rests on, and each provider would differ.
- **Public answers from public PDFs.** The owner made the file public, so its words are too. Left out for now: a PDF can be
  made personal again later, and one rule is easier to keep right. It can be loosened without a data version.
- **Letting Chat use a PDF.** Useful, and a likely next step. A Chat sends its material again with each turn, so it needs
  its own answer on cost.

## What it means

- The first question of a PDF waits a second or two while it is read.
- Writing an answer afresh reads the PDFs it cites, not every one that was chosen: only what is cited is saved. One that
  was cited nowhere had nothing the answer used.
- A long PDF is read up to 500 pages or a million characters, and the api says how many pages that was.
- Words are matched, not meaning, so a question in other words than the PDF's may be given only its start and near misses.
  The model is told it has parts, not the whole, and to say when they don't answer.
