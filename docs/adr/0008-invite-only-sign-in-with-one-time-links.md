# Invite-only sign-in with one-time links, in three modes

Accepted, 13 December 2026. Not built yet. [Sign-in and sharing](../sign-in-and-sharing.md) has the design.

Lapillos keeps its own People, each an admin or a reader, and owns sign-in itself. Nobody signs up: an admin makes an
invite link, with a role, and sends it however they like, or has the server email it. Opening a one-time link signs a
browser in for 30 days, renewed while it is used. Later sign-ins are by a link emailed on request or, with no email set
up, one an admin copies. The server keeps each sign-in, so a person can see their devices and sign one out.

How a request is signed in is one setting, `SignIn:Mode`:

- **None**: no sign-in. Every request is the one admin, as today. For a computer at home that only the household reaches.
- **Access**: Cloudflare Access lets people in, as in [ADR 0006](0006-one-container-behind-cloudflare-access.md), and the
  server matches the email in Access's token to a Person. Invites still decide who is a Person, and with which role.
- **Links**: the app's own sign-in, by one-time links. Email is optional.

Journeys are private to their owner by default. The owner can share one with everyone in the app, to read or to edit,
and can't take that back. The owner can also give it a public link, which anyone can read without signing in: public
Sources' text only, and never a call to the AI.

- Most installs have one person, and some invite a few friends and family over time. Invites cover both, with no sign-up
  page to defend.
- A link is the one sign-in that works with no email server, as many home installs have none: the admin copies it.
- One set of People and roles in every mode means sharing, admin and limits work the same way behind Access as without
  it, and journeys made with no sign-in keep their owner when sign-in is turned on.
- Sessions kept on the server can be listed and ended, which a signed token can't.

## Considered

- **Passwords**: a reset flow, and the server holding something worth stealing. A one-time link does the same job.
- **OAuth with GitHub, Google or Microsoft**: no email server needed, but a registered app at each provider, redirects
  that misbehave in installed phone apps, and most of what OAuth offers, open sign-up above all, is unwanted. Can be
  added later as one more way to redeem an invite.
- **Passkeys first**: the best sign-in, but enrolling one still needs a first sign-in, which is a link. A good next step
  once links work.
- **Cloudflare Access alone**, as in ADR 0006: no code, but no roles, no sharing, no public links, and Access's policy
  becomes the list of people. Kept as a mode, under the app's own People.
- **A signed cookie with no server record** (a JSON Web Token): nothing to look up per request, but no way to list or
  end a device's sign-in before it runs out.

## Consequences

- This amends ADR 0006: the app now has a sign-in page of its own in Links mode, and the web app's files are served to
  anyone, as the sign-in page needs them. The api stays closed to anyone not signed in, except public links.
- Every query that today takes the owner `me` takes a Person instead, and a check of what that Person may do with the
  journey: own it, edit it, or read it. A journey someone may not read answers 404, as one that doesn't exist.
- Spending is counted per Person, and the writing limit gets a per-Person part under the app-wide one.
- Personal Sources, such as Zotero and folders on the server, are the admin's: readers can't use or browse them unless
  the admin opens them up.
- Links mode needs HTTPS for its cookie, so it needs the tunnel or another HTTPS proxy, not a bare port at home.
- Email links go through whatever SMTP server the admin sets. Where none is set, every link is copied by hand.
- The database and journey files change, so the data version goes up, with no upgrade: saved journeys are disposable
  until deployed.
