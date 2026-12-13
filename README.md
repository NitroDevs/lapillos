# Lapillos

A local, single-user app for exploring topics on a map. Name a Concept, read about it, then follow what
it touches: the map grows as you go.

![The Concept "Coffee" open as a card of text, with Caffeine, Coffee roasting, Sufism and Shade-grown coffee as coloured stones around it](docs/screenshots/reading.png)

## What it looks like

**The whole map.** Each stone is a Concept you explored, joined to the one it came from. The dashed lines are
Cross-links, which the AI finds between Concepts on different paths.

![The map of the Coffee journey: eight stones on two sides of Coffee, with Cross-links to Maillard reaction and Dhikr](docs/screenshots/map.png)

**Checking a source.** In a journey that uses Wikipedia, a number after a sentence shows what it draws on.

![The Concept "Magna Carta" with a citation open: a short note below the sentence quotes the Wikipedia passage](docs/screenshots/citation.png)

**The library.** Every journey is kept, by subject and by when you last added to it.

![The library: twelve journeys under Today, Past week and earlier, with a list of subjects on the left](docs/screenshots/library.png)

**On a phone.** The text fills the screen, and Related Topics follow it.

<p>
  <img src="docs/screenshots/phone-reading.png" width="32%" alt="The Concept Black holes on a phone, filling the screen" />
  <img src="docs/screenshots/phone-topics.png" width="32%" alt="The end of the same text, with Related Topics such as Quasars listed as buttons" />
  <img src="docs/screenshots/phone-library.png" width="32%" alt="The library on a phone, with dropdowns for subject, age and order" />
</p>

