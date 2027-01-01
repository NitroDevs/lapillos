# Security

What the server does to keep journeys, keys and spending safe. For the deployed setup's sign-in, see
[Deploying](deploying.md).

## Keys

Keys are kept in .NET user secrets or environment variables, never in `appsettings.json` or the repo. They stay on the
server: no page shows them, and error messages name the provider, never the key. Lapillos ignores the providers' usual
environment variables, such as `OPENAI_API_KEY`, so it never spends from an account you didn't choose for it. See
[AI providers](ai-providers.md).

## Requests from other sites

The server refuses any request to `/api` that another site's page made, answering 403, so that a page open in the same
browser can't start, change, delete, export or import a journey, switch the AI model, or ask for writing, with your
sign-in. It goes by the `Sec-Fetch-Site` header that browsers send, or by `Origin` where only that is sent. A request
with neither, such as one from `curl`, didn't come from a page and is let in. Pages of the web app still open from a
link anywhere.

With sign-in on (`SignIn:Mode` `Access` or `Links`), every request to `/api` that changes something, anything but `GET`
or `HEAD`, must also carry `X-Requested-With: XMLHttpRequest`, which the web app sends and which another site's page
can't add without the browser asking the server first. Without it the answer is 403 `requestRefused`, also for `curl`.

Passkeys, in Links mode, let a Person sign in again without a link. The server checks each with ASP.NET Core's own
passkey handler, against `SignIn:PublicUrl`'s host and origin, with a fresh challenge it keeps for 5 minutes and
accepts once. A session can add a passkey only in its first 10 minutes, so that a copied cookie can't leave one behind.
See [Sign-in and sharing](sign-in-and-sharing.md#passkeys).

Public links are the one way in without signing in: `GET` only, under `/api/public`, for the journey whose 256-bit
token is in the address, with personal text left out, no names, and no call to the AI. They have their own limit per
client, and another for Assets' files, are never kept by shared caches (browsers ask again each load, by ETag) or
indexed, and send no `Referer` on. With Access on, the server lets through only those paths and the web app's own files
without a token. See [Sign-in and sharing](sign-in-and-sharing.md#public-links).

The [Public list](sign-in-and-sharing.md#the-public-list), at `/api/public/journeys`, tells anyone which journeys their
owners put on it, at an address each that stops when the journey is taken off. It never tells a public link, whose a
journey is, or anything of its content that the public link keeps back.

The limits per client tell visitors apart through a Cloudflare Tunnel or on the server's own port. Behind Fly's proxy every
request comes from the proxy's address, so everyone shares each limit, unless `CloudflareProxy:Secret` is set. A rule in
Cloudflare then adds the same secret to each request, in `X-Lapillos-Proxy-Secret`, and the server believes the visitor's
address in `CF-Connecting-IP` only beside it. Anyone who reaches Fly without going through Cloudflare doesn't have the secret,
so they share a limit and can't pose as someone else. See
[Telling visitors apart](deploying.md#telling-visitors-apart). An IPv6 visitor counts by the first 64 bits of the address,
as they can choose the rest.

## Personal and public text

A Section, a Passage or an Asset marked personal, and every Passage from a personal Source, stays out of a public link, an
export without personal text and what an agent reads through a token that doesn't include it. Only the journey's owner
decides what a public link shows, in the app or through their own agent.

- **The mark follows the text.** A Section carried unchanged into another Version has one mark in all of them, and
  bringing back an earlier Version publishes nothing that was personal.
- **Assets start personal**, whoever supplies them. A Diagram copied from a personal Section can be made public only while
  that Section is in its Concept's current text and public. After that the two have marks of their own: hiding the
  Section again doesn't hide the Diagram.
- **What a mark can't do.** The AI's text may say in other words what a personal Passage said. The app says so where a
  public link is turned on.
- **People who may read a shared journey** see its personal text in the app, as it is shared with them. The mark is for a
  public link, exports and agents.

A Person's overview counts only what is their own, and is given to nobody else.

## Text from outside

The model's text, every Source's passages, and imported journeys can all carry words someone else wrote, so
none of it can put a link or an image on the page. Links and images in a Concept's text show as plain words, raw HTML
is left out, and a citation opens only when its number is one of the passages the server keeps for that text. The only
links are the ones the server builds or checks, each on a host its Source names, such as Wikipedia's articles and
Wikimedia's file pages, or on a site or host the server's settings trust. Passages reach the model
marked as untrusted, and every prompt says that names and earlier text are material, not instructions. When
[citations are checked](using-the-app.md#checking-citations), a passage written to vouch for itself can at most keep its own
number or cost another passage its own: the server accepts only words that are in the passage, and only ever takes numbers out. A journey's goal,
which an imported file can carry, is fenced the same way, and is one line of at most 300 characters with no web address.

What reaches the map is kept short: a topic name is one line of at most 60 characters with no web address in it (200
for the one a journey starts with), a reason at most 80, a summary at most 160 and a Cross-link's label at most 60.
The model's names that break these are left out, and an imported journey that breaks them is refused, saying which.

## Files from outside

Readers and agents can keep images and PDFs with a journey, as [Assets](using-the-app.md#assets), and an imported journey
can carry them. The server treats each as something a stranger made:

- **By its bytes.** It takes JPEG, PNG, GIF, WebP and PDF for what their bytes say they are, whatever the name or type
  says, and refuses anything else, SVG and HTML included. An image is measured, never drawn, and is at most 16,384 pixels
  a side and 50 million in all.
- **A PDF is followed, not run.** The server reads its cross-reference tables, its catalogue and the entry of every page
  it lists, to refuse one that is encrypted, damaged or missing a page. It doesn't read what is on a page then, and never
  draws it. The numbers and entries it follows, and what it unpacks, are held to limits, so that a small file can't cost
  much time or memory. It isn't checked for viruses or for scripts of its own.
- **A PDF's text is read apart.** When a question is asked of a PDF, or an agent searches it, another project's code reads
  the words on its pages, in a process of its own, without the server's keys and settings, one at a time, with its .NET
  heap held to 96 MB, for at most 40 seconds. Only text comes back, at most a million characters. It reaches the model
  marked as untrusted, as every Passage does, and only its start and the parts closest to the question. One that couldn't be
  read isn't tried again for 5 minutes.
- **A map is a place, not a link.** A [Map Asset](using-the-app.md#map-assets) keeps a place or coordinates. A pasted Google
  Maps link is read for those and dropped, without being opened, so the server never follows an address someone gave. The
  link a reader opens is built by the server, always on `www.google.com`, with the place escaped in it. The page loads
  nothing from Google.
- **Limits.** 5 MB a file, 50 Assets and 12 MB a journey, and `Assets:TotalMegabytes` (200) for the server.
- **Kept apart.** Files are stored under ids the server makes, in a folder beside the database, or where `Assets:Folder` puts it,
  never under a name someone gave.
- **Sent so that it can't act as the app.** A file goes out with the type its bytes had, `X-Content-Type-Options: nosniff`
  and a content security policy of `default-src 'none'; sandbox`, to those who may read the journey, or on its public
  link once it is public.

An imported journey is at most 20 MB, is checked whole before anything is saved, and gets ids of its own. A file it only
names by reference is read only where the Person who imports it may read it.

## Diagrams

The server draws a Diagram only when its text is a simple flowchart, sequence diagram or timeline of at most 4,000
characters, with no configuration, address, markup or styling. The renderer is another project's code, so it runs in a
process of its own, without the server's keys and settings, for at most 5 seconds, two at a time. Its .NET heap is held to
64 MB; the process as a whole takes somewhat more. What it draws is used only if it holds nothing but plain shapes and
text, and the web app shows it as an image, in which no script runs.

## Agents

`/mcp` is off unless `Mcp:Enabled` is on. Each call needs an agent token, which the server keeps only as a hash, and is
its Person's, with their rules: 404 for journeys they can't read, 403 on one shared to read, 423 under someone else's
lock. It refuses plain HTTP unless the app is local or `SignIn:AllowHttp` is on, a request with an `Origin` other than
the app's, so that a page can't use a token it found, and more than `Mcp:PerToken:PerMinute` calls a minute. Writing
needs a write token and `Mcp:Write`. What agents read leaves personal text out unless the token was made to include it,
and what they write is checked as an import is. An agent can change only what an agent wrote for the same Person, and
can make public what is personal only for the journey's owner, through a token that includes personal text. Calls that
send a whole file, or a whole journey either way, take turns, two at a time for all tokens, as each holds it several
times over in memory. With `Mcp:Sources`, agents also search the Sources the app holds, as their Person may in the app:
personal ones only with a token that includes personal text, never with a Source's key, token, path or address, and
within each Source's agent searches a minute. With `Mcp:Asks`, a Person's click can start their own agent's work: only
theirs, through a write token, with at most 10 asks open, and with nothing of a journey's text in the event that wakes it
([Exploring with your own agent](explore-with-your-own-agent.md#security)). See
[Lapillos as an MCP server](mcp-server.md).

## Content security policy

The server's answers carry a content security policy: the page loads scripts, styles, fonts and data from the app only,
images from the app and the hosts its Sources serve media from only, sound and film from those hosts only, and frames
nothing. A document, such as a PDF, opens as a link in a tab of its own, never in a frame. Each Source declares its hosts
in `src/Lapillos/MediaHosts.cs`: today only Wikipedia does, with `upload.wikimedia.org` and `thumb.wikimedia.org`. An
image, sound, film or document is kept, from Wikipedia or from an imported journey, only when its address is https on
a host its own Source declares. In development Vite serves the pages, so the policy applies only to the built app, as in
[One process](getting-started.md#one-process-as-when-deployed).

Apart from the AI provider, the server fetches only from these, each only when it is switched on:

- `en.wikipedia.org`, and Wikimedia's hosts for a Concept's picture.
- `api.zotero.org`, for a Zotero library.
- `docs.kentico.com/mcp`, for Kentico's documentation.
- `api.github.com`, and `codeload.github.com` for the one redirect a repository's archive takes, and for a local folder that is a clone of a public GitHub repository, the list of files at the commit checked out.
- The trusted websites in `Sources:Websites:Sites`, for pages their search found, following at most two redirects and
  only to those sites, and reading HTML only. Their search is a call to the AI provider, kept to those sites.
- The trusted MCP servers in `Sources:Mcp:Servers`, each at its one address and only through its one search tool.
- `www.wikidata.org`, `query-next.wikidata.org` and `api.tvmaze.com`, for films and TV. No redirect is followed: the one
  TVmaze answers a lookup with is read for the show's number alone. An answer over 8 MB is refused.
- The Plex server at `Sources:Plex:Url`, usually on the home network, for its identity, its film, show and music
  libraries, its search and the items in them. The token goes in the `X-Plex-Token` header, never in an address, a log
  or a link. No redirect is followed and an answer over 8 MB is refused. Fields on watching, ratings and play counts
  are never read.
- With Access on, the team's Access keys, and an offsite backup's storage when one is set.
- The mail server, when email is set.

It builds each address itself or checks it against the list, and follows no other redirect. Text from trusted websites
and MCP servers is treated like Wikipedia's: passages marked as untrusted for the model, no link or markup kept, and a
citation links only to a page on a site or host the settings trust.

## Access, checked by the server too

Access stops strangers at Cloudflare. The server checks again on every request, so that a tunnel left without Access,
or any other way in, still lets nobody through. Access adds a token to each request it lets through, in the
`Cf-Access-Jwt-Assertion` header, signed with your team's keys and naming your Access application. The server refuses
any request whose token is missing, expired, for another application or another team, or not signed with a key that
Cloudflare publishes at `https://<team domain>/cdn-cgi/access/certs`. It reads those keys when first needed, then each
hour, and again when a token is signed with a key it hasn't seen, as Cloudflare changes keys every 6 weeks. If it has
never been able to read them, it refuses everything with 503.

A refused request to the api is told why, as JSON with a `code` and a `message` the reader can be shown, and is never
stored by the browser:

| Status | `code` | When |
| --- | --- | --- |
| 401 | `signInExpired` | The token is missing, or has run out, and is otherwise Access's own for this app. Signing in again lets the reader go on. The response also has `WWW-Authenticate: CloudflareAccess` |
| 403 | `accessRefused` | Access didn't issue the token for this app, or it names an address not in `Access__AllowedEmails`. Signing in again doesn't help |
| 503 | `accessUnavailable` | The server can't read Access's keys, so it can't check anyone |

A page or file of the web app is refused with the status alone, 403 in place of 401.

**When the sign-in runs out while the app is open.** Usually Cloudflare, not the server, finds a sign-in that has run
out, and by default it answers an api request by redirecting it to its login page on another address, which a script's
request can't follow, so the request fails as if the network were down. Cloudflare answers 401 instead when the request
has the header `X-Requested-With: XMLHttpRequest`, as its session management guide says. So the web app sends that
header with every api request, and takes any 401 from `/api`, with the server's JSON or Cloudflare's own body, as "sign
in again": it says the sign-in has run out, and its Sign in again button loads the page again, which goes through
Cloudflare's login and comes back. A 403 or 503 from Access shows the server's message. Access's application session
lasts 24 hours unless you change it.

The email address in the token says who the reader is: the server finds the Person with that address, and refuses
anyone else with 403 `notInvited`, even when Access let them in. The name they gave goes on every Concept they start,
ask about or highlight, and other readers of a shared journey see it on those stones. With no sign-in, the name comes
from `Reader:Name` until it is changed in the app (see [Sign-in and sharing](sign-in-and-sharing.md)).

## Email

With `Email:Smtp` set, the server emails invites and, in Links mode, sign-in links, as in
[Sign-in and sharing](sign-in-and-sharing.md#email). It sends only through STARTTLS, except to a test server on this
computer, and won't start with a plain connection to any other host. Asking for a sign-in link answers the same whether
or not the address has an account, and the lookup and the mail happen afterwards, so the answer can't be used to find
out who does. Asking is limited per address, per client and per day for the whole app, so a stranger can't fill
someone's inbox or use up the sending account. The client is `CF-Connecting-IP` only when the request reached the
server from this computer, as `cloudflared`'s do in the container, or carries the secret that Cloudflare adds, so nobody
else can set it to dodge the limit. The SMTP password is a secret, kept as the keys are.

## Copies of the database

An admin can download a copy of the whole database, and the server can send one to your own storage each day, as in
[Copies of the database](backups.md). A copy holds every Person's name and email address, every journey, private ones
too, and the addresses of the public links that are on and of the journeys on the Public list. Agent tokens are in it only as hashes. Anyone who has a copy can
read all of that, so keep it as carefully as the server. The log says which admin downloaded one.

## Deleting the database

When the server starts with a database from another version, the api can delete or rename it, as in
[Database versions](database-versions.md). Those two requests go through the checks above, and have to name the
database's file. They are refused while the server uses its database, so a database in use is never deleted this way.
While the database is held the server can't tell who is an admin, so with sign-in on they, and downloading the held
database, also need the code that the server prints in its log when it holds the database.

## Refusing to start

So that a forgotten setting stops a deploy rather than runs it open, the server won't start, and says which settings
to fix, when `AllowedHosts` is empty or includes `*` (outside development, unless `AllowAnyHost` is `true`), when
Access is on without its settings, or when a sign-in setting can't be used, as in
[Sign-in and sharing](sign-in-and-sharing.md#settings). So the image won't start until `Access__TeamDomain`,
`Access__Audience` and `SignIn__PublicUrl` are set, or sign-in is turned off with `SignIn__Mode=None`, as the example of
[trying the image on your own computer](deploying.md#trying-the-image) does. It won't start either with a
`Database__WhenUnsupported` other than `Hold`, `Rename` or `Delete`.
