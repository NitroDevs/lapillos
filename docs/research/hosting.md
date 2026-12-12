# Private hosting, mobile and privacy: viability report

Prices and limits were checked on 12 December 2026, in US dollars before tax. Linked statements come from the linked
page. Code and screen findings come from commit `4657ad5` and the running app. Recommendations, effort estimates and
anything marked "judgement" are mine.

## Verdict

**Viable.** Hosting and private access are small jobs. Mobile is the real work: on a phone the app is not usable today.

**Recommended setup:** one container on Fly.io with a small disk, reachable only through a Cloudflare Tunnel, with
Cloudflare Access as the sign-in.

| Part | Effort | Monthly cost |
| --- | --- | --- |
| Hosting | Small, 1 to 2 days | About $4 of usage, currently covered by Fly's $5 free allowance |
| Access | Small, about half a day | $0, plus a domain at about $1 |
| Tablet | Small, about a day | |
| Phone | Medium, 3 to 5 days | |

Expect **about $1 a month, or $5 if Fly's allowance ends**. OpenAI usage is extra.

## First thin slice

Open the app on your phone, sign in, and read one Concept properly. Anyone else gets a login page.

1. Make the server also serve the built web app. Today only Vite's development server does that.
2. Add a Dockerfile holding the app and `cloudflared`, the tunnel program. Change `AllowedHosts`, which is now
   `localhost`, to the real address.
3. Deploy to Fly with no public port. Have the app listen on `localhost` inside the container, so only the tunnel
   reaches it.
4. Add an Access policy that allows one email address, and turn on the tunnel's "Protect with Access" check.
5. Set an OpenAI project spend limit and an app rate limit **before** the first deploy.
6. Make the reading card fit a phone, with its Related Topics listed under the text.

Saving journeys comes next. Until then, reloading still clears the map, and on a phone that will happen often.

## Hosting

