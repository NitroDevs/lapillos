# Deploying

One container on Fly.io with a small disk, in one of two ways:

- **Behind Cloudflare's proxy**, from [ADR 0016](adr/0016-fly-behind-cloudflares-proxy-with-invite-only-sign-in.md), and
  what `fly.toml` is set up for. The app has a public port on Fly, a subdomain on your Cloudflare domain is proxied to
  it, and the app's own invite-only sign-in (`SignIn__Mode=Links`) decides who gets in. Invited People sign in on any
  device with an emailed link or a passkey. Deployed since 16 December 2026.
- **Through a Cloudflare Tunnel and Access**, from [ADR 0006](adr/0006-one-container-behind-cloudflare-access.md). The
  app has no public port, and Cloudflare Access lets in only the addresses you name. Best for one person, or where
  strangers mustn't reach the app at all. Not deployed yet.

To run it on a computer at home instead, see [Hosting at home](hosting-at-home.md).

The `Dockerfile` builds the web app and the server into one image, with `cloudflared`, the tunnel program, which starts
only when `TUNNEL_TOKEN` is set. In the image the server listens only on `localhost:8080`, so only the tunnel reaches
it; `fly.toml`'s `[env]` makes it listen on every address, and its `[http_service]` gives it a public port, for the
proxied way. The database is `/data/lapillos.db`, on Fly's disk. GitHub Actions builds the image and checks it with
`deploy/check-image.sh` on every pull request and every push to `main`, but never pushes or deploys it.

## Trying the image

To build the image and try it on your own computer, with the scripted model, at http://localhost:8080:

```powershell
docker build --tag lapillos .
docker run --rm -p 8080:8080 -e ASPNETCORE_URLS=http://+:8080 -e LanguageModel=Scripted -e SignIn__Mode=None -v lapillos-try:/data lapillos
```

The journeys are kept in the Docker volume `lapillos-try`, so they are still there the next time you run it. Without
`-v`, `--rm` deletes them when the container stops. `docker volume rm lapillos-try` throws them away.

## Settings the container reads

