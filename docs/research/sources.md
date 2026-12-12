# Sources beyond the model

Research, 12 December 2026. No application code was written and no OpenAI calls were made. Facts carry links.
Anything marked **Estimate** or **Judgement** is mine.

## Verdict

**Viable. Build Wikipedia first, fetched by our own server before the model writes.** Each passage we fetch gets
a number, the model cites those numbers, and the server accepts only numbers it handed out. The app can then show
the exact passage behind a citation, which the model's memory never could.

Add your own Zotero library second. It reuses the same numbered passages, and it turns Lapillos into a research tool:
journeys can draw on papers you chose, and cite them with your Better BibTeX keys. OpenAI's web search, limited to
a short list of trusted sites, comes after that. Skip video transcripts, Openverse and
fetching arbitrary URLs.

| Rank | Source | Value | Effort | Recommendation |
|---|---|---|---|---|
| 1 | Wikipedia text | High: broad, citable, free | Medium | **First slice** |
| 2 | Your Zotero library, with Better BibTeX keys | High for research | Medium, after 1 | Second |
| 3 | The cited Wikipedia article's lead image | Medium to high | Small, after 1 | Alongside 2 |
| 4 | Trusted sites, through OpenAI web search | High where Wikipedia is thin | Medium | After a timing test |
| 5 | YouTube: a plain "Search YouTube" link | Low to medium | Very small | Any time |
| 6 | YouTube: found and played in the app | Medium | Medium to large | Wait until the link proves popular |
| n/a | Openverse, transcripts, arbitrary URLs | Low, or not permitted | n/a | Skip |

## First slice

Wikipedia text only, for both Explore and "Tell me more":

1. A **Use Wikipedia** switch when starting a Knowledge Journey, off by default.
2. The server searches for the Concept, drops disambiguation pages, and takes the top three introductions plus
   the body of the best match, capped at about 12,000 characters.
