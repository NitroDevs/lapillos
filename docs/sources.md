# Sources

A journey can be written from the model alone, or also from any of the Sources the server can read: Wikipedia, your
Zotero library, Kentico's documentation, public GitHub repositories, websites the server trusts, MCP servers it
trusts, open data about films and TV, and your Plex library. The start page offers each Source the server can read, and a journey keeps
the choice it started with.

## How Sources fit together

Every Source is a class in the server that implements `ISource` in `src/Lapillos/Sources.cs`, with a manifest that
says what it is: its id (such as `wikipedia`), its name, what it gives the model, the hosts its links and media may be
on, whether its text is public or the reader's own, a credit line, how long the server waits for it and how many
questions it may be asked at once. A Source that reads another service through MCP is still one of these classes: the
server is the MCP client, and checks everything that comes back as it checks any other Source. `GET /api/sources` lists
the Sources this server can read, from their manifests. Why it works this way is in
[ADR 0003](adr/0003-fetch-sources-before-writing.md) and [ADR 0004](adr/0004-sources-compiled-into-the-server.md), and
Sources that may come next are in [Ideas](ideas.md#sources).

Before each piece of text, the server asks every Source the journey uses at once, and gives each an equal share of
about 24,000 characters. Their passages share one set of numbers, in the order of the list above. A link is shown only
when the server builds it from what it stored, on a host the Source's manifest names, never as the Source sent it.

Every Source fills the same fields of a Passage, each in its own way:

| Field | Wikipedia | Zotero | Kentico documentation | Code repositories | Plex |
| --- | --- | --- | --- | --- | --- |
| `Title` | The article | The reference's title | The page's title | The file's path | The item's title |
| `Heading` | The article's section, none for the introduction | Abstract, Full text or Web page | The page's section | The lines, such as "Lines 12 to 40" | What it is: Film, TV show, Season, Episode, Artist, Album or Track |
| `Locator` | The article's revision | The item's version | None | The commit and lines, such as `<commit>:12-40`; for a folder that isn't a clone, a fingerprint of its files | Plex's rating key |
| `ItemKey` | None | The item's key | The page's path | The repository and file | The Plex server and rating key, such as `5c41b7e0.../101` |
| `Byline` | None | Authors and year, such as "Smith and Jones, 2024" | None | The repository and commit, such as "NitroDevs/lapillos at 5c41b7e" | Year and director, such as "1974, Roman Polanski", or artist and year |
| `Handle` | None | The citation key, such as `smith2024concrete` | None | The file and lines | None |
| `Presentation` | Prose | Prose | Prose | Code | Record |

Each Person can keep their own default Sources: the ones the start page ticks for them, and the ones a journey starts
with when it names none. A journey copies them when it starts, so changing them never changes a journey. A default the
server no longer has, or that they may no longer use, is skipped, and comes back if the Source does. See
[Default Sources](using-the-app.md#default-sources).

An export always names each passage's Source. Whoever exports chooses whether text from the reader's own Sources (Zotero,
Plex and folders on the server's disk) goes in the file: `GET /api/journeys/{id}/export?personalText=false` leaves that text out and marks each such
passage `textKeptBack`, and the file still imports. Public Sources' text is always kept.

With sign-in on, personal Sources (Zotero, Plex, and folders on the server's disk) are for admins only: a reader isn't
offered them, can't browse them, and a journey they write from doesn't use them. Setting `Sources:{id}:Everyone` to
`true` opens one to everyone, such as `Sources:zotero:Everyone`, `Sources:plex:Everyone` or, for folders,
`Sources:git:Everyone`. Public
Sources are everyone's. See [Sign-in and sharing](sign-in-and-sharing.md#who-may-do-what).

A PDF kept with a journey can be cited too, when a reader chooses it for a question. It belongs to the journey, not to
the server, so it isn't in this list or on the start page: see [Citing a PDF](using-the-app.md#citing-a-pdf). Its Passages
have the source id `documents`, the PDF's title, `Heading` "Page 3", `Locator` `p3` and as `ItemKey` the Asset's id, and are
always personal.

## Wikipedia

Tick **Use Wikipedia** when starting a journey to have its text written from Wikipedia. It is off by default. Before
each piece of text, the server searches English Wikipedia for the Concept, leaves out disambiguation pages, and gives
the model the best match's article in short numbered passages, with a few other matches' introductions, about 12,000
characters at most. It also searches for the Concept together with where the journey started.

When the name leaves open which article is meant, the model that writes chooses among those found, 12 at most, from their
titles and openings, the route to the Concept and the journey's [Goal](using-the-app.md): Jupiter in a journey on Roman
religion is the god, not the planet. It may also find that none will do, and then the text is written without Wikipedia. This is
one more small call to the AI, counted in Costs with the text. If it takes over 4 seconds or fails, the likeliest article by name
is used. A name that is an article's whole title with its brackets, such as "Dune (1984 film)", takes that article without asking.
A name can still be read wrongly, so give the journey a Goal that says what you mean.
[ADR 0036](adr/0036-the-model-chooses-the-wikipedia-article.md) gives the reasons.

The model cites a passage by its number, and the server removes any number it did not hand out.
It can also check that the passage supports the sentence, if that is turned on:
[Checking citations](using-the-app.md#checking-citations).
Select a number to see the part of the passage closest to the sentence. That part is picked by shared words, in the
browser, so it can miss: the whole passage is under Sources, below the text, with every article cited, its address, and
a link to it as it was read. The last line says what was really used.

When Wikipedia says it is too busy, it is asked up to twice more, within a second. A search that has not answered 1.5
seconds after it was sent is sent once more. If the searches have not answered within 5 seconds in all, the text is written
from the model alone. The last line then says why:
it took too long, couldn't be reached, or asked the app to slow down. The server's log has the details. Wikipedia is
asked one question at a time, at en.wikipedia.org only, as Wikimedia asks. It also asks clients to say who they are:
the app sends `Lapillos/0.1 (+contact)`, with the contact from `Wikipedia:Contact` in `src/Lapillos/appsettings.json`,
the project page by default. Clients that don't identify themselves are allowed far fewer requests.

The card also shows the article's main image, if it has one that may be used freely and the text cites the article,
with its author and licence, and a link to its page. The app keeps only the image's address: your browser loads it
from Wikimedia each time you open the card.

Below it go up to three of the article's recordings, films and PDFs, on the same terms: only files on Wikimedia
Commons with a licence named, only when the text cites the article, and only their addresses. See
[Sound, film and documents](using-the-app.md#sound-film-and-documents).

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

## Trusted websites

A journey can also be written from a short list of websites the server's admin trusts. It is off by default. Turn it
on with `Sources:Websites:Enabled` set to `true`, and the start page offers it as **Trusted websites**, with the sites
it reads in `includes`. It is one Source for the whole list: a reader ticks it or doesn't.

- **The sites.** `Sources:Websites:Sites` lists them as domains, such as `britannica.com`, and each one's subdomains
  count too: at most 100, written as a list or on one line separated by commas or spaces. Left empty, it is
  `plato.stanford.edu`, `britannica.com`, `ourworldindata.org`, `quantamagazine.org`, `openstax.org`, `nasa.gov`,
  `noaa.gov`, `usgs.gov` and `si.edu`: careful, edited sites where the public can't post. Leave out sites where the
  public can post, whole suffixes such as `.edu`, and paywalled sites, whose pages the server can't read.
- **The search.** OpenAI's or Anthropic's web search finds the pages, kept to the sites, with that provider's key:
  `Sources:Websites:SearchWith` says `OpenAI` or `Anthropic`, or is left empty for the first of the two with a key. It
  searches with that provider's writing model, or with `Sources:Websites:Model`, such as a cheaper one. The server
  refuses to start when it is on and neither has a key. OpenAI's search reads its own cache unless
  `Sources:Websites:LiveSearch` is `true`. Anthropic's is always live.

Before each piece of text, the server asks the provider once, with the search as its only tool and at most two
searches, for the three pages that explain the Concept best, with the reader's question when there is one and the
journey's [goal](using-the-app.md#a-journeys-goal) when it has one. It keeps
only https addresses on the sites. Then the server reads each page itself, at most 2 MB of HTML, following at most two
redirects and only to the sites, and keeps only its words: no scripts, menus, headers, footers, forms, links or images,
and only the page's main part where it marks one. From each page it gives the model the opening part and the part that
shares the most words with the Concept, each at most 3,000 characters, six passages and 12,000 characters in all. So
the model that writes never has a tool, and every citation shows the words it rests on, as with every other Source
([ADR 0010](adr/0010-trusted-websites-and-mcp-servers-as-sources.md)).

A passage's title is the page's title, its heading the page's section, its byline the site, and its key the page's
address, which is its link. Since the sites are a setting, a link is kept only when it is on a site the server trusts
when the passage is made, and again when a journey is imported: a journey from a server that trusted other sites keeps
its text but not those links.

It is slower than the other Sources, since it waits on a search and then the pages: the server waits up to 15 seconds
for it, and the text is written without it after that, with the last line saying why. The search is a call to the AI,
so its tokens, and the provider's fee for each search, about 1 cent, are counted in Costs with the Section's own and
towards a [daily cap](costs-and-limits.md#a-daily-cap). A search given up on after those 15 seconds isn't counted,
though the provider may still charge for it. Its text is public, so it always goes into exports and shows on public links.

`Sources:Websites:Scripted` set to `true` gives one made-up page on the first site for every Concept, without going
online or needing a key.

To check it live: set `Sources:Websites:Enabled` to `true` with an OpenAI or Anthropic key, start a journey on a
Concept such as "Plate tectonics" with Trusted websites ticked, and see that the text cites pages on the sites, that
each citation opens the page, and that the last line says the websites were used. The server's log says how long the
search and the pages took.

## Trusted MCP servers

A journey can also be written from MCP servers the server's admin trusts, such as a team's handbook or a project's
documentation, each through its own search tool. It is off by default. Turn it on with `Sources:Mcp:Enabled` set to
`true` and one section under `Sources:Mcp:Servers` for each server, at most 10, and the start page offers them together
as **Trusted MCP servers**, with each server's name in `includes`:

| Setting | What it is |
| --- | --- |
| `Name` | What readers see it called, on each passage. One line, at most 60 characters. Required |
| `Url` | Its Streamable HTTP address, https, or http only to `localhost`. Required |
| `Tool` | The one tool the server calls, its search. Required |
| `Argument` | The tool's argument for the search words. `query` when left out |
| `LinkHosts` | The hosts its passages may link to, such as `handbook.example.com`. None when left out |
| `Describe` | What the model is told its text is, such as "the team's engineering handbook". Its name when left out |
| `Token` | A bearer token, for a server that asks for one. Keep it in user secrets or the environment |

So, in `.env`: `Sources__Mcp__Enabled=true`, `Sources__Mcp__Servers__Handbook__Name=Engineering handbook`,
`Sources__Mcp__Servers__Handbook__Url=https://handbook.example.com/mcp` and
`Sources__Mcp__Servers__Handbook__Tool=search`.

Before each piece of text, the server asks every server at once, with the Concept and the reader's question, and
shares the Source's budget between them: up to three results from each, each at most 4,000 characters, six passages
and 12,000 characters in all. It reads each answer as it reads Kentico's: as JSON with a list of results, or as plain
text split by `---` lines. No other tool is ever called, no redirect is followed, and an answer over 2 MB is refused.
A passage's title is the result's, its byline the server's name, and its link the result's address only when that is
https on that server's `LinkHosts`, checked again when a journey is imported. One server failing leaves the others.
If none has answered within 5 seconds, the text is written without them.

Their text counts as public: it always goes into exports and shows on public links, and every reader can use them. So
list only servers whose text anyone who may use the app may read. A server holding the reader's own text, kept back
from exports and from readers who aren't admins, is in [Ideas](ideas.md#more-mcp-servers).

`Sources:Mcp:Scripted` set to `true` adds a made-up server, **Scripted MCP server**, that answers without going online.

To check it live: point `Sources:Mcp:Servers:{name}` at a real server, such as Kentico's (`Url`
`https://docs.kentico.com/mcp`, `Tool` `kentico_docs_search`, `LinkHosts` `docs.kentico.com`), start a journey with
Trusted MCP servers ticked, and see that its passages name the server and link to its pages.

## Code repositories

A journey can also be written from public GitHub repositories, and started from something in one: a project, a
package it depends on, a public type, a folder, a section of its README or a file. It is off until you name the
repositories, with `Sources:Git:Repositories` (in Docker, `Sources__Git__Repositories` in `.env`), as a list or one
line separated by commas, each `owner/repo` or `owner/repo@branch`, at most 10:

```powershell
dotnet user-secrets set "Sources:Git:Repositories" "NitroDevs/lapillos, Kentico/xperience-by-kentico-lucene" --id lapillos
```

Without a branch, the repository's default branch is read. The start page then offers it as **Code repositories**.
It needs no key, and only public repositories can be read. A private repository is for later. Folders on the server's
own disk can be read too, as [below](#a-folder-on-the-servers-disk), beside the GitHub repositories or instead of them.

### How a repository is read

When the server starts, it asks GitHub which commit the branch is at, and if it has not read that commit before,
downloads the repository at that commit as one archive, `api.github.com/repos/{owner}/{repo}/tarball/{commit}`, which
GitHub sends on from `codeload.github.com`. No other host is followed, and an archive over 100 MB is refused. The
server unpacks nothing to disk: it reads each plain file in the archive into a search index, a SQLite file per commit
in a `git` folder beside the database (`Sources:Git:Folder` puts it elsewhere). Only the newest index of each
repository is kept. Links, symbolic links and any path that would leave the repository are skipped, and so are:

- folders such as `.git`, `node_modules`, `bin`, `obj`, `dist`, `build`, `vendor` and `wwwroot/lib`
- secrets and keys: `.env` files (except `.env.example`), `id_rsa` and the like, certificates, `secrets.json`,
  `.npmrc` and similar
- lock files, minified files, pictures, archives and other binary files, and any file over 512 KB
- anything named in `Sources:Git:Skip`, as folders or patterns such as `docs/archive` or `*.generated.cs`

At most 20,000 files and 64 million characters of one repository are read; past that the index says it was capped.
If GitHub can't be reached, or says to wait, the index read before is used and the repository shows why it wasn't
updated. GitHub lets a server without a key ask 60 questions an hour, and each start asks one per repository.

### A folder on the server's disk

When Lapillos runs on your own computer, or at home, it can read code from folders there, such as your working copy of
a project, with your edits not yet committed. Name each folder by its full path with `Sources:Git:Folders`, as a list
or one line separated by commas or semicolons, at most 10. `~` at the start stands for your home folder:

```powershell
dotnet user-secrets set "Sources:Git:Folders" "~/code/lapillos; ~/code/xperience-by-kentico-lucene" --id lapillos
```

A folder is known by its own name, written after `~/`, such as `~/lapillos`, which never clashes with a GitHub
repository's name. When two folders have the same name, or a name has other characters than letters, digits, dots,
dashes and underscores, write the name to use before the path: `portal=~/work/Kentico Community Portal`. It needn't be
a git clone: any folder works.

- **Read only.** The server only reads the folder. It never writes there, and never runs git: a clone's commit is read
  from the files in its `.git` folder. In Docker, the folder is mounted read-only too, as in
  [Hosting at home](hosting-at-home.md#code-from-folders-on-this-computer).
- **What is read.** The same files are left out as from a GitHub repository, with the same caps, and also whatever
  the folder's `.gitignore` files and `.git/info/exclude` name, as git would. Links to folders aren't followed, and a
  link to a file only when the file is inside the folder. Pipes and other special files are passed over.
- **When it is read again.** A scan notes every file's size and when it was last written, and the commit checked
  out. When the server starts, or when the update below is asked for, it scans the folder again, and reads it again
  only if that changed. A clone shows the commit and branch checked out, and its index includes edits not yet
  committed. A folder that isn't a clone has no commit, only when it was read.
- **Links only for a clone that is on GitHub.** A citation always shows the file and lines. When the folder is a clone
  whose `origin` remote is a public github.com repository, the server asks GitHub, once each time it scans the folder,
  for the list of files at the commit checked out (one request to `api.github.com`). If GitHub has that commit, a
  citation links to the file there at that commit. It links to the lines too when the file on disk is the same as at
  that commit (CRLF line ends counted as git counts them), and to the file alone when it has changed since. A file
  GitHub hasn't got, a commit not pushed yet, a private repository, or GitHub not answering, means no link. After
  pushing, ask for the update below and the links come. Only the remote's owner and name are kept, never the rest of
  its address, which may hold a token. The folder's items have no links.
- **Yours.** A folder's text is your own, as your Zotero library is, so when you export a journey you can leave its
  text out, as for Zotero. GitHub repositories' text always goes in.
- **Home only.** It reads the disk of the computer the server runs on, so it is no use on Fly.

If the folder isn't there, or the server can't open it, the repository shows why, and journeys go on with the index
read before, if there is one.

### What it gives without AI

From the files alone, the server outlines each repository in four groups:

- **Projects**: .NET project files, `package.json`, `pyproject.toml`, `go.mod`, `Cargo.toml` and `pom.xml`, with the
  projects each one references
- **Dependencies**: every package those projects use, with its ecosystem, versions (central versions from
  `Directory.Packages.props` too) and which projects use it
- **Public API**: public types in C#, TypeScript, JavaScript, Python, Go, Rust and Java, outside test folders
- **Features**: the top folders, the projects' folders under `src` and the like, and the README's `##` sections

### In a journey

Ticked beside other Sources, it complements them: before each piece of text, the server searches the repositories'
files for the Concept, and the reader's question when there is one, and gives the model up to six numbered passages,
each a file's lines, of at most 3,000 characters and about 12,000 in all. A citation shows the file and lines, and links
to them on github.com at the commit that was read, so a link never moves when the branch does. A local folder's
citations link there only when it is a clone of a public GitHub repository whose commit GitHub has, as above. Beside
the citing rules every Source shares, the model is told that code passages are evidence too, and to cite one for what
it shows about how something works even where the text explains it in general words, as models otherwise tend to cite
prose and pass over code that shows the same thing.

In any journey that uses this Source, not only one started from an item, a related topic the model suggests is tied to
the item it names (see below), from any repository ready on the server. It matches an item named the same, or else, for
a name of two or more words, one whose words run together as code names them: "Lucene queue worker" for
`LuceneQueueWorker`, "Lucene indexing strategies" for `ILuceneIndexingStrategy`. A one-word topic is tied only to an
item named exactly that. A local folder's items are tied only for those who may use it, as for its passages.

For each piece of text, the server logs, for each Source, what it offered the model and which of it the text cites:
`Passages for {Concept} ({Kind}, tied to {Anchor}) from {SourceId}: {Outcome}, {Offered} offered, {CitedCount} cited:
{Passages}`, where each passage is named by its file and lines (or title) and a star marks one that is cited. Nothing
of a passage's text is logged. It tells a Source that finds nothing apart from one whose passages the model passes
over.

A journey can also start from an item. Its first Concept is then tied to that item, and written from it first: a
dependency from where it is declared and used, a type from its definition and where it is used, a project from its
project file and README, a folder from what it holds. The Concepts that follow are searched within the same
repository. When the model suggests related topics, it is given the names of the item's neighbours (the packages,
types and projects around it), as material, not as instructions, and is nudged toward patterns, technologies and
tools. A topic whose name matches an item in that repository, in the same way, is tied to that item too, so exploring
it starts from the code. The tie is kept as the Concept's `anchor`, and goes into exports.

A GitHub repository is public, so its text always goes into exports. A local folder's is yours, and is left out when an
export leaves out your own Sources' text (`personalText=false`). `Sources:Git:Scripted` set to `true` reads a small
made-up repository, `example/search`, instead of GitHub, for trying and testing without going online.

### The api, for the web app

| Request | What it gives |
| --- | --- |
| `GET /api/sources` | The Sources, as before. Code repositories has the roles `Complements` and `Explorable` |
| `GET /api/sources/{id}/items` | An explorable Source's top items: for `git`, one per repository |
| `GET /api/sources/{id}/items?parent={key}` | The items under one: a repository's four groups, a group's items, a folder's folders and files |
| `GET /api/sources/{id}/item?key={key}` | One item. `404` when there is no such item |
| `GET /api/sources/git/repositories` | Each repository and folder: `id` (`owner/repo`, or `~/name` for a folder), `name`, `ref`, `status` (`Waiting`, `Indexing`, `Ready` or `Failed`), `commit`, `indexedAt`, `files`, `capped`, `problem`, `link`, `local` and `path`. For a folder, `local` is `true`, `path` is where it is on the server's disk, `link` is `null`, `ref` is the branch checked out or empty, and `commit` is `null` unless it is a clone |
| `POST /api/sources/git/repositories/{owner}/{repo}/update` | Checks for a new commit now, or for a folder whether its files changed, as `/api/sources/git/repositories/~/{name}/update`. `202`, `409` `running` while it is read, `429` `tooSoon` within a minute of the last check, `404` when it isn't listed |
| `POST /api/journeys` | Also takes `anchor`: `{ "sourceId": "git", "itemKey": "..." }`. The name may then be left out, and is the item's. The Source is put first in the journey's Sources. `400` when the item isn't there |

An item is `key`, `name`, `kind` (`repository`, `group`, `project`, `dependency`, `type`, `folder`, `document` or
`file`), `detail` (such as `NuGet 4.8.0` or `class in Lapillos`), `hasChildren`, `link` (on github.com at the commit,
or none, as for every item of a local folder), `path` and `line`. A key is opaque: pass it back as it is. A Concept in a journey or an export has `anchor`
when it is tied to an item, and none otherwise.

### Checking it against GitHub

Set `Sources:Git:Repositories` to `NitroDevs/lapillos, Kentico/xperience-by-kentico-lucene` and start the server. Then:

1. Open `/api/sources/git/repositories` until both show `Ready`, with a commit and a number of files. The log says how
   long each took and how many files it skipped.
2. Open `/api/sources/git/items?parent=Kentico/xperience-by-kentico-lucene:group:dependencies` and see Lucene.Net among
   them, with its version.
3. Start a journey on "Search indexing" with Code repositories ticked, and see that the text cites files and lines that
   link to github.com at that commit.
4. Start a journey from the item `Kentico/xperience-by-kentico-lucene:dependency:nuget:lucene.net`, explore it, and
   see that it is written from where Lucene.Net is used, and that some related topics are tied to the code.


### Checking it with a local folder

Set `Sources:Git:Folders` to your clone of Lapillos, such as `~/code/lapillos`, and start the server. Then:

1. Open `/api/sources/git/repositories` until `~/lapillos` shows `Ready`, with `local` true, the commit and branch you
   have checked out, and a number of files. The log says how many files it skipped.
2. Open `/api/sources/git/items?parent=~/lapillos:folder:src` and see that `node_modules` and `bin` aren't there.
3. Change a line in a file without committing it, then ask for `POST /api/sources/git/repositories/~/lapillos/update`
   and see `indexedAt` change. Asked again with nothing changed, it stays as it was.
4. Start a journey on "Source plugins" with Code repositories ticked, and see that its citations show files and lines.
   With your clone at a commit that is on GitHub, the log says it links there, and each citation links to github.com
   at that commit, with its lines unless you changed the file. With a commit not pushed yet, no citation links. Export it with your own Sources' text left out, and see the folder's Passages without their text.

## Films and TV

A journey about cinema or television can draw on open data about films, shows and the people who make them: who directed,
wrote and starred in a film, its year, genres, movement and awards, a show's seasons and network, and which films a genre,
a movement or a director is known for. It comes from [Wikidata](https://www.wikidata.org/), with each TV show's summary,
status and cast from [TVmaze](https://www.tvmaze.com/). It needs no key and costs nothing. It is off until an admin sets
`Sources:FilmsTv:Enabled` to `true`. Then the start page offers **Films and TV** to everyone.

It gives facts and few words: Wikidata has no plots. Tick **Use Wikipedia** beside it for a film's story and what was
said of it. See [ADR 0029](adr/0029-films-and-tv-from-open-data.md).

### What a Concept gets

The server looks the Concept up by name on Wikidata, asks once which of the items so named are films or shows and which
have films or shows tied to them, and reads the ones it picked. Each is a passage drawn as a Record.

- **A film or show**, such as "Chinatown": its own facts. For a show, a second passage from TVmaze with its summary, network, seasons and
  cast. When two films share a name, both are given, and words in brackets, as in "Solaris (1972 film)", put the one
  meant first.
- **A genre, movement, award, person, company or series**, such as "Film noir" or "Agnès Varda": what it is, then up to
  five of its best-known films and shows. Best known means the ones with the most pages across Wikipedia's languages and its sister sites. For
  a person, what they directed or created comes before what they had another part in. A film the reader's question or the
  journey's goal names comes first. Each film says what ties it to the topic, such as its genre or director, so that its
  citation bears that out.
- **Anything else**, such as "Photosynthesis": nothing, and the last line says that nothing suitable was found.

```text
Kind: Film
Year: 1974
Directed by: Roman Polanski
Written by: Robert Towne
Starring: Jack Nicholson, Faye Dunaway, John Huston
Genres: neo-noir, mystery film
Country: United States
```

A genre on Wikidata is what its editors tagged, and widely: a well-known film with a touch of noir can be listed before a
classic of it. The passages say what Wikidata says, and link to it.

If they have not answered within 5 seconds, the text is written with what had arrived. When Wikidata's query service is
down, a film or show is still found by its name, and genres and people are not. The same goes for the very largest genres, such
as drama and comedy, whose films it can't sort in time. When TVmaze is down, the facts from
Wikidata are given without it.

### Starting from a film, show or person

A journey can start from the very film you mean rather than its name, as many share one. A search finds it on Wikidata,
and shows up to six films, shows, people, genres, movements, series, awards and studios of that name, each with a few
words that tell it apart, such as "1984 film by David Lynch". Anything that has no film or show tied to it is left out.
A search with one of the largest genres among its first four items, as drama film may be for "Drama", fails, as the query service takes too long over it.
The app's part of this, a search box on the start page, comes with
[#189](https://github.com/NitroDevs/lapillos/issues/189); the server's is below.

The journey's first Concept is then tied to that item, and named by its English Wikipedia article, such as "Dune (1984
film)", or else by its own name with its year and kind. It is written from that item and nothing else of its name: when the item can't
be read in time, the text is written without this Source, and says so.

When the model suggests related topics, it is given the names of what is near the item: for a film or show, who directed,
created and wrote it and is in it, its genres, movements and series, what it is based on, and up to five other works by its
first director or creator; for anything else, the films and shows tied to it. A topic named as one of these is tied to
that item too, unless two of them share the name, so exploring it starts from there. It gets the item's title, as
the Start does. What is near is looked up while the text
is written. If it takes over 4 seconds or fails, the topics come without ties. A topic the map has already under another name is left out.

A journey started [from a topic](using-the-app.md#journeys-started-from-a-topic) that is tied to such an item is tied to it too, and offered its article's title as a name.
One from a topic below it isn't, as a film's composer isn't the film.
See [ADR 0037](adr/0037-journeys-start-from-a-film-found-by-search.md).

| Request | What it gives |
| --- | --- |
| `GET /api/sources` | Films and TV has the roles `Complements` and `Searchable`: it is searched, not browsed, so `/items` and `/item` are `404` |
| `GET /api/sources/films-tv/search?q={words}` | Up to six items, best first, `[]` for none. `400` `searchInvalid` unless `q` is 1 to 200 characters on one line, `429` `sourceBusy` with `Retry-After` in seconds, `503` `sourceUnavailable`. `404` for a Source with no search, or one the Person may not use |
| `POST /api/journeys` | Takes `anchor`: `{ "sourceId": "films-tv", "itemKey": "wikidata:Q114819" }`. Leave the name out, so that the server gives it. `400` when there is no such item, `503` `sourceUnavailable` when it can't be read now, and then no journey is made |

An item found has `key`, `name`, `detail` (Wikidata's description, or the year and kind where that has no year), `kind`
(`film or show`, or `topic` for anything else) and `link`, its page on Wikidata. `hasChildren` is `false`, and `path` and `line` are `null`.

### Setting it up

```powershell
dotnet user-secrets set "Sources:FilmsTv:Enabled" "true" --id lapillos
```

In Docker or on Fly, set `Sources__FilmsTv__Enabled=true`.

| Setting | What it is |
| --- | --- |
| `Sources:FilmsTv:Enabled` | `true` offers the Source. Off when left out |
| `Sources:FilmsTv:Tvmaze` | `false` uses Wikidata alone, without TVmaze's summaries. `true` when left out |
| `Sources:FilmsTv:Scripted` | `true` gives a few made-up films, shows and people instead, without going online, for tests and trying the app |

### Credit, and what is kept

Wikidata's data is [CC0](https://creativecommons.org/publicdomain/zero/1.0/). TVmaze's is
[CC BY-SA 4.0](https://creativecommons.org/licenses/by-sa/4.0/), which asks for a link back and for the same licence on
what is shared. So every passage links to the page it was read from: the item on `www.wikidata.org` at the revision that
was read, or the show on `www.tvmaze.com`. The server builds both links from an id it checked, never from text. Each
passage carries its `licence` too, in the app's api and in an export, and the Source's `credit` names both. No pictures
are read: the ones these services have are posters and photos others own.

It is a public Source: anyone who can read the journey sees its passages, and exports always hold them.

### Keeping to their limits

Both are free services that ask apps to go easy, and Lapillos says who it is as it does to Wikipedia:
`Lapillos/0.1 (+contact)`, with the contact from `Wikipedia:Contact`.

| Service | What it allows (December 2026) | What Lapillos does |
| --- | --- | --- |
| Wikimedia's sites, Wikidata's API among them | 200 requests a minute for an app that says who it is, three at once | One at a time to Wikidata's API and one to Wikipedia's. At most 100 a minute to Wikidata, and 180 to both together |
| Wikidata's query service | About 240 queries a minute, each at most 60 seconds | One at a time, at most 60 a minute, each at most 3 seconds. At most 20 of those are readers' searches |
| TVmaze | At least 20 requests in 10 seconds | Two at once, at most 15 in 10 seconds |

When a service says it is asked too much, the server asks it nothing for as long as it says, a day at most, or 5 seconds when it doesn't
say. Meanwhile the text is written without it. What was read is kept in memory for an hour, and names for a day, so a
journey that returns to a film asks again for little. No redirect is followed, and an answer over 8 MB is refused.

The query service is the one at `query-next.wikidata.org`, new in November 2026. The one it replaces,
`query.wikidata.org`, slows down in February 2027 and is switched off on 30 June 2027.

### Checking it against the live services

Set `Sources:FilmsTv:Enabled` to `true`, and start the server. Then:

1. Start a journey on "Film noir" with Films and TV ticked, and see that the text cites films, and that each citation
   opens the film's item on Wikidata.
2. Start one on a TV show, such as "Twin Peaks", and see a passage from TVmaze with its summary, that links to the show there.
3. Start one on a director, such as "Agnès Varda", and see films she directed.
4. Start one on "Photosynthesis", and see that the last line says nothing suitable was found.
5. Look in the log for "Read 6 passages from Wikidata and TVmaze in ... ms". Well under 5,000 is as it should be.
6. Open `/api/sources/films-tv/search?q=Dune` in the browser where you use the app, then the same for `Blade Runner`, `Solaris`,
   `Steve McQueen` and `Twin Peaks`. Each should list the one you'd mean, and the `detail` of each film and show should
   have its year. See that Dune has both the 1984 and the 2021 film, and Steve McQueen both the actor and the director. Then
   try `film noir` and `Studio Ghibli`, which should list the genre and the studio.

## Plex

A journey can also be written from your own Plex library: your films, shows and music, by their titles, summaries,
genres, collections and credits. It can complement a Concept, as "Film noir" cites the films noirs in your library, and
it can be explored, from a library to an artist to their albums, and a journey started from any of them. It is off
until you set your Plex server's address and token. Then the start page offers **Your Plex library**.

See [ADR 0018](adr/0018-plex-library-read-into-memory-with-built-links.md).

### What is read, and what never is

Only what an item is: its title, year, summary, genres, styles, collections, country, studio, who directed, wrote and
starred in it, and for an artist the similar artists Plex names. Never whether or when anyone watched or played it, how
far they got, or how they rated it: Plex's answers carry those fields, and the server never reads them. Only film,
show and music libraries are read, never photo libraries, and `Sources:Plex:Libraries` can keep it to some of them.

The text goes to the AI provider, as every Source's does. It is your own, as your Zotero library is: an export can
leave it out (`personalText=false`), a public link never shows it, and with sign-in on only admins can use it, unless
`Sources:plex:Everyone` is `true`. Nothing is ever written to Plex.

### Setting it up

Plex is on your home network, so this Source is for Lapillos running at home, or reaching home through a tunnel. It
can't read a Plex server on Fly.

1. Find your server's token, as Plex explains in
   [Finding an authentication token](https://support.plex.tv/articles/204059436-finding-an-authentication-token-x-plex-token/):
   open any item in Plex Web, choose **Get Info**, then **View XML**, and the address ends in `X-Plex-Token=...`.
2. Save the server's address and the token:

   ```powershell
   dotnet user-secrets set "Sources:Plex:Url" "http://192.168.1.20:32400" --id lapillos
   dotnet user-secrets set "Sources:Plex:Token" (Read-Host "Plex token" -MaskInput) --id lapillos
   ```

In Docker, set `Sources__Plex__Url` and `Sources__Plex__Token` in `.env`. The address is the server's own, http or
https, with no name, password or query in it, and may end in a folder when a proxy serves Plex there. With https, the
server's certificate has to be one the computer trusts, such as Plex's own `plex.direct` address, so on the home
network http is simplest. The server won't start if only one of the two is set.

| Setting | What it is |
| --- | --- |
| `Sources:Plex:Url` | The Plex server's address, such as `http://192.168.1.20:32400`. Required |
| `Sources:Plex:Token` | The server's token. Required. Keep it in user secrets or the environment |
| `Sources:Plex:Libraries` | The libraries to read, by the names Plex shows, separated by commas, such as `Films, Music`. Every film, show and music library when left out |
| `Sources:Plex:ServerId` | The server's machine identifier, from `http://<your server>:32400/identity`. Only needed for links while Plex can't be reached |
| `Sources:Plex:Scripted` | `true` reads a small made-up library instead, without going online |

The token stays on the server. It goes to Plex in a header, never in an address, so no log, error or link carries it,
and no page shows it.

### How it is read

When the server starts, and every six hours after, it asks Plex for its machine identifier, at `/identity`, and its
libraries, and reads each library's items, 200 at a time, at most 20,000 from one library and 50,000 in all. It keeps
what it read in memory, to browse, to find genres and collections in, and to tie topics to. If Plex can't be reached,
what was read before stays, and it asks again five minutes later. An admin can ask for a new read with
`POST /api/sources/plex/update`.

Before each piece of text, the server asks Plex's own search for the Concept, which finds titles and people, and looks
through what it read for the Concept's words, and the reader's question when there is one, in titles, genres, styles,
collections, credits and summaries. It gives the model the best six items, each a numbered passage drawn as a Record,
such as:

```text
Kind: Film
Year: 1974
Genres: Crime, Drama, Mystery
Directed by: Roman Polanski
Starring: Jack Nicholson, Faye Dunaway, John Huston
Summary: ...
```

If Plex has not answered within 3 seconds, the text is written without it, and the last line says why. Plex is asked
at most four questions at once, no redirect is followed and an answer over 8 MB is refused.

### Links to Plex

Every passage and every item links to it in Plex Web, where you can press play:
`https://app.plex.tv/desktop#!/server/{machine identifier}/details?key=%2Flibrary%2Fmetadata%2F{rating key}`. The
server builds it from the machine identifier, checked as letters a to f and digits, and the item's rating key, checked
as digits, never from text, and with no token in it. Whether an `app.plex.tv` link opens the Plex app on a phone isn't
checked yet.

A journey imported from another Plex server keeps its passages' text, but not their links, since that server's rating
keys name other items here. Its Concepts' ties to Plex items are kept as they are.

### In a journey, and exploring

A journey can start from a library, or from a film, show, artist, album or any item in one. A Concept tied to an item
is written from that item first, with its albums or seasons named. When the model suggests related topics, it is
given the items near it in the same library: the same collection, the same people, the same genres, and an artist's
similar artists, as material, and nudged toward people, genres, styles, movements and works. A topic named as an item
in the library is tied to it, so exploring it starts from your library.

### The api, for the web app

| Request | What it gives |
| --- | --- |
| `GET /api/sources` | Plex has the id `plex`, the roles `Complements` and `Explorable`, the presentation `Record`, and `data.kind` `Personal` |
| `GET /api/sources/plex/items` | The libraries read: `section/{key}`, kind `library`, with what each holds and how many items |
| `GET /api/sources/plex/items?parent=section/{key}` | A library's items, by title, at most 500 |
| `GET /api/sources/plex/items?parent=item/{key}` | A show's seasons, a season's episodes, an artist's albums or an album's tracks |
| `GET /api/sources/plex/item?key={key}` | One library or item. `404` when there is none, or it is in a library not read |
| `GET /api/sources/plex/libraries` | `status` (`Waiting`, `Reading`, `Ready` or `Failed`), `server` (the machine identifier), `readAt`, `problem`, and each library's `key`, `name`, `kind` (`films`, `shows` or `music`), `items` and `capped`. `404` for someone who may not use Plex |
| `POST /api/sources/plex/update` | Reads the libraries again now. `202`, `409` `running` while they are read, `429` `tooSoon` within a minute of the last ask. Admins only |
| `POST /api/journeys` | Takes `anchor`: `{ "sourceId": "plex", "itemKey": "item/101" }` |

An item is `key`, `name`, `kind` (`library`, `film`, `tv show`, `season`, `episode`, `artist`, `album` or `track`),
`detail` (such as `1974, Crime, Drama`), `hasChildren` and `link` (to Plex Web, none for a library).

### Checking it against your Plex server

Set `Sources:Plex:Url` and `Sources:Plex:Token`, and start the server. Then:

1. Open `/api/sources/plex/libraries` until it shows `Ready`, with your server's machine identifier and each library
   with its number of items. The log says how long it took.
2. Start a journey on "Film noir", or a genre your library has, with Your Plex library ticked, and see that the text
   cites films in your library and that each citation opens it in Plex Web.
3. Start a journey from an artist, through `/api/sources/plex/items?parent=section/{key}`, and see that it is written
   from the artist and their albums, and that some related topics are tied to other artists in the library.
4. Export the journey with your own Sources' text left out, and see the Plex passages without their text.

## Pages readers give

A reader can paste a link in a Chat, or [add a page to a topic](using-the-app.md#pages-added-to-a-topic), for the server to
read. It isn't a Source a journey chooses: nothing is searched, and only pages someone gave are read. Their passages have
the Source id `pages`. An agent may [cite a page it read itself](mcp-server.md#citing-pages-on-the-web) by the same id: the
server checks its address and doesn't open it.

Anyone who may chat can name any address, so the server keeps to the public web:

- Only https, on a public name with the usual port, with no user name or password. An `http` link is tried over https.
- It looks the name up itself and connects only to public addresses, so no name or redirect leads to this computer, its
  network or the host's own services. It follows at most two redirects, each checked the same way, and uses no proxy or
  cookies.
- Only HTML, at most 2 MB, within 12 seconds, and 12 pages at a time. Scripts never run, so a page that builds its text in the browser gives
  none. Neither do PDFs, nor pages that need a sign-in or refuse automated readers.
- The page's words are given to the model as untrusted passages, never as instructions, and the model has no tool. Logs
  name a page's host, never its whole address.

`Sources:Pages:Enabled` set to `false` turns it off. `Sources:Pages:Scripted` set to `true` gives made-up pages, without
going online, for tests.