<sub>The journeys are samples, written by the app. The passage quoted from Wikipedia's article
[Magna Carta](https://en.wikipedia.org/wiki/Magna_Carta) is under
[CC BY-SA 4.0](https://creativecommons.org/licenses/by-sa/4.0/).</sub>

See [CONTEXT.md](CONTEXT.md) for the vocabulary used in the code and this document.

## Getting started

You need the .NET 11 SDK (11.0.101 or a later patch), Node 26 (26.15.0 or later), and an OpenAI API key. To write with Gemini instead, see
[Choosing the AI](#choosing-the-ai).

Save the key once. It is stored in .NET user secrets, outside this repo:

```powershell
dotnet user-secrets set "OpenAI:ApiKey" (Read-Host "OpenAI key" -MaskInput) --id lapillos
```

Install the web packages once:

```powershell
npm --prefix src/web install
```

Then run the server and the web app, each in its own terminal, and open http://localhost:5183:

```powershell
dotnet run --project src/Lapillos
```

```powershell
npm --prefix src/web run dev
```

To try the app without a key, start the server with the scripted model instead. It writes the same few
sentences for every Concept, and offers Related Topics from a fixed list, at no cost:

```powershell
dotnet run --project src/Lapillos -- --LanguageModel Scripted
```

Add `--Wikipedia:Scripted true` as well to try Use Wikipedia without going online: it gives the same two passages for
every Concept, and the scripted model cites the first. `--Zotero:Scripted true` does the same for
[Use my Zotero library](#zotero), with one made-up paper.

Each explored Concept makes two paid API calls. Journeys are saved as they grow. A Concept that is being written is
finished and saved even if you close the page.

## Choosing the AI

`LanguageModel` names the provider that writes when the server starts: `OpenAI` (the default), `Anthropic`, `Gemini`,
or `Scripted`. Each provider has its own key and model, and only the one chosen needs a key:

| Provider | Key | Model | Default model |
| --- | --- | --- | --- |
| OpenAI | `OpenAI:ApiKey` | `OpenAI:Model` | `gpt-6.2-sol` |
| Anthropic | `Anthropic:ApiKey` | `Anthropic:Model` | `claude-sonnet-5-5` |
| Gemini | `Gemini:ApiKey` | `Gemini:Model` | `gemini-3.8-flash` |

The models are set in `src/Lapillos/appsettings.json`. Keys never go there: keep them in user secrets. To write with
Gemini, create a key in [Google AI Studio](https://aistudio.google.com/apikey), save it, and choose Gemini:

```powershell
dotnet user-secrets set "Gemini:ApiKey" (Read-Host "Gemini key" -MaskInput) --id lapillos
dotnet user-secrets set "LanguageModel" "Gemini" --id lapillos
```

Anthropic's keys come from its Claude Console, and are saved the same way
as `Anthropic:ApiKey`.

Or choose it for one run only, with `dotnet run --project src/Lapillos -- --LanguageModel Gemini`.

Every setting can also come from an environment variable, with `__` in place of `:`, such as `Gemini__ApiKey` and
`LanguageModel=Gemini`. Lapillos reads the key only from these settings. It ignores `OPENAI_API_KEY`,
`ANTHROPIC_API_KEY`, `GEMINI_API_KEY`, `GOOGLE_API_KEY`, the providers' address variables and Google Cloud's
variables, so it never sends text, or spends, from an account you didn't choose for it.

The server won't start if `LanguageModel` names a provider it doesn't know, or one with no key or no model, and it says
which setting to fix. Keys stay on the server: no page shows them, and error messages name the provider, never the key.
Give Lapillos a key of its own, so its use is easy to see and to stop.

### Switching while it runs

Every provider with a key and a model can be switched to while the app runs, for every reader, without a restart. When
the server starts, it checks each key by looking up its model, which costs nothing, and each provider is then shown as
one of:

| State | Meaning |
| --- | --- |
| `Checking` | Its key is being checked. |
| `Ready` | Its key was accepted. It can be switched to. |
| `NotAccepted` | It refused the key, or doesn't offer the model. Change the key or model in the settings and restart. |
| `OutOfQuota` | The account is out of credit or quota. Add credit, or wait for the quota to reset, then Retry. |
| `Unavailable` | It couldn't be reached, or had a problem of its own, when last checked. |

Only a `Ready` provider can be switched to. A check older than five minutes, or one that found the provider
unavailable, is made again before switching. The choice is kept in a small file next to the database
(`lapillos.model-choice.json`), so it lasts after a restart. Changing `LanguageModel` starts again from the provider
it names.

Nothing switches by itself. When the provider writing runs out of credit or quota, the reader is told, with an error
whose `code` is `outOfQuota`, and chooses another ready provider, or adds credit and presses Retry. Retry checks the key
again, and for a provider out of quota also asks it for a few words, which costs a small fraction of a cent and counts
against the [writing limit](#limiting-what-it-costs). One provider can be retried every ten seconds at most.

The web app uses these endpoints:

| Request | What it does |
| --- | --- |
| `GET /api/models` | Each provider, its model and state, and which one writes now |
| `PUT /api/models/current` with `{ "provider": "Anthropic" }` | Switches; `409` with the list if it isn't ready, `404` if it has no key |
| `POST /api/models/{provider}/test` | Retry; `429` if pressed again within ten seconds |

With `LanguageModel` set to `Scripted`, setting `Scripted:Spare` to `true` adds a second scripted provider to switch
to, and a Concept whose name contains "out of quota" fails as a provider out of quota would. Both cost nothing, so the
switch and Retry can be tried without a key.

**Gemini's free tier.** A Google AI Studio key can be on the free tier or the paid tier. On the free tier, Google may
use what is sent to it, here the Concepts, your questions and any Wikipedia or Zotero passages, to improve its products. On the
paid tier it doesn't. Which to use is your choice. See [Google's pricing page](https://aistudio.google.com/docs/pricing)
for the terms of each.

## Limiting what it costs

The server limits how much it asks the model to write, for the whole app, whoever asks: at most 4 requests at once and
60 in any hour. These are the requests to explore a Concept, tell more about it, suggest more Related Topics, answer a
question about it, make part of an answer a topic of its own, or make highlighted words a topic, and each costs
money. Asking again for an answer's topic, once it has one, is not counted, and neither is highlighting words that
were highlighted in that Concept before, since the model isn't asked. Over the limit, the request is refused before
anything is written, and the app says to try again in a few minutes. Starting, reading, searching, exporting, importing and deleting journeys are not limited, and importing never asks the model. Change the limits in
`WritingLimit` in `src/Lapillos/appsettings.json`, or with `--WritingLimit:PerHour` and `--WritingLimit:AtOnce`.

**Before the first deploy, also set a spend limit in OpenAI.** Give Lapillos its own OpenAI project and key, set the
project's monthly budget, and test that it stops requests with a tiny amount first. The app's limit counts requests,
not money, and cannot stop a key used somewhere else.

## Requests from other sites

The server refuses any request to `/api` that another site's page made, answering 403, so that a page open in the same
browser can't start, change, delete, export or import a journey, or ask for writing, with your sign-in. It goes by the
`Sec-Fetch-Site` header that browsers send, or by `Origin` where only that is sent. A request with neither, such as
one from `curl`, didn't come from a page and is let in. Pages of the web app still open from a link anywhere.

## Text from outside

The model's text, Wikipedia's and Zotero's passages, and imported journeys can all carry words someone else wrote, so
none of it can put a link or an image on the page. Links and images in a Concept's text show as plain words, raw HTML
is left out, and a citation opens only when its number is one of the passages the server keeps for that text. The only
links are the ones the server builds, to Wikipedia's articles and Wikimedia's file pages. Passages reach the model
marked as untrusted, and every prompt says that names and earlier text are material, not instructions.

What reaches the map is kept short: a topic name is one line of at most 60 characters with no web address in it (200
for the one a journey starts with), a reason at most 80, a summary at most 160 and a Cross-link's label at most 60. The
model's names that break these are left out, and an imported journey that breaks them is refused, saying which.

The server's answers carry a content security policy: the page loads scripts, styles, fonts and data from the app only,
images from the app and the hosts its Sources serve media from only, and frames nothing. Each Source declares its
hosts in `src/Lapillos/MediaHosts.cs`: today only Wikipedia does, with `upload.wikimedia.org` and `thumb.wikimedia.org`. An image is kept, from
Wikipedia or from an imported journey, only when its address is https on a host its own Source declares. In development Vite serves the pages, so the
policy applies only to the built app, as in [One process](#one-process-as-when-deployed). Apart from the AI provider, the
server fetches only from `en.wikipedia.org`, `api.zotero.org` and, with Access on, the team's Access keys, at addresses it builds itself, and
never follows a redirect.

## One process, as when deployed

Once the web app is built, the server serves it too, so no Vite dev server is needed. This is how the app runs once
deployed:

```powershell
npm --prefix src/web run build
dotnet run --project src/Lapillos -- --webroot ../web/dist
```

Then open http://localhost:5180. The server serves the web app only when its web root holds an `index.html`: `wwwroot`
next to the server, or the folder given by `--webroot`. Otherwise it answers only under `/api`, as in development.

## Deploying

The plan, from [the hosting report](docs/research/hosting.md): one container on Fly.io with a small disk, reached only
through a Cloudflare Tunnel, with Cloudflare Access letting in one email address. Nothing here has been deployed yet.

The `Dockerfile` builds the web app and the server into one image, with `cloudflared`, the tunnel program. Inside the
container the server listens only on `localhost:8080`, so only the tunnel reaches it, and the database is
`/data/lapillos.db`, on Fly's disk. `fly.toml` gives the app no public port. GitHub Actions builds the image and checks it
with `deploy/check-image.sh` on every push, but never pushes or deploys it.

To build the image and try it on your own computer, with the scripted model, at http://localhost:8080:

```powershell
docker build --tag lapillos .
docker run --rm -p 8080:8080 -e ASPNETCORE_URLS=http://+:8080 -e LanguageModel=Scripted -e Access__Enabled=false -v lapillos-try:/data lapillos
```

The journeys are kept in the Docker volume `lapillos-try`, so they are still there the next time you run it. Without
`-v`, `--rm` deletes them when the container stops. `docker volume rm lapillos-try` throws them away. To keep it running
on a home network instead, see [Hosting at home](#hosting-at-home).

### Settings the container reads

| Setting | What it is |
| --- | --- |
| `OpenAI__ApiKey` | The OpenAI key. A secret |
| `TUNNEL_TOKEN` | The Cloudflare Tunnel's token. A secret. Without it, `cloudflared` doesn't start |
| `AllowedHosts` | The address people use, such as `lapillos.example.com`. Until it is set, every request through the tunnel is refused. The server won't start if it is empty or `*` |
| `Access__TeamDomain` | Your Cloudflare Zero Trust team domain, such as `myteam.cloudflareaccess.com` |
| `Access__Audience` | The Access application's Application Audience (AUD) tag |
| `Access__AllowedEmails` | Optional. Email addresses, separated by semicolons. If set, the server lets in only these, whatever Access allows |
| `Access__Enabled` | `true` in the image. Only a setup without Access, such as the one at home, sets it to `false` |
| `WritingLimit__PerHour`, `WritingLimit__AtOnce` | The limits on writing, if not 60 and 4 |
| `Zotero__Library`, `Zotero__ApiKey`, `Zotero__FullText` | Optional. The Zotero library to write from, as in [Zotero](#zotero). The key is a secret |
| `Backup__Enabled`, `Backup__Endpoint`, `Backup__Bucket`, `Backup__AccessKeyId`, `Backup__SecretAccessKey` | Optional. Where to keep copies of the database, as in [Copies of the database](#copies-of-the-database). The secret access key is a secret |

### Access, checked by the server too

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
has the header `X-Requested-With: XMLHttpRequest`, as its session management guide says. So the web app has to send that
header with every api request, and take any 401 from `/api`, with the server's JSON or Cloudflare's own body, as "sign in
again": a reload of the page goes through Cloudflare's login and comes back. Access's application session lasts 24 hours unless you
change it.

The email address in the token names the reader: it is kept on every Concept they start, ask about or highlight, and
other readers of a shared journey see it on those stones. With Access off, the name comes from `Reader:Name` instead
(see [Sharing journeys](#sharing-journeys)).

### Refusing to start

So that a forgotten setting stops a deploy rather than runs it open, the server won't start, and says which settings
to fix, when `AllowedHosts` is empty or includes `*` (outside development, unless `AllowAnyHost` is `true`), or when
Access is on without its settings. So the image won't start until `Access__TeamDomain` and `Access__Audience` are set,
or Access is turned off with `Access__Enabled=false`, as the example of trying it on your own computer does.

### First deploy

These steps are yours: they need your accounts, your domain and your card.

1. **OpenAI.** Make a project just for Lapillos, with its own key, and set the project's monthly budget. Test that the
   budget stops requests, with a tiny amount, before going on.
2. **Domain.** Have a domain on Cloudflare. Access needs one.
3. **Tunnel.** In Cloudflare Zero Trust, under Networks, Tunnels, create a tunnel of type Cloudflared and copy its
   token. Add a public hostname, such as `lapillos.example.com`, with the service `HTTP` and `localhost:8080`.
4. **Access.** Under Access, Applications, add a self-hosted application for that hostname, with one policy: Allow,
   Include, Emails, your address. Use the one-time PIN as the login method. In its cookie settings, turn on HttpOnly
   and set SameSite to Lax. Turn on the tunnel's "Protect with Access" for the hostname too. Protect the email account
   with two-factor sign-in, because it becomes the key.

   Then note the two values the server needs. The **Application Audience (AUD) tag** is under Zero Trust, Access
   controls, Applications: choose Edit on the application and copy it from Additional settings. The **team domain** is
   your team name followed by `.cloudflareaccess.com`. It is the address of Access's login page, so you can also copy it
   from there when you test the login.
5. **Fly.** Install `flyctl` and sign in with `fly auth login`, adding a card for the monthly allowance. Choose an app
   name, put it in `fly.toml` as `app`, then create the app, its disk and its secrets, and deploy one machine:

   ```powershell
   fly apps create <your-app-name>
   fly volumes create lapillos_data --region ord --size 1
   fly secrets set --stage OpenAI__ApiKey=<key> TUNNEL_TOKEN=<token> AllowedHosts=lapillos.example.com `
     Access__TeamDomain=<team>.cloudflareaccess.com Access__Audience=<aud-tag>
   fly deploy --ha=false
   ```

   `--ha=false` keeps it to one machine: only one may use the database.
6. **Check it.** Open the address on your phone. You should get Cloudflare's login page first, then the app. `fly logs`
   shows the server and the tunnel, including each request the server refused and why. If the app answers 403 after
   you signed in, check the AUD tag and team domain against the dashboard.

Fly keeps a daily snapshot of the disk for 5 days, which is not a backup kept anywhere else. To keep copies off Fly
too, see [Copies of the database](#copies-of-the-database). Not yet tested anywhere: the whole path through Fly, the tunnel and Access, the server's check of a
real Access token, streaming through it, and whether 512 MB is enough for both programs.

## Hosting at home

Lapillos can run on a computer at home, such as a home lab server, for the people on the same network. `compose.yaml`
builds the image from this repo, since none is published, keeps the database in a Docker volume, and makes the app
reachable on port 8080 of that computer.

**What this setup is.** There is no sign-in. `compose.yaml` turns off the server's check of Cloudflare Access, which
the image otherwise turns on, as there is no Access at home. Everyone who can reach the port shares one set of journeys
and one OpenAI key, and can read, export and delete any journey. The only limit on spending is the writing limit, 60
requests an hour and 4 at once for everyone together, so give Lapillos its own OpenAI project with a monthly budget, as
in [Limiting what it costs](#limiting-what-it-costs). It is plain HTTP, not HTTPS, so anyone on the network can read
what passes between a browser and the server. **Keep it off the public internet**: don't forward the port on your
router. To reach it from outside your home, use the Cloudflare Tunnel and Access setup in [Deploying](#deploying),
never a tunnel alone, and turn the server's Access check back on with `Access__Enabled=true` and Access's settings in
`.env`.

You need Docker with Compose 2.24 or later (Docker Desktop, or Docker Engine with the compose plugin), git, and an
OpenAI API key.

1. Get the code and make your settings file:

   ```bash
   git clone https://github.com/NitroDevs/lapillos.git
   cd lapillos
   cp .env.example .env
   ```

2. In `.env`, set `OpenAI__ApiKey`, and set `AllowedHosts` to every name and address people will type to reach it,
   separated by semicolons, without `http://` or the port: for example `localhost;homelab.local;192.168.1.20`. The server
   refuses a request for any other name, with "Bad Request". This also guards against some attacks from other websites
   open in the same browser, so the server won't start with `*`. It also refuses api requests that other websites' pages
   make. Git ignores `.env`, and it is not copied into the image.
3. Build and start it:

   ```bash
   docker compose up --detach --build
   ```

4. Open `http://<the computer's name or address>:8080` on a phone or another computer. If it doesn't load, check the
   name is in `AllowedHosts`, and that the computer's firewall lets in port 8080. `docker compose logs` shows the server.

It starts again by itself when Docker does, such as after the computer restarts, as long as Docker starts with the
computer, and unless you stopped it with `docker compose stop` or `down`. To use another port, set `LAPILLOS_PORT` in
`.env`. To try it first without a key, set `LanguageModel=Scripted` there instead.

### Where the journeys are kept

The database is in the Docker volume `lapillos_data`, mounted at `/data` in the container. It stays when the container
is stopped, removed or rebuilt. `docker compose down --volumes` deletes it, and every journey with it.

Nothing copies it anywhere else, unless you turn on [Copies of the database](#copies-of-the-database), which works at
home as on Fly, with the same settings in `.env`. To make a copy by hand instead, stop the server first, so that the
copy is complete, then copy the whole folder:

```bash
docker compose stop
docker compose cp lapillos:/data ./lapillos-copy
docker compose start
```

To put a copy back, replacing everything saved since:

```bash
docker compose down --volumes
docker compose create
docker compose cp ./lapillos-copy/. lapillos:/data
docker compose start
```

### Getting a newer version

Get the new code, and see whether it changes what is stored:

```bash
git pull
git diff --stat ORIG_HEAD HEAD -- src/Lapillos/Migrations
```

If that lists nothing, build and start the new version:

```bash
docker compose up --detach --build
```

If it lists files, the saved journeys can't be kept. While Lapillos is a prototype, a change to what is stored replaces
the database's single migration, with no way to upgrade a database made before it (see [Database](#database)). With the
old database, the new server stops as it starts, and Docker keeps restarting it. The old version is still running, so
export any journey you want to read later now, then delete the database and start the new version:

```bash
docker compose down --volumes
docker compose up --detach --build
```

Instructions for upgrading without losing journeys come once migrations are kept from one version to the next.

## Copies of the database

The server can keep copies of the database somewhere else, in storage that speaks S3's API, such as Cloudflare R2, so
that losing the disk it runs on loses no more than a day. It is off unless `Backup__Enabled` is `true`. It works the same
on Fly and at home.

Once a day it makes a copy with SQLite's `VACUUM INTO`, which writes the database as it stood at one moment while the
server goes on writing, checks that SQLite reads the copy back whole, compresses it, and puts it in the bucket as
`lapillos/lapillos-<date>-<time>Z.db.gz`, in UTC. It keeps the newest 14 and deletes older ones. It counts the day from
the newest copy in the bucket, so restarting the server doesn't make one each time. The first look at the bucket is a
minute after the server starts. A copy that fails is tried again an hour later. The logs (`fly logs`, or
`docker compose logs` at home) say each copy made and each failure, with the storage's reason, such as `AccessDenied`.

A copy holds every journey and the email address or name of each reader on them. R2 keeps it encrypted on its disks.
Anyone with the bucket's key can read it.

| Setting | What it is |
| --- | --- |
| `Backup__Enabled` | `true` to make copies. The server won't start with it on and any setting below missing |
| `Backup__Endpoint` | The storage's S3 address. For R2, `https://<account id>.r2.cloudflarestorage.com` |
| `Backup__Bucket` | The bucket's name |
| `Backup__AccessKeyId`, `Backup__SecretAccessKey` | The bucket's API token. The secret access key is a secret |
| `Backup__Region` | Optional. `auto`, which is all R2 has. Another storage may need its own |
| `Backup__Prefix` | Optional. The folder in the bucket, if not `lapillos/`. Nothing else in it is deleted |
| `Backup__Every` | Optional. How often, if not `1.00:00:00`, a day. At least `01:00:00` |
| `Backup__Keep` | Optional. How many copies to keep, if not 14 |

A database of a few megabytes, copied daily, is far inside R2's free allowance of 10 GB stored a month. Making a copy
lists the bucket and puts one file, and deleting one is free. R2 charges nothing to download a copy.

### Setting it up

These steps are yours, in your Cloudflare account. Nothing here has been tried against R2 itself yet.

1. **Bucket.** In the Cloudflare dashboard, open R2 object storage, and create a bucket, such as `lapillos-backups`. Leave
   it private, with no public access. Note your account ID, shown on the R2 overview page.
2. **Token.** On the R2 overview page, next to API Tokens, choose Manage, then create an Account API token with the
   permission Object Read & Write, for that one bucket only. Copy the Access Key ID and the Secret Access Key at once:
   the dashboard doesn't show the secret again.
3. **Settings.** On Fly:

   ```powershell
   fly secrets set Backup__Enabled=true Backup__Endpoint=https://<account id>.r2.cloudflarestorage.com `
     Backup__Bucket=lapillos-backups Backup__AccessKeyId=<access key id> Backup__SecretAccessKey=<secret access key>
   ```

   Setting secrets restarts the machine. At home, put the same five settings in `.env`, then
   `docker compose up --detach`.
4. **Check it.** A minute or two later, the logs say `Copied the database to lapillos-backups/lapillos/...`, and the
   bucket shows the file. If the logs say the storage refused, check the token's bucket and the account ID in the
   address.

If the logs say an old copy couldn't be deleted, the token can't delete. The copies are still made, so either give the
token Object Read & Write again, or let R2 delete them: in the bucket's Settings, under Object Lifecycle Rules, add a
rule for the prefix `lapillos/` that deletes objects after 14 days.

### Putting a copy back

When the server starts, it puts back a copy left in the database's folder as `restore.db.gz` or `restore.db`, before it
opens the database. The database it replaces is kept beside it as `lapillos.db.before-restore`, until the next time a
copy is put back. A copy made by an older version, with a different database layout, can't be read by a newer one (see
[Database](#database)).

1. Download the copy you want from the bucket, in the dashboard.
2. On Fly, put it on the disk and restart:

   ```powershell
   fly ssh sftp shell
   put lapillos-20261213-045254Z.db.gz /data/restore.db.gz
   ```

   Leave the sftp shell with Ctrl+D, then run `fly apps restart <your-app-name>`. At home:

   ```bash
   docker compose cp lapillos-20261213-045254Z.db.gz lapillos:/data/restore.db.gz
   docker compose restart
   ```

3. The logs say `Put back the database from restore.db`. If they say it couldn't be put back, the database is as it was.

## Wikipedia

Tick **Use Wikipedia** when starting a journey to have its text written from Wikipedia. It is off by default, and a
journey keeps the choice it started with. Before each piece of text, the server searches English Wikipedia for the
Concept, leaves out disambiguation pages, and gives the model the best match's article in short numbered passages,
with the next two matches' introductions, about 12,000 characters at most. The model cites a passage by its number,
and the server removes any number it did not hand out. Select a number to see the part of the passage closest to the
sentence. That part is picked by shared words, in the browser, so it can miss: the whole passage is under Sources, below
the text, with every article cited, its address, and a link to it as it was read. The last line says what was really used.

If Wikipedia has not answered within 3 seconds, the text is written from the model alone. The last line then says why:
it took too long, couldn't be reached, or asked the app to slow down. The server's log has the details. Wikipedia is
asked one question at a time, at en.wikipedia.org only, as Wikimedia asks. It also asks clients to say who they are:
the app sends `Lapillos/0.1 (+contact)`, with the contact from `Wikipedia:Contact` in `src/Lapillos/appsettings.json`,
the project page by default. Clients that don't identify themselves are allowed far fewer requests.

The card also shows the article's main image, if it has one that may be used freely and the text cites the article, with
its author and licence, and a link to its page. The app keeps only the image's address: your browser loads it from
Wikimedia each time you open the card.

Passages are Wikipedia's text, under CC BY-SA 4.0. The model is asked to put them in its own words, and each passage
shown links to its article.

## Zotero

A journey can also be written from your own Zotero library: the papers and books you have collected, read through
[Zotero's Web API](https://www.zotero.org/support/dev/web_api/v3/start). It is off until you set a library and a key.
Then the start page offers **Use my Zotero library**, beside Use Wikipedia, and a journey keeps the choice it started
with.

Before each piece of text, the server searches the library for the Concept, as Zotero's own search box does in
"Everything" mode. When the whole name finds nothing, it searches for a few of the name's words, each on its own, such
as "predictive" and "churn" for "Predictive churn modeling". Zotero lists matches with the last changed first, as it has
no order by relevance, so the server ranks them itself: by the words of the Concept and your question in each
reference's title, abstract and tags, rarer words counting for more. It gives the model the best three's abstracts, each
as a numbered passage.
With both sources on, Wikipedia's passages come first and the library's follow, in one set of numbers. A citation of a
reference shows its title, its authors and year, such as "Smith and Jones, 2024", and its citation key, so that you can
find it in Zotero or cite it in LaTeX. References have no links. Notes and annotations are never read, and nothing is
ever written to the library.

**Setting it up.** The library is read online, so it has to be synced to zotero.org (Zotero's Sync settings, with
"Sync full-text content" on if you want full text):

1. Create a key at https://www.zotero.org/settings/keys/new. Give it **Allow library access** only. Leave notes access
   and write access off. For a group library, give it read access to that group.
2. That page shows **Your user ID for use in API calls**. It is a number, not your user name. For a group, the number is
   in the group's address on zotero.org.
3. Save both:

```powershell
dotnet user-secrets set "Zotero:Library" "users/1234567" --id lapillos
dotnet user-secrets set "Zotero:ApiKey" (Read-Host "Zotero key" -MaskInput) --id lapillos
```

For a group, the library is `groups/<group ID>`. In Docker, set `Zotero__Library` and `Zotero__ApiKey` in `.env`. The
server won't start if only one of them is set, or if the library isn't `users/<number>` or `groups/<number>`. The key
stays on the server: no page shows it, and it is never sent to the model.

**Citation keys.** Zotero 8 keeps a citation key in a field of its own, and Better BibTeX fills it in. With an older
Zotero, pin keys in Better BibTeX, which writes them in Extra as `Citation Key: smith2024concrete`, and Lapillos reads
them from there. A reference without a key is still used, and shown without one.

**Full text.** `Zotero:FullText` set to `true` also sends the model up to three short parts of each reference's text,
as Zotero indexed it, picked by the words they share with the Concept and your question. The text is the reference's
PDF or, when it has none, the web page saved with it, as the Zotero Connector saves one. A saved web page usually has no
abstract, only the page's one-line description, so its parts are given in place of that, shown as "Web page", and the
page can be cited. With full text off, a web page is used only through its description, and one without a description
is left out. It is off by default, because a paper's or a page's text is rarely openly licensed and goes to the AI
provider. Turn it on only for what you may share that way.

As with Wikipedia, if the library has not answered within 3 seconds the text is written without it, and the last line
says why. Zotero is asked at most four questions at once, and when it says to wait, the server waits.

This change adds to what a journey stores, so **delete the local database** after pulling it, as in
[Database](#database).

## Sharing journeys

A journey exported from one Lapillos can be imported into another, or into the same one. Import journey, under All
journeys, takes the file and opens it as a new journey of its own. Nothing in it is written again, and the model is not
asked. A file that isn't a journey, that is damaged, or that a newer version of Lapillos exported is refused, and the
app says why. A file can be at most 20 MB. The importing server makes its own addresses, ignores the ids in the file,
and keeps only Wikimedia images. A journey that used Zotero keeps its citations, but goes on without Zotero where the
server has no library.

Stones that a reader thought of, not the AI, carry that reader's name. It is the email address they signed in with,
when Access is on, and otherwise the name in `Reader:Name` (in Docker, `Reader__Name`), at most 100 characters. Without
either, the stone keeps no name. A stone shows "Yours" when its name is the reader's own, or has none, and shows the
other reader's name otherwise. The name goes into the export and comes back on import. Once Lapillos has sign-in of its
own, that will name the reader instead; only `IReaderIdentity` in `src/Lapillos/Readers.cs` changes.

This change adds to what a journey stores, so **delete the local database** after pulling it, as in
[Database](#database).

## Getting around

- Click a Related Topic to explore it. Ctrl-click explores it while you keep reading. On a touch screen, and
  in the list below the text on a small one, "For later" does that.
- Ask a question below the text, and the answer joins it under your question. "Explore this as its own topic", below
  an answer or anything else you added, opens a Concept about it, and leads back to that one from then on.
- Select words in the text to explore them as a Concept of their own. Ctrl-click explores them while you keep reading.
  The words stay marked and lead to that Concept. Stones that were your idea, not the AI's, say "Yours".
- Wheel over the text scrolls it. Wheel over the ground zooms, and dragging pans.
- Arrow keys point, Enter opens, Esc steps back to the text and then to the whole map.
- Backspace returns to the previous Concept, F shows the whole map, C toggles Cross-links, A toggles
  Age: how long ago you explored each Concept, in place of its summary.
- The small arc and number on a Concept count its Cross-links. Point at it, by pointer or arrow keys, to
  bring them forward while the rest of the map dims.
- Replay, on the whole map, shows how the map grew and where you were at each step. It plays by itself, unless your system
  asks for less motion. Drag the slider or use the left and right arrows to step, Space to play or pause, and Esc to
  leave. Click a stone to open it.
- On the whole map, Esc or a click on the ground lets go, so that the map shows evenly again.
- All journeys opens the library: every journey, by subject and by when you last added to it. The AI picks the subject
  from the starting Concept. The order "Longest untouched first" brings back what you may have forgotten.
- To find something you read, search in the library. Each result is a Concept, and opens its journey there. Search
  matches whole words and the start of the last word typed, with English word endings.
- Export journey, under All journeys, downloads the open journey as one JSON file, `lapillos-<name>-<date>.json`: every
  Concept with all its text, the passages each Section cites, and the Cross-links. Related Topics not yet
  explored are in it too, without text. It is meant to be kept, read and shared.
- Import journey, in the library, opens a journey file as a new journey. See [Sharing journeys](#sharing-journeys).
- Delete journey, under All journeys, deletes the open journey and everything in it for good, after asking.
- A small number after a sentence is a citation, in a journey that uses Wikipedia or your Zotero library. Select it
  for a look at what the sentence draws on. Sources, below the text, lists every article, reference and passage cited.
- On a phone the open Concept fills the screen, with its Related Topics listed below the text. Map shows the stones
  around it.

## Layout

```
src/Lapillos/         ASP.NET Core server. Saves journeys, and streams a Concept as one JSON event per line.
  ConceptGenerator    Prompts, and the rules for what reaches the map
  Citations           Keeps only citations of passages the server handed out, even as the text streams
  JourneyHistory      When everything came to the map, for a replay
  ConceptSearch       Keyword search across journeys, with SQLite FTS5
  JourneyExport       A whole journey as one readable JSON file
  JourneyImport       Reads an exported journey, checking everything in it, into a new journey
  Readers             Who the reader is: their Access sign-in, or Reader:Name
  LapillosApp         The whole server, built from configuration, so that tests can run it
  WritingLimit        How much the model may be asked to write, at once and in an hour
  WebApp              Serves the built web app, when there is one
  ILanguageModel      The seam to the AI provider
  LanguageModels      The providers with a key, from the settings
  ChatClientLanguageModel  Writes with any provider through Microsoft.Extensions.AI's IChatClient
  ModelChoice         The providers that can write, which one does now, and the checks before switching
  ModelEndpoints      Lists the providers, switches between them, and Retry
  AnthropicProvider   Anthropic's Claude, on ChatClientLanguageModel
  Gemini              Google's Gemini, on ChatClientLanguageModel
  OpenAiProvider      OpenAI, on ChatClientLanguageModel
  ScriptedLanguageModel  Writes the same text for every Concept, for trying and testing the app without a key
  Wikipedia           Searches Wikipedia and numbers the passages the model writes from
  ScriptedWikipedia   Gives the same passages for every Concept, for trying and testing without going online
  Zotero              Searches the reader's Zotero library and numbers the passages the model writes from
  ScriptedZotero      Gives one made-up paper for every Concept, for trying and testing without a library
  Sources             Which Sources the server can read, for the start page to offer
  CloudflareAccess    Checks Access's token on every request, and says when the reader has to sign in again
  OffsiteBackup       Copies of the database, kept in S3-compatible storage such as R2
  StorageBucket       Just enough of S3's API for those copies, signed with Signature Version 4
src/web/              React and React Flow
  src/ai.ts           Client for the endpoint
  src/citations.ts    Citations in the text, what they cite, and the line saying what was used
  src/Sources.tsx     The note a citation opens, and the list of Sources
  src/journey.ts      The Knowledge Journey and its changes
  src/layout.ts       Where every Concept goes
  src/history.ts      The steps of a replay, and the journey as it was at each
  e2e/                End-to-end tests in a browser, with Playwright
tests/Lapillos.Tests  Server tests, using a fake model
deploy/               What runs inside the container, and the check of a built image
Dockerfile, fly.toml  The deployable image, and how Fly runs it
compose.yaml          Running the image on a home network, with .env.example for its settings
```

## Database

The server creates `src/Lapillos/data/lapillos.db` (SQLite, ignored by git), or `/data/lapillos.db` in the container
(see [Where the journeys are kept](#where-the-journeys-are-kept)), when it starts, from the migration in
`src/Lapillos/Migrations`. That file holds every journey, and nothing backs it up yet. To copy it, stop the server
first.

Until the app is deployed, saved journeys are disposable, and there is only ever one migration. A change to what is
stored replaces it, with no way to upgrade an existing database. **After pulling a change to
`src/Lapillos/Migrations`, stop the server and delete the database**, with its `-wal` and `-shm` files if they are
there:

```powershell
Remove-Item src/Lapillos/data/lapillos.db*
```

To change what is stored, replace the migration:

```powershell
dotnet tool restore
Remove-Item -Recurse src/Lapillos/Migrations
dotnet ef migrations add CreateJourneys --project src/Lapillos
```

The search table is not part of EF Core's model, so the generated migration leaves it out. Put the `ConceptSearch`
statements back, at the end of `Up` and the start of `Down`: `git diff` shows them. The search tests fail without them.

## Packages

The rules below limit what a hijacked package could do here. The tools enforce most of them.

- **Seven days old**: a new version has to have been out for 7 days (`src/web/.npmrc`, `nuget.config`,
  `.github/dependabot.yml`). NuGet applies this when it picks a version, not to one typed into a project file, so
  look at the date before typing one in.
- **Except security fixes**: a version that fixes a known vulnerability goes in at once. That is why .NET's December
  2026 release, 11.0.1, is here.
- **No scripts on install**: npm packages can't run code while being installed.
- **Exact versions**: project files name exact versions, and the lock files record every package with a hash of its
  content. The checks and the container install only what the lock files say.
- **Known vulnerabilities** fail the server's build, and the checks for both halves.
- **Actions and container images** are pinned to exact content, not to a tag that can be moved.

To add a web package, run `npm install <name>` in `src/web`. For the server, run `dotnet package add <name>` in the
project's folder. Commit the lock file with the change.

## Tests

```powershell
dotnet test
```

```powershell
npm --prefix src/web test
```

The server tests never go online: Wikipedia's and Zotero's answers are written by hand, in the shape of their APIs. Gemini's tests
replace its connection with one that records each request and gives a saved answer, so they need no key.

The end-to-end tests click through the app in a headless Chromium, with the scripted model, scripted Wikipedia and a scripted Zotero library. They start their own
server and web app on ports 5180 and 5183, so stop any you have running first, and use a new database each run, in the
temp folder. Install Chromium once, then run them:

```powershell
npm --prefix src/web exec -- playwright install chromium
npm --prefix src/web run e2e
```

The test of the content security policy runs against the built web app, which the server on port 5180 serves. Run
`npm --prefix src/web run build` first, or that test is skipped.

GitHub Actions runs every check, these included, on each push to `main`, `find-and-keep-safe`, `wikipedia-sources`, `export`,
`hosting`, `self-hosting` and `gemini-provider`,
and on pull requests.
Each run keeps the Playwright report and screenshots as an artifact named `playwright`.