3. The model writes from numbered passages and marks the sentences that rely on them.
4. The server removes any number it did not issue. Selecting a number shows the passage, article and link.
5. The label under the text says what was really used.
6. Links in the rendered markdown are locked down first (see [Defences](#defences-most-valuable-first)).

If Wikipedia has not answered in 1.5 seconds, write from the model and say so.

**Test before going further:** 20 Concepts, including ambiguous and obscure names. Continue if text starts within
3.5 seconds and at least 9 in 10 citations, checked by hand, support their sentence.

## Grounding the text

| | Today | Wikipedia, fetched by us | OpenAI web search, trusted sites |
|---|---|---|---|
| Text starts | 2 s | **About 2.5 to 3 s** (estimate) | About 5 to 10 s (weak estimate) |
| Cost per Concept | About 1.3¢ (estimate) | **About 2.1¢**, or 3.6¢ with a citation check | About 4 to 5¢ with one search |
| 100 Concepts | $1.30 | $2.10 to $3.60 | $4 to $5 |
| We hold the passage behind a citation | No | **Yes** | Not documented: citations give URL, title and position |
| Who reads untrusted pages | Nobody | The writing call, with no tools | The writing call, with a search tool |
| Coverage | Model knowledge | Wikipedia | Any site on the list that OpenAI can search |

**How the estimates work.** gpt-6.2-sol costs [$2 per million input tokens and $10 per million
output](https://developers.openai.com/api/docs/pricing). Today I assume about 1,350 tokens in and 1,000 out across
both calls, including some reasoning. Wikipedia adds about 4,000 input tokens (0.8¢). Web search costs [$10 per
1,000 calls plus the retrieved text at model rates](https://developers.openai.com/api/docs/pricing). I assumed
8,000 retrieved tokens, so one search adds about 2.6¢ before any extra reasoning. Replace these with real usage
figures.

**How the delays work.** In a handful of live requests, Wikipedia search took 0.36 to 0.61 seconds and one full
article 0.14 seconds. I found no official timing for web search, only [third-party tests of 9 to 16
seconds](https://rhyannonjoy.github.io/agent-ecosystem-testing/docs/open-ai-web-search-tool/open-ai-web-search-test-raw-findings),
apparently on an older model.

### What OpenAI's web search offers

- It allows [up to 100 allowed domains, subdomains included](https://developers.openai.com/api/docs/guides/tools-web-search).
- [gpt-6.2-sol supports web search, streaming and structured output](https://developers.openai.com/api/docs/models/gpt-6.2-sol.md).
- The installed .NET SDK, 2.15.0, has typed support for allowed domains, citations as they stream, the URLs
  consulted, and a cap on tool calls. I confirmed this by inspecting the package. Blocked domains and the
  cache-only option have no typed property.
- Cache-only mode (`external_web_access: false`) [avoids live page fetches](https://developers.openai.com/api/docs/guides/tools-web-search).
  Start with it.
- OpenAI requires web citations to be [prominent, clickable links](https://developers.openai.com/api/docs/guides/tools-web-search).
- **Do not combine it with structured output.** Developers report that [citations come back
  empty](https://community.openai.com/t/structured-output-breaks-annotation/1365140). Those reports are from 2025
  and I could not check gpt-6.2-sol. The app's existing split into two calls already avoids the problem.

## Each source

### Wikipedia

**Suitability.** I tried six searches. Five put a sensible article first. "Mercury" returned its disambiguation
page first, then the planet and the element. "Pozzolanic reaction" correctly found "Pozzolanic activity", but that
introduction was only 482 characters, so introductions alone are not enough.

**Access.** Use the Action API (`/w/api.php`) for search and plain text.

- Limits are [200 requests a minute with a compliant User-Agent, and 10 for unidentified
  clients](https://www.mediawiki.org/wiki/Wikimedia_APIs/Rate_limits). They are new this year and may change.
- A compliant User-Agent [identifies the client and gives a contact](https://foundation.wikimedia.org/wiki/Policy:Wikimedia_Foundation_User-Agent_Policy).
- Send [one request at a time](https://wikitech.wikimedia.org/wiki/Robot_policy).
- The plain-text feature is [not actively maintained](https://www.mediawiki.org/wiki/Extension:TextExtracts), so
  keep it easy to replace.

**Licence.** Reused text needs [a link to the article, a licence notice and a note that it was
changed](https://en.wikipedia.org/wiki/Wikipedia:Reusing_Wikipedia_content). Adaptations must carry the same
licence. Whether an AI paraphrase counts as one is a legal question I can't settle. Always attribute, and ask the
model not to copy phrasing. This matters more once journeys are shared.

### Zotero and Better BibTeX

[Better BibTeX](https://retorque.re/zotero-better-bibtex/) is an add-on for the Zotero reference manager. It gives
each reference a stable citation key, such as `smith2024concrete`, for use in LaTeX and Markdown. The references
and PDFs themselves live in Zotero, so Zotero is the Source and Better BibTeX supplies the keys.

**It is useful in both directions:**

1. **Reading in.** A Concept draws on papers in your library, through the same numbered passages as Wikipedia.
2. **Writing out.** A journey exports as Markdown with `[@citekey]` citations, ready for a paper or notes that
   already use your `.bib` file.

**Connect through Zotero's online API, not the desktop app.**

| | Zotero Web API | Better BibTeX on the desktop |
|---|---|---|
| Works from a hosted server or a phone | **Yes** | No: it listens [only on your own computer](https://retorque.re/zotero-better-bibtex/exporting/json-rpc/) |
| Zotero must be running | No, but the library must be synced | Yes |
| Search | [Titles, authors and years, or everything including full text](https://www.zotero.org/support/dev/web_api/v3/basics) | Yes |
| PDF text | [Yes, for indexed attachments](https://www.zotero.org/support/dev/web_api/v3/fulltext_content) | Attachment details and notes |
| Citation keys | **Yes** | Yes |

Since Zotero 8, citation keys are [a field in Zotero itself, and they
sync](https://retorque.re/zotero-better-bibtex/). I confirmed that `citationKey` is in [Zotero's published
schema](https://api.zotero.org/schema), on 37 of its 40 item types. The other three are notes, attachments and
annotations. So the server never needs to talk to Better BibTeX. Libraries on older Zotero versions may not have
the field filled in.

**Access.** The user creates a Zotero API key. [Read access and write access are separate
permissions](https://www.zotero.org/support/dev/web_api/v3/oauth), so ask for read only. Zotero publishes no fixed
rate limit, but asks for [no more than four requests at once and for clients to honour its back-off
headers](https://www.zotero.org/support/dev/web_api/v3/basics).

**First version:** search the library for the Concept, take up to three items, and pass abstracts plus the
best-matching parts of any PDF text, under the same 12,000-character cap. A citation shows the passage, the
reference and its key. Export comes next, and is small.

**Watch for:**

- **Private material leaves Zotero.** Passages go to OpenAI, and saved journeys keep a copy. Leave personal notes
  and annotations out unless the user opts in.
- **Copyright.** Papers are often not openly licensed. Keep cited passages short. Sharing a journey later would
  share those excerpts too.
- **A library is not automatically safe.** A PDF from the web can carry hidden instructions, so the same injection
  defences apply.
- **Thin coverage.** Most Concepts outside the user's field will match nothing. Say so, and fall back to the other
  sources.

### Images

Use the **free lead image of the article the text cites**, not an image search. My Commons search for "trophic
cascade" returned four relevant diagrams, then a photo of trophies from a toy brick convention.

- Wikipedia [chooses a page image by size, shape and position](https://www.mediawiki.org/wiki/Extension:PageImages)
  and marks which are free. That is a layout rule, not proof of relevance, so caption it "From Wikipedia's article
  on X".
- The API returns the author, licence and file page. The author field contains HTML, so reduce it to text.
- **Hotlink, don't store.** This matches the Asset definition in `CONTEXT.md`. Commons [allows hotlinking but
  doesn't generally recommend it](https://commons.wikimedia.org/wiki/Commons:Reusing_content_outside_Wikimedia/technical),
  because files can change or vanish. Hide an image that fails to load.
- Use the URL the API returns, at a [standard width such as 500 pixels](https://www.mediawiki.org/wiki/Common_thumbnail_sizes).
  Other widths are rejected. SVG files arrive as PNG thumbnails, so never load the SVG itself.
- Hotlinking shows the reader's IP address to Wikimedia. Proxying would hide it, at the cost of more work.

**Skip Openverse.** Four of its first five results were the same Commons files. It [does not verify
licences](https://docs.openverse.org/terms_of_service.html), and its broader pool makes a misleading picture more
likely.

### Trusted websites

Use OpenAI's search with an allowlist and never fetch these pages ourselves. That avoids page parsing, paywalls
and server-side request forgery. Sites can [opt out of OpenAI's search through
robots.txt](https://developers.openai.com/api/docs/bots).

**Suggested seed list (judgement):** `plato.stanford.edu`, `britannica.com`, `ourworldindata.org`,
`quantamagazine.org`, `openstax.org`, `nasa.gov`, `noaa.gov`, `usgs.gov`, `si.edu`.

- I found no rule naming OpenAI's crawlers in robots.txt for the first four. I did not check the others, or
  whether OpenAI's index covers any of them.
- Leave out `nature.com`: it is partly paywalled, and it [blocks OpenAI's user-triggered
  fetcher](https://www.nature.com/robots.txt).
- Leave out anything where the public can post, and whole suffixes such as `.edu`, because subdomains are
  included.
- Cite and link only. The Stanford Encyclopedia, for example, [limits redistribution of its
  entries](https://plato.stanford.edu/info.html).

Keep the list in configuration, with one switch for the whole group.

### YouTube

**Start with a link** that opens a YouTube search for the Concept. It needs no key, quota or terms work.

Finding videos in the app is possible but comes with obligations:

- Searches are capped at [100 a day by default](https://developers.google.com/youtube/v3/determine_quota_cost),
  shared by everyone. The quota has no listed price. It needs a Google Cloud project and key, which only the user
  can create.
- The app must [link YouTube's terms, publish a privacy policy, look up each video's "made for kids" status and
  refresh or delete most stored data within 30 days](https://developers.google.com/youtube/terms/developer-policies).
- Players must be [at least 200 by 200 pixels with nothing drawn over
  them](https://developers.google.com/youtube/terms/required-minimum-functionality). A card on a map that zooms
  would break this, so play videos in a fixed panel outside the map.
- The policies bar deriving new metrics from YouTube data, so do not invent a quality score. Use a list of trusted
  channels, keep YouTube's order, and search only when asked.

**Transcripts are out.** The official download [requires permission to edit the
video](https://developers.google.com/youtube/v3/docs/captions/download), and YouTube's terms [prohibit automated
access](https://www.youtube.com/static?template=terms) without permission. So a video can be offered as something
to watch, never cited as support for a sentence.

## Prompt injection and content safety

**Position: it can't be fully prevented, so limit what a successful attack can do.** OpenAI says it is [unlikely
to ever be fully solved](https://openai.com/index/hardening-atlas-against-prompt-injection). The UK's National
Cyber Security Centre says it [may never be totally
mitigated](https://www.ncsc.gov.uk/blog-post/prompt-injection-is-not-sql-injection). This app is in a good
position because the model has no tools and can't act on anything.

### What a malicious page could do here

| Attack | Likelihood | Harm today | With saving and several users |
|---|---|---|---|
| Slant or falsify the text, for example through a vandalised article | **Most likely** | Reader is misled | Error is saved and shared |
| Plant a phishing link in the text | Plausible | **Real: links are not blocked today** | Reaches other people |
| Plant Related Topic names that carry instructions or abuse | Plausible | Follows the reader into later prompts | Persists in the map |
| Load a remote image that tracks the reader or leaks prompt text | Low: images are blocked | Small | Higher |
| Leak the reader's route through a search or page address | Low: web search only | Small: topic names | Reveals interests |
| Trigger repeated searches to run up cost | Low: web search only | Small | Shared bill |
| Reach private network addresses | None unless we fetch URLs | None | Serious on a hosted server |

It could **not** read the API key, run code or change files, because none of those are available to the model.

**A gap to close now.** Links are discouraged by the prompt but not disabled in the interface. `StoneNode.tsx`
blocks only `img`, and the installed react-markdown allows `http`, `https` and `mailto` links. That is low risk
while all text comes from the model, but not once outside text flows in.

**How it spreads.** The second call reads the first call's text, and topic names enter the prompts of every
Concept below them. Bad content can outlive the page it came from.

### Defences, most valuable first

1. **Give the model nothing to misuse.** No tools with side effects. No secrets or personal details in prompts.
2. **Render links and images only from server records.** The server sends the source list as data. Markdown may
   contain only citation numbers that match it, and any other link shows as plain text. Keep raw HTML off.
3. **Keep raw source text in the writing call only.** The second call sees the finished text, never the passages.
   Today's two-call design makes this easy.
4. **Check that sources are real.** Accept only passage numbers we issued. For web search, accept only HTTPS URLs
   that OpenAI reports as consulted and that are on the allowlist.
5. **Limit what reaches the map.** Cap topic names at about 60 characters on one line, with no URLs. Limit the
   other fields too. The existing schema controls shape, not truth or intent.
6. **Use fixed addresses.** Fetch only from named Wikimedia hosts and `api.zotero.org`, build each URL from a page or item ID and refuse
   redirects. This follows [OWASP's request forgery
   advice](https://cheatsheetseries.owasp.org/cheatsheets/Server_Side_Request_Forgery_Prevention_Cheat_Sheet.html).
   Never fetch an address supplied by the model, the browser or a page.
7. **Add a content security policy.** Allow scripts and connections from the app only, images from the app and
   Wikimedia only, and frames from nowhere until video exists.
8. **Mark passages as untrusted** in the prompt and tell the model to ignore instructions inside them. OWASP notes
   that [labels don't enforce the separation](https://cheatsheetseries.owasp.org/cheatsheets/LLM_Prompt_Injection_Prevention_Cheat_Sheet.html),
   which is why this comes last.

For web search, also cap tool calls at two.

## Trust in the result

**Which sentence came from where.** A small number follows each supported sentence. A sentence without one came
from the model. Say this once, in the label under the text.

**Replace the "Source: Model" label with what was actually used:**

- *Sources: Wikipedia (2 articles) and Model. Numbered sentences draw on Wikipedia. The rest is AI knowledge, not
  checked.*
- *Source: Model. Wikipedia had nothing suitable. Written by AI and not checked against references.*
- *Source: Model. Wikipedia couldn't be reached.*

List only sources the text cites. `CONTEXT.md` defines a Source as one URL or `Model`. It needs to allow several
per section, because "Tell me more" adds sections with their own sources.

**When they disagree.** Ask the model to state both positions and cite the source, rather than choose silently.
Prefer the source for dates, figures and recent events. A source is evidence, not proof.

**When nothing fits.** Write from the model and say so. Never attach a loosely related article.

**Does the citation support the sentence?** A real URL is not enough. A 2023 study of four AI search engines found
that [about a quarter of citations did not support their statement](https://arxiv.org/abs/2304.09848). Two steps:

1. **First slice:** show the passage, so the reader can judge.
2. **Next:** run a separate call after the text arrives. For each cited sentence it returns an exact supporting
   quote, or none. The server confirms the quote appears in the passage and removes citations that fail. This adds
   about 1.5¢ and no delay to the text.

The server proves the quote exists, but the model still judges whether it supports the sentence. Describe these as
"cited", never "verified".

## Experience

**Retrieve first. It is more honest, and with Wikipedia it costs under a second.** When the model writes first and
sources are attached afterwards, the sources did not inform the text. They were found to fit it, and the numbers
would claim otherwise. Adding links afterwards is fine only under a separate heading such as "Further reading".

While retrieving, show "Reading Wikipedia…" where the gathering dots appear now.

**Settings**

- Starting a journey shows switches for Wikipedia, My Zotero library, Trusted sites and Images, filled in from the user's defaults.
  Those begin off, and "Make these my defaults" updates them.
- A journey copies the defaults when it starts, so later changes to defaults never alter it.
- Changing a journey's switches affects only text written afterwards. Existing text keeps its sources.

**On the card**

- Citation numbers are small and quiet. Selecting one opens the passage and a link to the exact article revision.
- Web citations show the site name as a direct link, to meet OpenAI's display rule.
- Show one image at most, with its credit beneath. Wikipedia tells us whether there is one before writing starts,
  so reserve the space and the text never jumps.
- A video is a line at the end of the card, never playing by itself.

**On the map.** Keep it calm: no thumbnails or video. At most, one small mark on Concepts that have sources.

## Risks

- **False confidence.** Numbers make text look more reliable than it is. This is the largest risk. Careful
  wording, visible passages and the quote check reduce it.
- **Wrong meaning.** Ambiguous names can fetch the wrong article. Passing three candidates and the reader's route
  helps, but test it.
- **Flatter writing.** Text may start to read like Wikipedia. Let the model add its own knowledge, unnumbered.
- **Unproven web search.** Run 20 timed requests before committing to it.

## What this needs from storage and hosting

**Storage**

- Per user: default source settings. Per journey: its own copy.
- Per section: each Source's type, title, URL, revision ID, licence, retrieval time, and the cited passage with
  its number. Without the passage, an old citation can't be explained.
- For Zotero: the item key and citation key as well. The user's Zotero API key is a secret: store it encrypted on
  the server, never send it to the browser or the model, and let the user remove it.
- Images: URL, author, licence and file page only, never the file.
- If YouTube is added: a way to refresh or delete its data within 30 days.
- Re-check saved links and topic names when loading. Saved does not mean safe.

**Hosting**

- Outbound HTTPS to Wikimedia and Zotero as well as OpenAI, with private network addresses blocked.
- The content security policy must be sent by whatever serves the page.
- Streaming responses must not be buffered.
- Before inviting others: sign-in, per-user spending limits, and journeys held by the server. Today the browser
  sends the text and route used in prompts, which is fine only for one trusted user.

The first slice needs none of this. It can run locally and forget sources on reload, as the app does today.

## Decisions for you

1. **What contact may the app send to Wikimedia?** A project web page or a dedicated address would do. Without
   one, the app may be held to 10 requests a minute, or about 5 Concepts.
2. **Should Wikipedia stay off by default?** I recommend off at first, as you asked, then reconsider after the
   20-Concept test.
3. **Is under a second of extra delay and about 1¢ more per Concept acceptable?** The citation check adds about
   1.5¢ more.
4. **May trusted-site text start noticeably later?** If not, offer those sites only through a "Check trusted
   sites" button.
5. **Does the seed list match sites you trust?**
6. **Is a plain YouTube search link enough for now?** Playing videos in the app means a Google Cloud project and a
   published privacy policy.
7. **Is your Zotero library synced online, and on Zotero 8 or later?** Both are needed for the approach above.
8. **May passages from your PDFs be sent to OpenAI?** If not, use titles and abstracts only.

## Not verified

- Zotero search and PDF text against a real library: speed, match quality, and whether a passage can be traced to
  its page. I checked only the public documentation and schema.
- Web search speed, retrieved text size and citation behaviour on gpt-6.2-sol.
- Whether web search can return the passages it read as well as their URLs.
- How closely gpt-6.2-sol follows the numbering instructions.
