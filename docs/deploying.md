# Deploying

The plan, from [ADR 0006](adr/0006-one-container-behind-cloudflare-access.md): one container on Fly.io with a small disk, reached only
through a Cloudflare Tunnel, with Cloudflare Access letting in one email address. Nothing here has been deployed yet.
To run it on a computer at home instead, see [Hosting at home](hosting-at-home.md).

The `Dockerfile` builds the web app and the server into one image, with `cloudflared`, the tunnel program. Inside the
container the server listens only on `localhost:8080`, so only the tunnel reaches it, and the database is
`/data/lapillos.db`, on Fly's disk. `fly.toml` gives the app no public port. GitHub Actions builds the image and checks
it with `deploy/check-image.sh` on every push, but never pushes or deploys it.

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
| `TUNNEL_TOKEN` | The Cloudflare Tunnel's token. A secret. Without it, `cloudflared` doesn't start |
| `AllowedHosts` | The address people use, such as `lapillos.example.com`. Until it is set, every request through the tunnel is refused. The server won't start if it is empty or `*` |
| `SignIn__PublicUrl` | The address people use, such as `https://lapillos.example.com`. The server builds the setup link with it |
| `Access__TeamDomain` | Your Cloudflare Zero Trust team domain, such as `myteam.cloudflareaccess.com` |
| `Access__Audience` | The Access application's Application Audience (AUD) tag |
| `Access__AllowedEmails` | Optional. Email addresses, separated by semicolons. If set, the server lets in only these, whatever Access allows |
| `SignIn__Mode` | `Access` in the image. Only a setup without Access, such as the one at home, sets it to `None`. It replaces `Access__Enabled`, which the server now refuses to start with. See [Sign-in and sharing](sign-in-and-sharing.md) |
| `Email__Smtp__Host`, `Email__Smtp__UserName`, `Email__Smtp__Password`, `Email__Smtp__From` | Optional. A mail server to email invites and, with `SignIn__Mode=Links`, sign-in links, such as Resend or Postmark, as in [Sign-in and sharing](sign-in-and-sharing.md#email). The password is a secret. `Email__PerDay` limits the emails a day, 100 if not set |
| `WritingLimit__PerHour`, `WritingLimit__AtOnce` | The limits on writing for everyone together, if not 300 and 6. `WritingLimit__PerPerson__PerHour` and `WritingLimit__PerPerson__AtOnce` are each Person's, if not 120 and 3. See [Costs and limits](costs-and-limits.md) |
| `Zotero__Library`, `Zotero__ApiKey`, `Zotero__FullText` | Optional. The Zotero library to write from, as in [Sources](sources.md#zotero). The key is a secret |
| `Sources__KenticoDocs__Enabled` | Optional. `true` offers Kentico's documentation, as in [Sources](sources.md#kentico-documentation) |
| `Sources__Websites__Enabled`, `Sources__Websites__Sites`, `Sources__Websites__SearchWith`, `Sources__Websites__Model` | Optional. Pages from trusted websites, found with OpenAI's or Anthropic's search, as in [Sources](sources.md#trusted-websites) |
| `Sources__Mcp__Enabled`, `Sources__Mcp__Servers__{name}__Name`, `__Url`, `__Tool`, `__Argument`, `__LinkHosts`, `__Token` | Optional. Documents from trusted MCP servers, as in [Sources](sources.md#trusted-mcp-servers). A token is a secret |
| `Mcp__Enabled`, `Mcp__Write`, `Mcp__PerToken__PerMinute` | Optional. Agents reading journeys, and with `Mcp__Write` building them, through `/mcp` with agent tokens, as in [Lapillos as an MCP server](mcp-server.md). Off by default. With Access, see [Agents with Access](#agents-with-access) |
| `Database__WhenUnsupported` | Optional. What the server does when it starts with a database from another version: `Hold` (the default) waits for someone to choose in the app, `Rename` keeps the old one beside a new one, `Delete` deletes it. See [Database versions](database-versions.md) |
| `Backup__Enabled`, `Backup__Endpoint`, `Backup__Bucket`, `Backup__AccessKeyId`, `Backup__SecretAccessKey` | Optional. Where to keep copies of the database, as in [Copies of the database](backups.md). The secret access key is a secret |

How the server checks Access itself, and when it refuses to start, is in [Security](security.md).

## First deploy

These steps are yours: they need your accounts, your domain and your card.

1. **AI provider.** Make a project just for Lapillos, with its own key, and set the project's monthly budget. Test that
   the budget stops requests, with a tiny amount, before going on.
2. **Domain.** Have a domain on Cloudflare. Access needs one.
3. **Tunnel.** In Cloudflare Zero Trust, under Networks, Tunnels, create a tunnel of type Cloudflared and copy its
   token. Add a public hostname, such as `lapillos.example.com`, with the service `HTTP` and `localhost:8080`.
4. **Access.** Under Access, Applications, add a self-hosted application for that hostname, with one policy: Allow,
   Include, Emails, your address. Use the one-time PIN as the login method. In its cookie settings, turn on HttpOnly
   and set SameSite to Lax. Turn on the tunnel's "Protect with Access" for the hostname too. Protect the email account
   with two-factor sign-in, because it becomes the key.

   Then note the two values the server needs. The **Application Audience (AUD) tag** is under Zero Trust, Access
   controls, Applications: choose Edit on the application and copy it from Additional settings. The **team domain** is
   your team name followed by `.cloudflareaccess.com`. It is the address of Access's login page, so you can also copy
   it from there when you test the login.
5. **Fly.** Install `flyctl` and sign in with `fly auth login`, adding a card for the monthly allowance. Choose an app
   name, put it in `fly.toml` as `app`, then create the app, its disk and its secrets, and deploy one machine:

   ```powershell
   fly apps create <your-app-name>
   fly volumes create lapillos_data --region ord --size 1
   fly secrets set --stage OpenAI__ApiKey=<key> TUNNEL_TOKEN=<token> AllowedHosts=lapillos.example.com `
     SignIn__PublicUrl=https://lapillos.example.com Access__TeamDomain=<team>.cloudflareaccess.com `
     Access__Audience=<aud-tag>
   fly deploy --ha=false
   ```

   `--ha=false` keeps it to one machine: only one may use the database.
6. **Check it.** Open the address on your phone. You should get Cloudflare's login page first, then the app.
   `fly logs` shows the server and the tunnel, including each request the server refused and why. If the app answers
   403 after you signed in, check the AUD tag and team domain against the dashboard.
7. **Become the first admin.** Until someone has, the app answers `notInvited`. `fly logs` has a line "Open
   https://lapillos.example.com/setup#… to become the first admin". Open that link, signed in to Access with the
   address you will use, and give your name. It works once, and each start of the server replaces it with a new one
   until it is used.

## Public links with Access

A journey's owner can turn on a public link, which anyone may open without signing in (see
[Sign-in and sharing](sign-in-and-sharing.md#public-links)). With Access in front of the app, Cloudflare must let those
addresses through, or the link only reaches Access's login page. The server already lets them through its own Access
check, and nothing else.

1. Under Access, Applications, add a second self-hosted application for the same hostname, named such as
   "Lapillos public links", with these paths, one per line of the application's destinations:
   `p/*`, `api/public/*`, `assets/*` and `favicon.svg`.
2. Give it one policy: action Bypass, Include, Everyone.
3. Check it in a private window, signed out of Access: a public link opens the journey, and the address with nothing
   after it, or `/api/journeys`, still goes to Access's login page.

With or without Access, don't let Cloudflare cache these paths. Their answers say `Cache-Control: private, no-cache`, which Cloudflare
already honours, so leave them out of any Cache Rule or Page Rule that caches everything or overrides the origin's
headers ("Cache Everything", an Edge TTL). A cached answer would keep a link working after its owner turned it off.
Browsers still keep each answer and ask again with its `ETag`, so a journey that hasn't changed costs only a 304.

Access matches the more specific application first, so the first application still covers the rest of the hostname.
Skip this if no one will turn on a public link: without it, public links reach only those who can sign in to Access.

## Agents with Access

With `Mcp__Enabled` on, agents call `/mcp` with an agent token, not through Access's login page, so Cloudflare must
let `/mcp` through as it does public links. Add `mcp` to the second application's paths, or make a third with that one
path and the same Bypass policy. The server lets a request to `/mcp` through its own Access check only while the MCP
server is on and the request carries what looks like an agent token, which it then checks, with the calls a minute
each token may make. Leave the path out while no one uses agents.

## Deploying a newer version

Run `fly deploy --ha=false` again. If the new version stores journeys differently, it can't use the database on the
disk. It leaves it as it is and waits, and the app asks whether to delete it or rename it, as in
[Database versions](database-versions.md). To keep a renamed database, which stays on the disk, take it off with
`fly ssh sftp shell` and `get`. Export any journeys you want to read later before you deploy.

Fly keeps a daily snapshot of the disk for 5 days, which is not a backup kept anywhere else. To keep copies off Fly
too, see [Copies of the database](backups.md). Not yet tested anywhere: the whole path through Fly, the tunnel and Access, the server's check of a
real Access token, streaming through it, and whether 512 MB is enough for both programs.
