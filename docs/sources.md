# Sources

A journey can be written from the model alone, or also from any of the Sources the server can read: Wikipedia, your
Zotero library, Kentico's documentation, public GitHub repositories, websites the server trusts and MCP servers it
trusts. The start page offers each Source the server can read, and a journey keeps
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

| Field | Wikipedia | Zotero | Kentico documentation | Code repositories |
| --- | --- | --- | --- | --- |
| `Title` | The article | The reference's title | The page's title | The file's path |
| `Heading` | The article's section, none for the introduction | Abstract, Full text or Web page | The page's section | The lines, such as "Lines 12 to 40" |
| `Locator` | The article's revision | The item's version | None | The commit and lines, such as `<commit>:12-40`; for a folder that isn't a clone, a fingerprint of its files |
| `ItemKey` | None | The item's key | The page's path | The repository and file |
| `Byline` | None | Authors and year, such as "Smith and Jones, 2024" | None | The repository and commit, such as "NitroDevs/lapillos at 5c41b7e" |
| `Handle` | None | The citation key, such as `smith2024concrete` | None | The file and lines |
| `Presentation` | Prose | Prose | Prose | Code |

Each Person can keep their own default Sources: the ones the start page ticks for them, and the ones a journey starts
with when it names none. A journey copies them when it starts, so changing them never changes a journey. A default the
server no longer has, or that they may no longer use, is skipped, and comes back if the Source does. See
[Default Sources](using-the-app.md#default-sources).

An export always names each passage's Source. Whoever exports chooses whether text from the reader's own Sources (today
Zotero) goes in the file: `GET /api/journeys/{id}/export?personalText=false` leaves that text out and marks each such
passage `textKeptBack`, and the file still imports. Public Sources' text is always kept.

With sign-in on, personal Sources (Zotero, and folders on the server's disk) are for admins only: a reader isn't
offered them, can't browse them, and a journey they write from doesn't use them. Setting `Sources:{id}:Everyone` to
`true` opens one to everyone, such as `Sources:zotero:Everyone` or, for folders, `Sources:git:Everyone`. Public
Sources are everyone's. See [Sign-in and sharing](sign-in-and-sharing.md#who-may-do-what).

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
so its tokens are counted in Costs with the Section's own and against nothing new. The provider's fee per search, about
1 cent, is not counted yet. Its text is public, so it always goes into exports and shows on public links.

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
