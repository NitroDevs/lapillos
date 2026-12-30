---
name: People and signing in
parent: Running Lapillos
why: Invite others, and decide what each may do
summary: Invite people with one-time links, and choose how they sign in. Admins look after the server.
written: 2026-12-27
model: claude-opus-5-6
also: Invites, Passkeys
picture: people.webp | People, where an admin invites others
page: docs/sign-in-and-sharing.md | Sign-in and sharing
event: 2026-12-13 | Invited people and passkeys
---
With sign-in on, only people you invite can use the app. An admin makes a link on the **People** page, and sends it, or has the app email it. The link works once.

**Two ways to sign in.** Whoever runs the server chooses one, and neither has a password kept in Lapillos:

- **The app's own links.** A link signs you in. Just after, you can add a passkey, and your fingerprint, face or PIN signs you in from then on.
- **Cloudflare Access.** Cloudflare checks who you are before you reach the app. You still need an invite, and there are no passkeys in Lapillos.

**Two roles.** A reader has their own journeys and reads what others share. An admin can also invite people, choose the AI model, download backups, and see what everyone's requests have cost. Admins can't read private journeys in the app that belong to others.

**A lost device.** With the app's own links, an admin can sign someone out everywhere, remove their passkeys and make a new sign-in link. With Cloudflare Access, end their session in Cloudflare instead.