| Setting | What it is |
| --- | --- |
| `OpenAI__ApiKey` | The OpenAI key. A secret. Other providers' keys work the same way, as in [AI providers](ai-providers.md) |
| `TUNNEL_TOKEN` | Tunnel only. The Cloudflare Tunnel's token. A secret. Without it, `cloudflared` doesn't start |
| `AllowedHosts` | The address people use, such as `lapillos.example.com`. A request to any other address, such as `<app>.fly.dev`, is refused. The server won't start if it is empty or `*` |
| `CloudflareProxy__Secret` | Optional, behind Cloudflare's proxy only. A secret that a rule in Cloudflare adds to each request, so that each visitor has limits of their own, as in [Telling visitors apart](#telling-visitors-apart). At least 32 characters, with no spaces |
| `ASPNETCORE_URLS` | Where the server listens: `http://localhost:8080` in the image, for the tunnel, and `http://+:8080` in `fly.toml`'s `[env]`, for Fly's proxy |
| `SignIn__PublicUrl` | The address people use, such as `https://lapillos.example.com`. The server builds the setup link with it |
| `Access__TeamDomain` | Access only. Your Cloudflare Zero Trust team domain, such as `myteam.cloudflareaccess.com` |
| `Access__Audience` | Access only. The Access application's Application Audience (AUD) tag |
| `Access__AllowedEmails` | Access only, and optional. Email addresses, separated by semicolons. If set, the server lets in only these, whatever Access allows |
| `SignIn__Mode` | `Access` in the image. `Links` behind Cloudflare's proxy, and `None` at home. It replaces `Access__Enabled`, which the server now refuses to start with. See [Sign-in and sharing](sign-in-and-sharing.md) |
| `Email__Smtp__Host`, `Email__Smtp__UserName`, `Email__Smtp__Password`, `Email__Smtp__From` | A mail server to email invites and, with `SignIn__Mode=Links`, sign-in links. Optional, but without it People can't ask for a link themselves on a new device: an admin copies one for them. Such as Resend or Postmark, as in [Sign-in and sharing](sign-in-and-sharing.md#email). The password is a secret. `Email__PerDay` limits the emails a day, 100 if not set |
| `WritingLimit__PerHour`, `WritingLimit__AtOnce` | The limits on writing for everyone together, if not 300 and 6. `WritingLimit__PerPerson__PerHour` and `WritingLimit__PerPerson__AtOnce` are each Person's, if not 120 and 3. See [Costs and limits](costs-and-limits.md) |
| `WritingLimit__DollarsPerDay`, `WritingLimit__PerPerson__DollarsPerDay` | Optional. What everyone together, and each Person, may spend on writing in a day, in US dollars, such as `5` and `1`. No cap if not set. See [A daily cap](costs-and-limits.md#a-daily-cap) |
| `WritingLimit__TimeZone` | Optional. The time zone whose midnight that day starts at, by its IANA name, such as `America/New_York`. UTC if not set |
| `Citations__Check` | Optional. `true` has the citations in what is written checked, for one more paid call a Section. Off if not set. See [Checking citations](using-the-app.md#checking-citations) |
| `Zotero__Library`, `Zotero__ApiKey`, `Zotero__FullText` | Optional. The Zotero library to write from, as in [Sources](sources.md#zotero). The key is a secret |
| `Sources__KenticoDocs__Enabled` | Optional. `true` offers Kentico's documentation, as in [Sources](sources.md#kentico-documentation) |
| `Sources__Websites__Enabled`, `Sources__Websites__Sites`, `Sources__Websites__SearchWith`, `Sources__Websites__Model` | Optional. Pages from trusted websites, found with OpenAI's or Anthropic's search, as in [Sources](sources.md#trusted-websites) |
| `Sources__Mcp__Enabled`, `Sources__Mcp__Servers__{name}__Name`, `__Url`, `__Tool`, `__Argument`, `__LinkHosts`, `__Token` | Optional. Documents from trusted MCP servers, as in [Sources](sources.md#trusted-mcp-servers). A token is a secret |
| `Sources__FilmsTv__Enabled` | Optional. `true` offers open data about films and TV shows, from Wikidata and TVmaze, as in [Sources](sources.md#films-and-tv) |
| `Mcp__Enabled`, `Mcp__Write`, `Mcp__Asks`, `Mcp__PerToken__PerMinute` | Optional. Agents reading journeys, and with `Mcp__Write` building them, through `/mcp` with agent tokens, as in [Lapillos as an MCP server](mcp-server.md). With `Mcp__Asks`, readers can leave Explore to [their own agent](explore-with-your-own-agent.md). Off by default. With Access, see [Agents with Access](#agents-with-access) |
| `Database__WhenUnsupported` | Leave it unset on Fly. What the server does when it starts with a database from another version it can't upgrade: `Hold` (the default) waits for someone to choose in the app, `Rename` keeps the old one beside a new one, `Delete` deletes it. See [Database versions](database-versions.md) |
| `Database__KeepBeforeUpgrade` | Optional. How many databases set aside by upgrades the server keeps, newest first: 3 if not set, at least 2. See [Upgrades](database-versions.md#upgrades) |
| `Backup__Enabled`, `Backup__Endpoint`, `Backup__Bucket`, `Backup__AccessKeyId`, `Backup__SecretAccessKey` | Optional. Where to keep copies of the database, as in [Copies of the database](backups.md). The secret access key is a secret |

How the server checks Access itself, and when it refuses to start, is in [Security](security.md).

## Before the first deploy

These steps are yours: they need your accounts, your domain and your card.

1. **AI provider.** Make a project just for Lapillos, with its own key, and set the project's monthly budget. Test that
   the budget stops requests, with a tiny amount, before going on.
2. **Domain.** Have a domain on Cloudflare, managing its DNS. Both ways need one.
3. **Fly.** Install `flyctl` and sign in with `fly auth login`, adding a card for the monthly allowance. Choose an app
   name and a region near you, put them in `fly.toml` as `app` and `primary_region`, then create the app and its disk,
   in the same region:

   ```powershell
   fly apps create <your-app-name>
   fly volumes create lapillos_data --region <region> --size 1
   ```

   Fly warns that one volume is one host and suggests two. Ignore it: only one machine may use the database.

Secrets can be set before the first deploy. `--stage` stores them for the next deploy, and leaving it out restarts the
running machine with them. `fly secrets list` shows their names, never their values.

## First deploy behind Cloudflare's proxy

1. **Email.** At Resend, add and verify a domain or subdomain, such as `lapillos.example.com`: its DNS records go in
   Cloudflare. Make an API key with sending access only. Postmark, or any mail server with STARTTLS on port 587, works
   too, as in [Sign-in and sharing](sign-in-and-sharing.md#email).
2. **Secrets.**

   ```powershell
   fly secrets set --stage OpenAI__ApiKey=<key> SignIn__Mode=Links AllowedHosts=lapillos.example.com `
     SignIn__PublicUrl=https://lapillos.example.com Email__Smtp__Host=smtp.resend.com Email__Smtp__UserName=resend `
     Email__Smtp__Password=<resend key> "Email__Smtp__From=Lapillos <no-reply@lapillos.example.com>"
   ```

3. **Deploy** one machine. `--ha=false` keeps it to one: only one may use the database.

   ```powershell
   fly deploy --ha=false
   ```

4. **Certificate.** Fly needs one for your subdomain, as Cloudflare will connect to it with that name:

   ```powershell
   fly certs add lapillos.example.com
   ```

   It prints the DNS records it wants. Cloudflare's proxy hides the app from Fly's usual check, so use the
   `_acme-challenge` CNAME it offers, not the A and AAAA records.
5. **DNS.** In Cloudflare, add the `_acme-challenge` CNAME from step 4 with the proxy off (grey cloud), and a CNAME from
   your subdomain to `<your-app-name>.fly.dev` with the proxy on (orange cloud).
6. **SSL.** Under SSL/TLS, Overview, set the mode to Full (strict). Not Flexible: Fly redirects plain HTTP to HTTPS, and
   the page loops. `fly certs show lapillos.example.com` says when Fly's certificate is issued, usually in minutes.
7. **Become the first admin.** `fly logs` has a line "Open https://lapillos.example.com/setup#… to become the first
   admin". Open it, and give your name and email address. It works once, and each start of the server replaces it with
   a new one until it is used.
8. **Invite People** from People in the app, with the email sent. Once in, each can add a passkey, or ask for a link on
   another device.

## Telling visitors apart

Behind Cloudflare's proxy on Fly, every request reaches the server from Fly's proxy, so the limits on public links, sign-in
emails and passkeys count everyone together. Cloudflare passes on each visitor's address, but anyone who connects to Fly
directly could send a false one. With a secret that only Cloudflare adds, the server knows which to believe. Without it,
or while the two don't match, everyone shares each limit as before, and nothing else changes.

1. **Secret.** Make a long random one in a password manager: at least 32 letters and digits, with no spaces.
2. **Rule.** In Cloudflare, on your domain, under Rules, create a Request Header Transform Rule. Have it apply when the
   hostname equals your subdomain, such as `lapillos.example.com`, and choose Set static, the header name
   `X-Lapillos-Proxy-Secret`, and the secret as its value. Set replaces what a visitor may have sent. Anyone who can see
   the domain's rules in Cloudflare can read it.
3. **Fly.** This restarts the server with it:

   ```powershell
   fly secrets set CloudflareProxy__Secret=<secret>
   ```

4. **Check it.** Open a public link, then look at `fly logs`. A line ending "visitors are told apart for the limits per client" means that it works. A warning
   about the `X-Lapillos-Proxy-Secret` header means that a request came without the right secret: check the rule, unless
   the request went straight to Fly. The server says each once after it starts.
5. **Limit.** Take `PublicLinks__PerMinute` out of `fly.toml`, which was raised because everyone shared it, and deploy.
   Each visitor may then ask 60 times a minute.

To change the secret, set the new one in both places. In between, everyone shares each limit again.

## First deploy through the tunnel and Access

To go this way, first delete the `[env]` and `[http_service]` sections from `fly.toml`, as its first lines say, so that
the server listens only inside the machine and Fly gives it no public port.

1. **Tunnel.** In Cloudflare Zero Trust, under Networks, Tunnels, create a tunnel of type Cloudflared and copy its
   token. Add a public hostname, such as `lapillos.example.com`, with the service `HTTP` and `localhost:8080`.
2. **Access.** Under Access, Applications, add a self-hosted application for that hostname, with one policy: Allow,
   Include, Emails, your address. Use the one-time PIN as the login method. In its cookie settings, turn on HttpOnly
   and set SameSite to Lax. Turn on the tunnel's "Protect with Access" for the hostname too. Protect the email account
   with two-factor sign-in, because it becomes the key.

   Then note the two values the server needs. The **Application Audience (AUD) tag** is under Zero Trust, Access
   controls, Applications: choose Edit on the application and copy it from Additional settings. The **team domain** is
   your team name followed by `.cloudflareaccess.com`. It is the address of Access's login page, so you can also copy
   it from there when you test the login.
3. **Secrets, and deploy** one machine:

   ```powershell
   fly secrets set --stage OpenAI__ApiKey=<key> TUNNEL_TOKEN=<token> AllowedHosts=lapillos.example.com `
     SignIn__PublicUrl=https://lapillos.example.com Access__TeamDomain=<team>.cloudflareaccess.com `
     Access__Audience=<aud-tag>
   fly deploy --ha=false
   ```

4. **Check it.** Open the address on your phone. You should get Cloudflare's login page first, then the app.
   `fly logs` shows the server and the tunnel, including each request the server refused and why. If the app answers
   403 after you signed in, check the AUD tag and team domain against the dashboard.
5. **Become the first admin.** Until someone has, the app answers `notInvited`. `fly logs` has a line "Open
   https://lapillos.example.com/setup#… to become the first admin". Open that link, signed in to Access with the
   address you will use, and give your name. It works once, and each start of the server replaces it with a new one
   until it is used.

The tunnel also works with `SignIn__Mode=Links` and no Access: the same sign-in as behind the proxy, with no public
port. Leave out the Access application and the `Access__` settings, and set `SignIn__Mode=Links` and email as above.

## Public links with Access

Only for the tunnel and Access: behind Cloudflare's proxy with no Access, public links and `/mcp` reach the server as
they are. A journey's owner can turn on a public link, which anyone may open without signing in (see
[Sign-in and sharing](sign-in-and-sharing.md#public-links)). With Access in front of the app, Cloudflare must let those
addresses through, or the link only reaches Access's login page. The server already lets them through its own Access
check, and nothing else.

1. Under Access, Applications, add a second self-hosted application for the same hostname, named such as
   "Lapillos public links", with these paths, one per line of the application's destinations:
   `p/*`, `api/public/*`, `assets/*`, `icons/*`, `manifest.webmanifest` and `favicon.svg`. To show the [Public list](sign-in-and-sharing.md#the-public-list)
   to visitors, add `p` too, which `p/*` doesn't cover: without a sign-in they never reach the app's root.
2. Give it one policy: action Bypass, Include, Everyone.
3. Check it in a private window, signed out of Access: a public link opens the journey, and the address with nothing
   after it, or `/api/journeys`, still goes to Access's login page.

With or without Access, don't let Cloudflare cache these paths. Their answers say `Cache-Control: private, no-cache`, which Cloudflare
already honours, so leave them out of any Cache Rule or Page Rule that caches everything or overrides the origin's
headers ("Cache Everything", an Edge TTL). A cached answer would keep a link working after its owner turned it off.
Browsers still keep each answer and ask again with its `ETag`, so a journey that hasn't changed costs only a 304.

Access matches the more specific application first, so the first application still covers the rest of the hostname.
Skip this if no one will turn on a public link: without it, public links reach only those who can sign in to Access. If
the app [installed on a phone](using-the-app.md#installing-it-on-a-phone) lacks its icon, the application needs only
`icons/*` and `manifest.webmanifest`.

## Agents with Access

With `Mcp__Enabled` on, agents call `/mcp` with an agent token, not through Access's login page, so Cloudflare must
let `/mcp` through as it does public links. Add `mcp` to the second application's paths, or make a third with that one
path and the same Bypass policy. The server lets a request to `/mcp` through its own Access check only while the MCP
server is on and the request carries what looks like an agent token, which it then checks, with the calls a minute
each token may make. Leave the path out while no one uses agents.

## Deploying a newer version

From a checkout of the release's tag, run this again, naming the release so that the Menu links to its notes:

```powershell
fly deploy --ha=false --build-arg RELEASE=$(git describe --tags)
```

Without it the Menu links to the list of releases instead, and the example journey to the documentation on `main`.

A new version that stores journeys differently upgrades the database on the disk
when it starts, from version 28 on, and keeps the one before beside it, as in
[Upgrades](database-versions.md#upgrades). Nothing needs setting for it. If an upgrade fails, the database is left as
it was and the server waits, with the app saying which step failed; the next build, with the step fixed, upgrades it.
A database it can't upgrade at all, one older than 28, is left as it is too, and the app asks whether to delete it or
rename it. To keep a renamed database, or one set aside by an upgrade, take it off with `fly ssh sftp shell` and
`get`.

Fly keeps a daily snapshot of the disk for 5 days, which is not a backup kept anywhere else. It holds the database and
the Asset files together; [Putting everything back from a Fly snapshot](backups.md#putting-everything-back-from-a-fly-snapshot)
says how to use one, and to take one before you deploy. To keep copies of both off Fly too, see
[Copies of the database](backups.md).

Not yet tested: the whole path through the tunnel and Access, the server's check of a real Access token, and whether
512 MB is enough with `cloudflared` beside the server. Behind Cloudflare's proxy, long streamed replies through both
Cloudflare's and Fly's proxies.
