# Sources

A journey can be written from the model alone, or also from any of the Sources the server can read: Wikipedia, your
Zotero library and Kentico's documentation. The start page offers each Source the server can read, and a journey keeps
the choice it started with.

## How Sources fit together

Every Source is a class in the server that implements `ISource` in `src/Lapillos/Sources.cs`, with a manifest that
says what it is: its id (such as `wikipedia`), its name, what it gives the model, the hosts its links and media may be
on, whether its text is public or the reader's own, a credit line, how long the server waits for it and how many
questions it may be asked at once. A Source that reads another service through MCP is still one of these classes: the
server is the MCP client, and checks everything that comes back as it checks any other Source. `GET /api/sources` lists
the Sources this server can read, from their manifests.

Before each piece of text, the server asks every Source the journey uses at once, and gives each an equal share of
about 24,000 characters. Their passages share one set of numbers, in the order of the list above. A link is shown only
when the server builds it from what it stored, on a host the Source's manifest names, never as the Source sent it.

An export always names each passage's Source. Whoever exports chooses whether text from the reader's own Sources (today
Zotero) goes in the file: `GET /api/journeys/{id}/export?personalText=false` leaves that text out and marks each such
passage `textKeptBack`, and the file still imports. Public Sources' text is always kept.

## Wikipedia

Tick **Use Wikipedia** when starting a journey to have its text written from Wikipedia. It is off by default. Before
each piece of text, the server searches English Wikipedia for the Concept, leaves out disambiguation pages, and gives
the model the best match's article in short numbered passages, with the next two matches' introductions, about 12,000
characters at most. The model cites a passage by its number, and the server removes any number it did not hand out.
Select a number to see the part of the passage closest to the sentence. That part is picked by shared words, in the
browser, so it can miss: the whole passage is under Sources, below the text, with every article cited, its address, and
a link to it as it was read. The last line says what was really used.

If Wikipedia has not answered within 3 seconds, the text is written from the model alone. The last line then says why:
it took too long, couldn't be reached, or asked the app to slow down. The server's log has the details. Wikipedia is
asked one question at a time, at en.wikipedia.org only, as Wikimedia asks. It also asks clients to say who they are:
the app sends `Lapillos/0.1 (+contact)`, with the contact from `Wikipedia:Contact` in `src/Lapillos/appsettings.json`,
the project page by default. Clients that don't identify themselves are allowed far fewer requests.

The card also shows the article's main image, if it has one that may be used freely and the text cites the article,
with its author and licence, and a link to its page. The app keeps only the image's address: your browser loads it
from Wikimedia each time you open the card.

Passages are Wikipedia's text, under CC BY-SA 4.0. The model is asked to put them in its own words, and each passage
shown links to its article.

## Zotero

A journey can also be written from your own Zotero library: the papers and books you have collected, read through
[Zotero's Web API](https://www.zotero.org/support/dev/web_api/v3/start). It is off until you set a library and a key.
Then the start page offers **Use my Zotero library**, beside Use Wikipedia.

Before each piece of text, the server searches the library for the Concept, as Zotero's own search box does in
"Everything" mode. When the whole name finds nothing, it searches for a few of the name's words, each on its own, such
as "predictive" and "churn" for "Predictive churn modeling". Zotero lists matches with the last changed first, as it
has no order by relevance, so the server ranks them itself: by the words of the Concept and your question in each
reference's title, abstract and tags, rarer words counting for more. It gives the model the best three's abstracts,
each as a numbered passage.

With both Sources on, Wikipedia's passages come first and the library's follow, in one set of numbers. A citation of a
reference shows its title, its authors and year, such as "Smith and Jones, 2024", and its citation key, so that you
can find it in Zotero or cite it in LaTeX. References have no links. Notes and annotations are never read, and nothing
is ever written to the library.

### Setting it up

The library is read online, so it has to be synced to zotero.org (Zotero's Sync settings, with "Sync full-text
content" on if you want full text):

1. Create a key at https://www.zotero.org/settings/keys/new. Give it **Allow library access** only. Leave notes access
   and write access off. For a group library, give it read access to that group.
2. That page shows **Your user ID for use in API calls**. It is a number, not your user name. For a group, the number
   is in the group's address on zotero.org.
3. Save both:

   ```powershell
   dotnet user-secrets set "Zotero:Library" "users/1234567" --id lapillos
   dotnet user-secrets set "Zotero:ApiKey" (Read-Host "Zotero key" -MaskInput) --id lapillos
   ```

For a group, the library is `groups/<group ID>`. In Docker, set `Zotero__Library` and `Zotero__ApiKey` in `.env`. The
server won't start if only one of them is set, or if the library isn't `users/<number>` or `groups/<number>`. The key
stays on the server: no page shows it, and it is never sent to the model.

### Citation keys

Zotero 8 keeps a citation key in a field of its own, and Better BibTeX fills it in. With an older Zotero, pin keys in
Better BibTeX, which writes them in Extra as `Citation Key: smith2024concrete`, and Lapillos reads them from there. A
reference without a key is still used, and shown without one.

### Full text

`Zotero:FullText` set to `true` also sends the model up to three short parts of each reference's text, as Zotero
indexed it, picked by the words they share with the Concept and your question. The text is the reference's PDF or,
when it has none, the web page saved with it, as the Zotero Connector saves one. A saved web page usually has no
abstract, only the page's one-line description, so its parts are given in place of that, shown as "Web page", and the
page can be cited. With full text off, a web page is used only through its description, and one without a description
is left out. It is off by default, because a paper's or a page's text is rarely openly licensed and goes to the AI
provider. Turn it on only for what you may share that way.

As with Wikipedia, if the library has not answered within 3 seconds the text is written without it, and the last line
says why. Zotero is asked at most four questions at once, and when it says to wait, the server waits.

## Kentico documentation

A journey can also be written from Kentico's documentation and guides for Xperience by Kentico, read through Kentico's
public docs MCP server at `https://docs.kentico.com/mcp`. It is off by default. Turn it on with
`Sources:KenticoDocs:Enabled` set to `true` (in Docker, `Sources__KenticoDocs__Enabled=true` in `.env`), and the start
page offers it as **Kentico documentation**. It needs no key.

Before each piece of text, the server calls the server's `kentico_docs_search` tool with the Concept, and the reader's
question when there is one, and gives the model up to six results, each a numbered passage of at most 4,000 characters,
about 12,000 characters in all. No other tool is ever called. A result is kept only when its address is a page on
`docs.kentico.com`, and a citation links to that page. The server follows no redirects and refuses an answer over 2 MB.
If the documentation has not answered within 3 seconds, the text is written without it, and the last line says why, as
with Wikipedia. It is asked at most four questions at once.

The documentation is Kentico's public text, so it always goes into exports. `Sources:KenticoDocs:Scripted` set to
`true` gives two made-up pages for every Concept instead, for trying and testing without going online.

To check it against the live server: set `Sources:KenticoDocs:Enabled` to `true`, start the server, start a journey on
a Concept such as "Content hub" with Kentico documentation ticked, and see that the text cites pages on
docs.kentico.com and that the last line says the documentation was used, not that it took too long or couldn't be
reached. The server's log has the details of any failure.
