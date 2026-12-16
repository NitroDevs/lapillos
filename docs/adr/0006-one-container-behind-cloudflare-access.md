# Deploy one container on Fly.io, reached only through a Cloudflare Tunnel and Access

Accepted, 12 December 2026. Not deployed yet. Amended by [ADR 0008](0008-invite-only-sign-in-with-one-time-links.md):
Access becomes one of three sign-in modes, and the app keeps its own People and roles. Amended by
[ADR 0016](0016-fly-behind-cloudflares-proxy-with-invite-only-sign-in.md): the app is deployed behind Cloudflare's proxy
with invite-only sign-in instead, and the tunnel and Access stay a documented way to deploy.

The deployed app is one container on Fly.io, with a small disk for the database, no public port, and `cloudflared`
inside it. Cloudflare Access lets in one email address with an emailed code, and the server checks Access's token on
every request too. The same image runs at home with Docker Compose. [Deploying](../deploying.md) has the steps.

- Fly gives a local disk, which SQLite needs ([ADR 0001](0001-relational-sqlite-ef-core.md)), at about $4 a month of
  usage (checked 12 December 2026), with daily disk snapshots kept 5 days.
- Access needs almost no code, denies by default and is free for one person. Strangers never reach the app.
- Through the tunnel, streamed text isn't held back by Fly's own web proxy.

## Considered

- **Render**: a disk that works with SQLite, at about $7 a month. The fallback if Fly's terms change.
- **Railway**: a volume, but requests are cut off after 15 minutes, or 5 without data.
- **Azure Container Apps or App Service**: no local disk that lasts, so PostgreSQL, at about $12 more a month.
- **A small VPS, or a computer at home**: any database, but the server is yours to maintain. Home is supported, with
  Compose.
- **Tailscale** in place of Access: no public address at all, but every device needs its VPN, and so would guests.
- **Sign-in built into the app**, with Google or Microsoft or with passkeys: more code, a public login page, and on a
  phone's installed app, sign-in redirects have a history of trouble. Passkeys are the natural choice if Lapillos
  becomes a product.

## Consequences

- Exactly one machine (`fly deploy --ha=false`). Deploys cause a short break.
- Cloudflare sees the traffic unencrypted at its edge, and the email account becomes the key, so it needs two-factor
  sign-in.
- Fly's snapshots live on the same server as the disk, so copies are kept elsewhere too
  ([Copies of the database](../backups.md)).
- A spend limit at the provider and the app's own writing limit must both be in place before the first deploy.
- This setup can keep people's journeys apart and keep their text out of logs. It can't promise that whoever runs the
  server is unable to read them, because the server reads every Concept to write the prompt. A copy each person runs
  is the honest route to that promise. See [Ideas](../ideas.md#inviting-others).
