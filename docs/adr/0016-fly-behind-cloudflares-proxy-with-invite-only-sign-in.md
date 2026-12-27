# Fly behind Cloudflare's proxy, with invite-only sign-in

Accepted, 16 December 2026. Deployed. Amends [ADR 0006](0006-one-container-behind-cloudflare-access.md): the tunnel and
Access stay a supported way to deploy, but are no longer the only one.

The deployed app is reached at a subdomain on a Cloudflare-managed domain, proxied by Cloudflare to the app's own
address on Fly. `fly.toml` gives the app a public port, an `[http_service]` on 8080, and the server listens on every
address inside the container. There is no tunnel and no Access. The server's own invite-only sign-in,
`SignIn__Mode=Links` from [ADR 0008](0008-invite-only-sign-in-with-one-time-links.md), decides who gets in, with invites
and sign-in links emailed through an SMTP service.

- Invited People sign in on any device with an emailed link or a passkey. Access would have needed every guest added
  to its policy as well as invited, and sends its own codes.
- One fewer moving part: no tunnel token, no Zero Trust applications, and no `cloudflared` sharing the machine's
  512 MB.
- Every api route but sign-in, invites, public links and the held database's needs a signed-in Person already, so
  strangers who reach the server can't spend or read anything.

## Considered

- **The tunnel with Links mode, no Access**: the same sign-in, and no public port on Fly. It still needs the tunnel
  and its token, and with Links mode deciding who gets in, hiding the port adds little.
- **The tunnel and Access, as in ADR 0006**: still documented in [Deploying](../deploying.md), and the better choice
  for one person, or where strangers must not reach the app at all.
- **Fly's own address, `<app>.fly.dev`, with no Cloudflare**: simplest, but no address of our own, and nothing in front
  of the app.

## Consequences

- The server is on the internet, behind Cloudflare's proxy. `AllowedHosts` names only the subdomain, so requests to
  `<app>.fly.dev`, which skip Cloudflare, are refused. Its sign-in, its checks of requests from other sites and its limits are the whole defence.
- Cloudflare's SSL mode must be Full (strict), with Fly holding a certificate for the subdomain (`fly certs add`).
  Flexible loops, as Fly redirects plain HTTP to HTTPS.
- Fly's health check goes to the machine's own address, which `AllowedHosts` refuses, so `fly.toml` has no HTTP check:
  Fly checks only that the port takes connections.
- The machine never stops for being idle (`auto_stop_machines = "off"`), so writing in the background is never cut off.
- The email limit per client can't tell clients apart: the server trusts `CF-Connecting-IP` only from the tunnel on the
  same computer, and through Fly every request comes from Fly's proxy. The limits per address and per day still apply.
  Since 26 December 2026, a secret that a rule in Cloudflare adds to each request can tell the server that the header is
  Cloudflare's, as in [Telling visitors apart](../deploying.md#telling-visitors-apart). Trusting the header alone would let
  anyone who reaches Fly directly choose their address. Fly's proxy has no option to ask for Cloudflare's certificate, and
  the tunnel, which would close the port, was left as it is above.
- Streamed text now passes through Fly's proxy as well as Cloudflare's, which ADR 0006 avoided. Not yet checked on long
  replies.
- Going back to the tunnel means removing `[env]` and `[http_service]` from `fly.toml` and setting `TUNNEL_TOKEN`, as
  `fly.toml` says.
