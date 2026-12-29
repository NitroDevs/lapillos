# Check that a Passage supports its sentence, after the text is saved

Proposed, 25 December 2026, for [issue 154](https://github.com/NitroDevs/lapillos/issues/154). Built, and off until it is
turned on. See [ADR 0003](0003-fetch-sources-before-writing.md), [ADR 0026](0026-cited-answers-from-a-journeys-pdfs.md) and
[Checking citations](../using-the-app.md#checking-citations).

The server removes a citation whose number it never handed out, so every citation names a Passage the model was given.
Nothing checked that the Passage says what the sentence before it says. A reader who trusts the small number, and doesn't
open it, can be misled by one that only shares the sentence's subject.

## Decided

- **One call for each Section, after its text is saved.** The model is given the text with its citations numbered one by one,
  and the Passages they name. For each citation it gives an exact quote that supports the sentence, or none. The server
  checks that the quote is in that Passage, and takes out the citations that have none.
- **The server only checks the quote.** Whether it supports the sentence is the model's judgement, so what passes is still
  "cited", never "verified", in the app, the api and the logs.
- **The model that wrote it checks it.** Its key, price and terms are settled already, and a Passage from the reader's own
  library, or a PDF, goes to no provider that hasn't had it.
- **Off by default**, with the setting `Citations:Check`, as the daily cap is. It is a third paid call for each Concept, and
  found little to take out when it was [tried](#tried-with-a-real-model).
- **Every Section the app writes**: Explore, Tell me more, Questions, answers from PDFs, text written afresh and Write the
  bridge. Not a Chat's replies, which send so much with each turn already, nor what an agent writes over MCP.
- **Nothing waits for it.** The Concept is free, and the stream has ended or goes on, while it runs in the background. An open
  map asks every 8 seconds whether the journey changed, and reads its text again when it has, so a number that fails goes
  from the page a few seconds after the text. The stream has no event for it: the web app passes over one it doesn't know
  only since #158, so a page open from before that would take it for another.
- **Only what was judged goes.** A citation the model gave no answer for stays. When the call fails, is refused, is cut short,
  runs past a minute, can't be read, is stopped by a restart or would come after the day's cap, every citation stays.
- **A Section is then as if it had never cited the Passage.** The Passage goes, its Source is `NothingSuitable` when none of
  its others is cited, and so does a picture or recording of an item no longer cited. An answer from a PDF stays known as one,
  and personal. No Version is made, since the words are the same.
- **Merging Concepts doesn't escape it.** Text moved to another Concept while it was checked (ADR 0031) is put right there, under
  the heading it was given. What the model writes after a merge, one text or a Section on what is joined, is checked as any other.
- **Nothing new is stored.** Quotes are used once, never saved or logged, so the database and journey file keep their version.
  The cost is counted with the kind of writing it checked: a kind of its own would be a value that an earlier build, going
  back to it, couldn't read.

## Considered

- **Checking before the text is shown**, so that no number ever goes. The text would wait several seconds, and the reader
  sees it streaming.
- **Keeping the quote with the citation**, so that the note can show the very words. Useful, and the likely next step. It needs
  a data version, and quotes of personal Passages kept back wherever the Passages are.
- **Marking a failed citation instead of removing it.** A number that says "this may be wrong" asks the reader to do the
  checking, and the sentence without one already reads as the model's own.
- **A cheaper model to check with.** It would cost a fraction. It needs settings, a key check and a price of its own, and a
  Passage may go to another provider. Better once it is known how well the same model judges.
- **One call for each Passage**, so that none can speak for another's citations. It would send the text and the rules again
  each time.

## Tried with a real model

On 27 December 2026, with `gpt-6.2-sol` and Wikipedia:

- **As written**, 10 Concepts, each explored and then told more of: 172 citations, of which one was taken out. Its Passage
  gave the film's year but not the cut that the sentence was about. The citations of three Concepts were read against their
  Passages, and all were fair.
- **With errors put in**, 14 facts changed and 8 citations pointed at another Passage: 21 of the 22 were taken out. The one
  missed was a photographer whom the Passages call a graphic artist. One true citation went too.
- **Cost**: 1.1 cents for an explored Concept, which cost 1.3 without it, and 0.5 for Tell me more.

So it works, and with this model and Source there is little for it to do. Other models, Sources and longer Passages weren't
tried.

## What it means

- A Passage is untrusted, and may be written to vouch for itself. The rules say to ignore that, it can't close the tags around
  it, and a "yes" without a quote counts for nothing. A Passage that fools the model can keep its own number, as it would with
  no check, or cost another its own. It can't add a citation or change a word.
- A true citation can be lost, where the model misses the support or copies the quote wrongly. Letters and digits alone are
  compared, so changed punctuation doesn't count. The log says how many went for each reason.
- [A Bridge's Hops](../ideas.md#a-loose-topic-bridged-to-the-map) can be checked the same way: `CitationCheck.IsIn` is the
  quote's test, whatever the sentence is.