| Option | Monthly cost | Saved data | Streaming | Fit |
| --- | --- | --- | --- | --- |
| **Fly.io**, 512 MB, always on | [$3.69 + $0.15 per GB of disk](https://docs.fly.io/about/pricing) | Local disk, so SQLite works. [Daily snapshots, kept 5 days](https://docs.fly.io/volumes/overview) | Through the tunnel, so Fly's own web proxy is not involved | **Best** |
| Render, 512 MB | [$7 + $0.25 per GB](https://render.com/pricing) | Disk works with SQLite. [Daily snapshots, kept 7 days](https://render.com/docs/disks) | Up to 100 minutes, from search results | Good fallback |
| Railway | [$5, including $5 of usage](https://railway.com/pricing) | Volume up to 5 GB. Backups on this plan not confirmed | [15 minutes, or 5 without data](https://docs.railway.com/networking/public-networking/specs-and-limits) | Good |
| Azure Container Apps + PostgreSQL | $0 to $4 for the app, $12.41 for the database, plus its storage | No local disk that lasts, so use PostgreSQL | [240-second limit](https://learn.microsoft.com/en-us/azure/container-apps/ingress-overview) | Familiar, but more parts and cost |
| Small VPS (DigitalOcean, 1 GB) | [$6, plus 20 to 30% for backups](https://www.digitalocean.com/pricing/droplets) | Any database | No limit of its own | You maintain the server |
| Home PC + tunnel | $0 plus electricity | Any database | Same tunnel | Works only while the PC is on |

Azure prices come from Microsoft's [price API](https://prices.azure.com/api/retail/prices) for East US, at 730 hours a
month. Azure App Service B1 is also $12.41, but its persistent folder is a
[network share](https://learn.microsoft.com/en-us/azure/app-service/operating-system-functionality), and SQLite's
authors [warn against network filesystems](https://sqlite.org/useovernet.html). Hetzner, usually the cheap VPS choice,
shows its [low-cost servers as unavailable](https://www.hetzner.com/cloud/cost-optimized).

**Common ground:**

- **.NET 11:** Microsoft publishes the [`aspnet:11.0` image](https://mcr.microsoft.com/v2/dotnet/aspnet/tags/list), so
  any container host works.
- **Address and TLS:** Cloudflare provides both in this setup. Access needs
  [a domain on Cloudflare](https://developers.cloudflare.com/cloudflare-one/access-controls/applications/http-apps/self-hosted-public-app/).
  Third-party listings put a .com at about $11 a year.
- **Cold starts:** none, because the app stays on. Scaling to zero would save little and add a wait.
- **Secrets:** [Fly stores them encrypted](https://docs.fly.io/apps/secrets) and does not show them again. Anyone who
  can deploy can still print them.

**Watch the free allowance.** Fly's plan includes [$5 of usage a month once a card is added](https://docs.fly.io/about/free-plan).
Go over it and the whole month is billed from the first cent. The plan is weeks old, so budget for $5.

**Streaming should work.** The current `cloudflared` source
[flushes `application/x-ndjson` immediately](https://github.com/cloudflare/cloudflared/blob/master/connection/connection.go),
which is the type the app sends. Cloudflare gives up after
[125 seconds](https://developers.cloudflare.com/fundamentals/reference/connection-limits/) without a response. The app
goes quiet while it works out Related Topics, though normally only for seconds. I have not tested the full path.

**Backups need one addition.** Fly says snapshots
[should not be your only backup](https://docs.fly.io/volumes/overview), and a volume lives on one physical server. Copy
the database somewhere else on a schedule.

## Access

| Approach | Security for one person | On installed iOS and Android apps | Session | Growing to invites |
| --- | --- | --- | --- | --- |
| **Cloudflare Access** | Strong. Strangers never reach the app | Should work. Test on an iPhone | [Up to 1 month](https://developers.cloudflare.com/cloudflare-one/access-controls/access-settings/session-management/) | Add an email. [Free to 50 users](https://www.cloudflare.com/plans/sase-zero-trust.md) |
| Tailscale | Strongest. No public address | Works while its VPN is connected | Device stays enrolled | Guests must install a VPN. [Free to 6 users](https://tailscale.com/pricing) |
| Google or Microsoft login + allowlist | Good, if your code is right | iPhone sign-in redirects have a [history of trouble](https://bugs.webkit.org/show_bug.cgi?id=187198) | You choose | Good, and you build it |
| Passkeys in ASP.NET Core Identity | Strong, but the login page is public | Good fit in principle | You choose | Best long term |

**Use Cloudflare Access.** It needs almost no code, and it [denies by default](https://developers.cloudflare.com/cloudflare-one/access-controls/applications/http-apps/self-hosted-public-app/).
Start with its [emailed one-time code](https://developers.cloudflare.com/cloudflare-one/integrations/identity-providers/one-time-pin/).
Your email account then becomes the key, so protect it with two-factor sign-in. The trade-off is that Cloudflare
handles your traffic unencrypted at its edge.

Passkeys are the natural choice if this becomes a product. They cost more now: only the
[Blazor template includes them](https://learn.microsoft.com/en-us/aspnet/core/security/authentication/passkeys/?view=aspnetcore-11.0),
so a React app needs its own endpoints, scripts, user database and account recovery.

### Protecting the paid endpoint

- **Spend limit.** OpenAI projects can [enforce a hard monthly limit](https://developers.openai.com/api/docs/guides/spend-limits.md).
  It can overshoot slightly, and [one 2026 report](https://community.openai.com/t/per-project-and-per-organization-spending-limits-buttons-missing/1380321/4.md)
  says it did not stop requests. Give the app its own project and key, and test the limit with a tiny amount.
- **Rate limit.** [Built into ASP.NET Core](https://learn.microsoft.com/en-us/aspnet/core/performance/rate-limit?view=aspnetcore-11.0).
  Start around 60 requests an hour and 4 at once.
- **Request size.** Only the Concept name is limited today. The text and name lists are not, and they are paid input.
  Cap them, or build them on the server once journeys are saved there.
- **Requests from other sites.** Set the Access cookie to [HttpOnly and SameSite=Lax](https://developers.cloudflare.com/cloudflare-one/access-controls/applications/http-apps/authorization-cookie/),
  because neither is the default. Also reject requests whose `Sec-Fetch-Site` header is not `same-origin`: .NET 11's
  automatic protection [does not reject JSON endpoints](https://learn.microsoft.com/en-us/aspnet/core/security/anti-request-forgery?view=aspnetcore-11.0).
- **Expired sessions.** The app would wrongly say the server is not running. Send `X-Requested-With: XMLHttpRequest`,
  which makes Access [answer 401](https://developers.cloudflare.com/cloudflare-one/access-controls/access-settings/session-management/),
  then reload to sign in.

## Mobile

I measured the app at 375 x 812 (phone) and 768 x 1024 (tablet) in an emulated browser. I did not test real fingers,
real devices or speed.

### Phone: not usable

- **The card does not fit.** It is 620px wide on a 375px screen, so both ends of every line are cut off.
- **The way out is hidden.** The close button is off screen, and "Tell me more" is half off.
- **Related Topics are invisible.** The nearest starts 179px past the edge, and nothing hints that it exists.
- **The whole map is too small.** With five stones it shrinks to 26%. Topic names appear at about 7px, on targets
  64 x 20px.
- **The toolbar runs off the edge** once it says "Back to Roman concrete".

From the code, I also expect these problems:

- The card blocks map panning, and it fills the width. That leaves only thin strips to drag, and a pinch on the text
  probably zooms the page instead of the map.
- Ctrl-click, the only way to explore in the background, has no touch equivalent. Hover effects don't either.
- The card is at least 380px tall, which is too much for a phone held sideways.
- Rotating the device moves the camera and discards your place on the map.
- Nothing allows for the notch or the home bar, which matters once the app is installed.

### Tablet: close

Reading works well upright. Related Topics only peek in as slivers, and the whole map is legible at 66%. Sideways,
about 150px of each topic should show. It needs a narrower card, a touch way to explore in the background, and space
for the screen edges. The keyboard hints already disappear below 1240px.

### What the phone should be

**A reading app, not a shrunken canvas.** Below about 700px:

- One full-width column: title, text, "Tell me more", then Related Topics as large rows with their reason.
- Each row opens on tap and has a separate "Explore for later" button.
- A bottom bar with Back, Map and New journey.
- **Map is an indented outline.** `CONTEXT.md` already says Connections always form a tree, so nothing is lost.
  Cross-links appear under each Concept, and the drawn map stays on larger screens.

This reuses `journey.ts` and `ai.ts`, so only the presentation is new. It also avoids the likely performance problem:
every piece of arriving text currently re-renders the whole canvas.

## Installing it as an app (PWA)

**Worth it, but only as a finishing touch, about half a day.** It gives you an icon and a full screen. It fixes none of
the problems above.

| | What you get | What it needs |
| --- | --- | --- |
| iPhone, iPad | Icon, full screen. Since iOS 26, [any site added to the Home Screen opens as an app](https://www.idownloadblog.com/?p=1042117) | An icon, and one more sign-in, because [storage is separate from Safari](https://discussions.apple.com/thread/5380079) |
| Android, Windows | Install button, own window | [Manifest with 192px and 512px icons](https://web.dev/articles/install-criteria) |

**Skip the service worker.** Chrome's criteria don't list one, offline use has little value when the writing needs
OpenAI, and one app's service worker [broke its Access login](https://gramps.discourse.group/t/cannot-access-gramps-web-once-cloudflare-access-session-expires/9386).
Access may also block the manifest. If so, load it with credentials, or exempt only the manifest and icons.

**Locking the phone or switching apps will lose text today.** Browsers [freeze hidden pages](https://developer.chrome.com/docs/web-platform/page-lifecycle-api),
and iPhones [suspend them soon after locking](https://bugs.webkit.org/show_bug.cgi?id=211018). If the connection drops,
the server cancels the AI call, the Concept becomes Unexplored again, and you pay twice. Installing changes nothing.
The fix is for the server to finish and save the text, as the [persistence report](persistence.md) also recommends.

## Can you guarantee you cannot see other people's data?

**Not with this architecture.** You can keep users' data apart from each other, and you can avoid looking at it. You
cannot honestly promise that you are unable to look.

| Promise | What it takes | Possible here? |
| --- | --- | --- |
| **(a)** Users can't see each other's data | An owner on every journey, checked on every request, with tests | Yes, easily |
| **(b)** You don't casually see it | No content in logs or admin pages, encrypted backups, few people with access | Yes. This is a promise about conduct |
| **(c)** You can't see it even if you try | Only the user's devices hold the key, and your server never receives readable text | No, not without a different app |

**Why (c) conflicts.** Your server reads each Concept to write the prompt, receives the answer, and will save and search
it. Anyone who controls the server can read it at those moments, whatever happens on disk.

**What encryption at rest does.** Fly [encrypts volumes by default](https://docs.fly.io/volumes/overview). That helps if
a disk is stolen. It does not stop you, someone with your Fly account, or a bug in the app, because the running app sees
readable data. Encrypting columns yourself also protects leaked backups, but breaks database search.

**What OpenAI keeps.** The code turns off response storage, which avoids the default 30-day copy. By default OpenAI
still [keeps abuse-monitoring logs for up to 30 days](https://developers.openai.com/api/docs/guides/your-data.md),
sometimes longer, and these can include prompts and answers. Cached data can last 24 hours. API data is not used for
training unless you opt in. Zero retention needs OpenAI's approval.

**Options that go further:**

- **Their own OpenAI key.** This moves the bill and the OpenAI relationship to them. It does not hide anything from you
  while requests pass through your server.
- **Encryption in the browser.** Saved data becomes unreadable to you only if the browser also calls OpenAI itself. You
  lose server search and writing that continues after a phone locks, and a lost key means lost data. People must still
  trust the code you send them on each visit.
- **Their own copy.** Each person runs the same container in their own account. **This is the simplest honest route to
  (c)**, because you never hold their data.

**Cheap now, expensive later:**

- Put an owner on every journey, using a stable ID rather than an email address.
- Use random journey IDs, and keep Concept names out of web addresses and logs.
- Build delete and export early, and decide how long backups live.
- Keep the app a self-contained container, so "run your own copy" stays possible.
- Choose between hosting for others and letting them self-host **before** building search and sharing.

**Obligations.** GDPR exempts [purely personal or household activity](https://gdpr-info.eu/art-2-gdpr/). Hosting other
people's data may fall outside that. [Typical duties](https://eur-lex.europa.eu/legal-content/EN/TXT/HTML/?uri=CELEX:32016R0679)
include access and deletion requests, contracts with your providers, and reporting some breaches within 72 hours. I did
not research US state law. Get proper advice before inviting people beyond family and friends.

## Risks

1. **Unexpected spending** is the biggest. Opening a journey triggers a paid request with no further check. During this
   review, a live code update reloaded the canvas and generated the same Concept twice. Sign-in, a rate limit and a
   spend limit must all exist before the first deploy.
2. **iPhone sign-in inside the installed app** is unproven. Test the emailed code on your own phone first. Tailscale is
   the fallback.
3. **Phone disconnects** lose text until the server owns generation.
4. **One server, one disk.** Expect brief downtime on deploys, and keep an outside backup.
5. **Provider terms change.** The container and tunnel move to Render or a VPS with little change.

## Decisions for you

1. Are you happy for Cloudflare to sit in front and handle readable traffic? If not, use Tailscale.
2. Do you own a domain, or will you buy one?
3. What monthly OpenAI limit is right?
4. Is the phone mainly for reading and exploring, with an outline for the map?
5. For others later: a hosted service that asks for trust, or a copy each person runs? You can decide later, but before
   inviting anyone.
6. Which phone and tablet do you use? iPhone needs the earliest sign-in test.

## What this asks of storage

- Use SQLite on Fly's local disk with one app instance. It must not sit on a network share.
- If you choose Azure instead, use PostgreSQL. Fly's [managed PostgreSQL starts at $4](https://docs.fly.io/mpg/overview)
  if SQLite is ever outgrown.
- Keep the database well under 5 GB, the [free plan's volume limit](https://docs.fly.io/about/free-plan).
- Make a scheduled, consistent copy outside Fly.
- Record an owner from the first version, and let generation finish on the server.

## Not verified

- The complete Fly, tunnel and Access path, including streaming through it.
- Access sign-in and manifest loading in an installed iPhone app.
- Touch gestures and speed on real devices.
- Whether 512 MB is enough for both processes. I expect so.
