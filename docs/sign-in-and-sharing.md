# Sign-in and sharing

**Designed 13 December 2026, built 14 December.** This began as the plan agreed in
[ADR 0008](adr/0008-invite-only-sign-in-with-one-time-links.md), with the server's contracts for the web app, and is now
how it works. Every slice in [Build order](#build-order) is built, apart from OAuth, which waits for a need. What was
settled after the first draft is at the end.

## What is built

The server's first seven slices, and locking a journey for editing. The first, the People, roles and modes, with the setup link and Links mode's sessions:

- `SignIn:Mode`, `PublicUrl`, `AllowHttp` and `SessionDays`, and the refusals to start in [Settings](#settings).
  `Access:Enabled=true` now stops the server starting, with a message saying to use `SignIn:Mode=Access`.
- The People, Invites and Sessions tables. Journeys belong to a Person: the owner, an admin with a fixed id, is made with
  each new database, and what they made with no sign-in stays theirs when they take the setup link.
- Who each request is in every mode, `notInvited`, `signedOut` and `adminOnly`, and the role check on today's admin
  routes, `GET /api/costs` among them, which slice 4 moved to `GET /api/admin/costs`.
- The setup link in the log, `GET /api/sign-in`, `POST /api/invites/look` and `accept`, `POST /api/sign-out`, `/api/me`
  with its sessions, and the held database's code, with `codeRequired` in `GET /api/database`'s status.

The second, invites and People, data version 12:

- The admin's routes in [Admin](#admin): invites made, listed, copied again and revoked, and People listed, changed,
  signed out and removed. Slice 4 added `costThisMonth`.
- Sign-in links an admin copies, and `POST /api/sign-in/link` to use one. The SignInLinks table.
- `X-Requested-With: XMLHttpRequest` on every change to `/api` while sign-in is on, else 403 `requestRefused`.
- Personal Sources for admins only, with `Sources:{id}:Everyone`, as in [Who may do what](#who-may-do-what).
- A removed Person's address can be given to someone else: People's email is unique only among those not removed.

The third, email, with no change to the database:

- The `Email:Smtp` settings and `Email:PerDay`, as in [Email](#email) and [Settings](#settings), and the refusals to
  start with half of them, port 465, or `Tls=None` to a host other than this computer.
- Emailed sign-in links: `POST /api/sign-in/email`, sent in the background, with the limits in [Email](#email).
- Invites emailed when made or copied again, with `send`.
- End-to-end tests against Mailpit in GitHub Actions, as in [Testing email with Mailpit](#testing-email-with-mailpit).

What the routes do that the tables below leave open, for the web app:

- `POST /api/admin/invites` answers `{ invite, link, sent, notSent }`, `invite` as one entry of the list. With `send`
  true it also emails the link to the invite's `email`: `sent` is true once the mail server took it, and otherwise
  `notSent` says why, as `noEmail` (no `Email:Smtp:Host`), `tooManyEmails` (the day's emails are used up) or
  `sendFailed` (the mail server refused, and the log says why). The invite and its link are made either way, so the admin
  can copy it instead. `send` without an `email` is 400 `emailInvalid`, and nothing is made. The email names the admin,
  the role and how many days it works, and leaves the note out. In None mode it is 409 `notInThisMode`, as there is nobody to
  invite. `role` is required. Refusals are 400 `roleInvalid`, `daysInvalid` (outside 1 to 30), `noteInvalid` (over 100
  characters), `emailInvalid`, and 409 `emailTaken`.
- `POST /api/admin/invites/{id}/link` answers as making one does. Its body is optional: `{ send: true }` emails the new
  link to the invite's address, as making one does, saying how many whole days are left (at least 1), and is 400
  `emailInvalid` if the invite has no address. An invite that isn't open is 410 `linkUsed`,
  `linkExpired` or `linkRevoked`. The old link then answers `linkUnknown`, saying a newer link may have replaced it.
- `DELETE /api/admin/invites/{id}` is 204, also for one already revoked, and 410 `linkUsed` for a used one.
- The setup link isn't listed: it is the log's, not an admin's. An unknown id is 404 on every route.
- `GET /api/admin/people` lists removed People too, oldest first: `{ id, name, email, emailConfirmed, role, createdAt,
  lastSeenAt, sessions, journeys, removed, removedAt }`. `lastSeenAt` and `sessions` count unexpired sessions, so they
  are null and 0 in Access mode, which has none.
- `PUT /api/admin/people/{id}` answers the Person as `GET /api/me` does. A new email isn't confirmed; it can't be
  cleared. 404 for a removed Person, 400 `roleInvalid` or `nameInvalid`, 409 `emailTaken` or `lastAdmin`. Two admins
  demoting each other at once can't both succeed.
- `POST /api/admin/people/{id}/sign-in-link` answers `{ link, expiresAt }`, 24 hours, in Links mode only: elsewhere 409
  `notInThisMode`. Each copy is its own link; a newer one doesn't stop an older one. Removing the Person stops them.
- `POST /api/sign-in/link` with `{ token }` answers the Person and sets the cookie, as accepting an invite does, or
  `linkUnknown`, `linkUsed` or `linkExpired`. A copied link doesn't confirm the address; an emailed one does.
- `GET /api/sign-in`'s `emailLinks` is true when `Email:Smtp:Host` is set and the mode isn't None, so the sign-in page
  can offer to email a link, and People to send invites.
- `POST /api/sign-in/email` with `{ email }` is 202 for any valid address, Person or not, and the lookup and the mail
  happen afterwards in the background, so neither the answer nor how long it takes says who has an account. Each new
  link deletes that Person's older unused emailed links. A removed Person gets nothing. It is 409 `notInThisMode` outside
  Links mode, or when email isn't set up, saying to ask an admin; 400 `emailInvalid` for an address that isn't one; and
  429 `tooManyEmails` with `Retry-After` for each of the three limits in [Email](#email). The client is
  `CF-Connecting-IP` only when the request came from this computer, as cloudflared's do in the container, or with
  [the secret Cloudflare adds](deploying.md#telling-visitors-apart); otherwise the connection's address, so nobody can
  pick their own.
- `POST /api/admin/people/{id}/sign-out` is 204, and signs the admin out too if it is them.
- `DELETE /api/admin/people/{id}` is 204, also for one already removed, and 409 `lastAdmin` for the last admin. It ends
  their sessions and unused sign-in links. Their journeys stay, and invites they made stay open.

The fourth, each Person's writing and costs, data version 13:

- Each Person's own writing limit, `WritingLimit:PerPerson:PerHour` (120) and `AtOnce` (3), checked before the app's,
  whose defaults are now 300 and 6, as in [Writing limits](#writing-limits). With no sign-in only the app's applies.
- `ModelCall.PersonId`: the Person who asked for each call to the AI, kept when they are removed.
- `GET /api/me/costs`, `GET /api/admin/costs` with each Person's share, and `costThisMonth` in `GET /api/admin/people`.
  `GET /api/costs` is gone.

What the routes do, for the web app:

- A request that writes, over a limit, is 429 with `code` `personLimit` (the Person's own) or `appLimit` (everyone's),
  and `message`, with `Retry-After` when the hour's allowance is spent. A request turned away for others in progress
  has no `Retry-After`. It counts against the Person who asks, and is counted against both limits only when both let
  it through. The web app can say which: "you have reached your own limit" or "Lapillos is busy for everyone".
- `GET /api/me/costs` answers `{ total, thisMonth }`, each a cost as in [Costs and limits](costs-and-limits.md), for
  every call the signed-in Person asked for, in any journey, and the checks of a provider out of credit they asked
  for. Anyone signed in, in every mode.
- `GET /api/admin/costs` answers what `GET /api/costs` did, `{ total, thisMonth, models }`, and `people`: `{ id, name,
  removed, total, thisMonth }` for each Person who has asked for anything, removed People included, the most expensive this
  month first. Admins only.
- `GET /api/admin/people` gives each Person `costThisMonth`, a cost as above, all zero for someone who hasn't asked for
  anything this month.

The web app's side of slice 4: Costs, in the menu, is for everyone now. Each Person sees what their own requests have
cost, under `What you asked for`, and an admin sees the whole app's too, with each Person's share in `By person`. With
no sign-in, Costs shows the app's alone, which is all the owner's. People gives each Person's cost this month, once they
have asked for anything, and a request turned away says which limit it reached, in the server's words.

The fifth, sharing, data version 14:

- `Sharing` and `SharedAt` on each journey, `Concept.ReaderId`, and each Person's own Visits and place to pick up
  again (`Visit.PersonId` and the `JourneyReadings` table, in place of `LastReadConceptId`), as in [Data](#data).
- [Who may do what](#who-may-do-what) on every journey route, tested route by route for the owner, a Person it is
  shared with to edit or to read, a Person it isn't shared with, and an admin who isn't the owner.
- `PUT /api/journeys/{id}/sharing`, `whose` in the library, and `whose` and `owner` in search.
- `privateJourneys` in `GET /api/admin/people`, and `DELETE /api/admin/people/{id}/journeys` for a removed Person's.

What the routes do, for the web app:

- A journey's view, from `GET /api/journeys/{id}` and when one is started or imported, gains `owner: { id, name }`,
  `access` (`owner`, `edit` or `read`), `sharing` (`private`, `read` or `edit`), and `readerId`, the Person reading.
  `lastReadId` is that Person's own place. Each Concept gains `readerId`, the Person who made it: the owner for the
  root, which they typed, and null for the AI's topics and in an imported journey. A Concept is Yours when its
  `readerId` is the view's `readerId`, or, when it has none, when its `reader` is theirs or empty, as before.
- A journey the Person can't read is 404 on every route, as if it weren't there, for an admin too. A change to a journey
  shared to read is 403 `readOnly`, and a route only the owner may use (sharing, costs, delete) is 403 `ownerOnly` for
  anyone else. Both are answered before the writing limit, so a refused request counts against neither.
- `PUT /api/journeys/{id}/sharing` with `{ sharing: "read" }` or `{ sharing: "edit" }` is 204, also when it is already
  shared that way. Sharing to edit what is shared to edit, then to read, is 409 `cantNarrow`. `private`, or no
  `sharing`, is 400 `sharingInvalid`. `SharedAt` is when it last widened.
- `GET /api/journeys` takes `whose`, `mine` (the default) or `shared`, in any case, else 400 `whoseInvalid`. `shared`
  lists other People's journeys shared with everyone, removed People's included, with the same filters, sorting,
  paging and Subject counts as `mine`. Each summary gains `owner`, `access` and `sharing`, and `startedFrom` and
  `ledTo`, the journeys it is linked to (`id` and `name`) that the Person asking may read.
- `GET /api/search` searches the Person's own journeys and those others shared, and each result gains `whose` (`mine`
  or `shared`) and `owner`.
- `PUT /api/journeys/{id}/last-read` and the Replay are each Person's own, for anyone who can read the journey: each
  Person sees only their own Visits. An export carries the place and Visits of the Person exporting, and leaves out
  personal text for anyone but the owner, whatever `personalText` says.
- Anyone who can edit writes as themselves: their own writing limit and costs, their own name on topics they make, and
  personal Sources only if they could use them on their own journeys. As for one Person, a Concept being written is 409
  to anyone else asking at it, and otherwise the last write wins.
- `GET /api/admin/people` gives each Person `privateJourneys`, how many private journeys they own.
  `DELETE /api/admin/people/{id}/journeys` deletes a removed Person's private journeys, unread, and answers
  `{ deleted }`. It is 409 `notRemoved` for a Person who isn't removed, and 404 for an unknown id. Their shared journeys
  stay, readable by everyone, and editable if shared to edit.

The web app's side of slice 5, built:

- The library: "Mine" and "Shared with me" (`whose`), with the owner's name on each shared journey, and search results
  from shared journeys marked with whose they are.
- On a journey the Person owns, a Share control: private, everyone can read, or everyone can edit. It says that this
  shares with every Person, including those invited later, and that it can be widened but never narrowed or undone, so
  it asks before each step.
- On another Person's journey, the owner's name, and no Share, Delete or Costs. Shared to read, no Explore, Tell me more,
  more topics, Question, own topic, highlight, write afresh or restore: reading, Versions, the Replay and export only.
  Costs stays in the Menu, showing the Person's own costs without the journey's, which are the owner's to see.
- Yours on the map from `readerId`, as above, and other People's topics with their name.
- In export, the choice to include personal text only for the owner. The web app offers no such choice to anyone yet:
  its export always asks for everything, and the server leaves personal text out for anyone but the owner.
- `readOnly` and `ownerOnly` shown in the server's words, should the page and the journey disagree, such as after
  sharing changed elsewhere.
- In People, for a removed Person with `privateJourneys`, "Delete their private journeys", which asks first and says how
  many.

The sixth, public links, data version 15:

- `PublicToken` and `PublicSince` on each journey, as in [Data](#data), with a unique index on the token.
- `PUT /api/journeys/{id}/public` and `DELETE /api/journeys/{id}/public`, owner only, and `publicLink` in the owner's
  view of a journey.
- `GET /api/public/{token}` and `GET /api/public/{token}/concepts/{conceptId}/sections`, open to anyone, with their own
  limit, `PublicLinks:PerMinute`, and the headers in [Public links](#public-links).
- The server's own Access check lets through `/p/…`, `/api/public/…`, `/assets/…`, `/icons/…`, `/manifest.webmanifest`
  and `/favicon.svg`, and nothing else without a token. [Deploying](deploying.md#public-links-with-access) gives Cloudflare's side.
- `Referrer-Policy: same-origin` on every answer.

What the routes do, for the web app:

- `PUT /api/journeys/{id}/public` turns the link on and answers `{ link, since, personalText }`: the whole address
  (`{PublicUrl}/p/{token}`, or `/p/{token}` with no sign-in, where there is no `PublicUrl`), when it was turned on, and
  whether any of the journey's Passages or anchors come from a personal Source, so that the switch can say the model's
  text may still paraphrase them. It is 200 with the same link when the link is already on. `DELETE` is 204, also when
  it is already off. Turning it on again after that makes a new link, and the old one is 404 for good. Both are 403
  `ownerOnly` for anyone else who can read the journey, and 404 for anyone who can't, as for sharing.
- The owner's view of a journey, from `GET /api/journeys/{id}`, has `publicLink`, the same `{ link, since,
  personalText }`, or null when it is off. It is always null for anyone but the owner.
- `GET /api/public/{token}` answers `{ name, rootId, subject, sources, updatedAt, concepts, crossLinks }`. `concepts`
  holds only explored Concepts that can be reached from the root, with the same fields as in a journey's view, but
  `status` is always `reading`, `opened` and `writing` are false, `reader` and `readerId` are null, and an anchor on a
  personal item is left out. There is no owner, access, sharing, Visits, place to pick up again, costs or Versions.
- `GET /api/public/{token}/concepts/{conceptId}/sections` answers a Concept's current Sections as
  `GET /api/journeys/{id}/concepts/{conceptId}/sections` does, for an explored Concept, and an empty list for any other.
  A Passage from a personal Source keeps its title, reference and links, with `text` empty and `textKeptBack` true. A
  Section's picture from a personal Source is left out. Every Passage gains `textKeptBack`, false elsewhere.
  A Section's topic, or a highlight, that leads to an unexplored Concept is left out, as that Concept isn't on the
  public map.
- A token no link has, a link turned off, a deleted journey and a journey whose owner was removed are all 404
  `linkUnknown`, so the address says nothing about which. Adding the owner back would bring the link back, as the token
  is kept.
- Both answer with `Cache-Control: private, no-cache`, `Referrer-Policy: no-referrer` and `X-Robots-Tag: noindex`, as
  does the page at `/p/{token}`. Both also carry a strong `ETag`, a hash of the answer's own bytes, and answer 304 with
  no body when `If-None-Match` names it (or `*`). The journey is read again each time, so nothing is kept on the server,
  and a link turned off is 404 at once, with `Cache-Control: no-store` and no `ETag`. Past `PublicLinks:PerMinute` requests a minute from one client (60 by default), `/api/public`
  answers 429 `publicLimit` with `Retry-After`. Assets' files, which a page asks for all at once, aren't among those and
  have a limit of their own, ten times as high. Nothing under `/api/public` reaches the language model, and no other
  method than `GET` answers there.

The web app's side of slice 6, built:

- The public page at `/p/{token}`: the map and each Concept's text, read-only, from the two public routes, with no
  sign-in, no menu, and no Explore, Tell me more, Question, highlight, Versions, Replay, export or library. A Passage with
  `textKeptBack` shows its title and reference and says its text is kept back. A 404 says the link isn't one Lapillos
  made, or its owner turned it off, and a 429 says to wait, in the server's words.
- On a journey the owner owns, in the Share panel: a public link switch, the link to copy while it is on, and Turn off,
  which asks first and says the old address stops working for good.
- `ownerOnly` and `publicLimit` shown in the server's words.

The Public list, data version 40, as in [ADR 0034](adr/0034-listed-journeys-have-an-address-of-their-own.md):

- `ListedToken` and `ListedAt` on each journey, as in [Data](#data), empty for every journey there was, those with a
  public link among them.
- `PUT /api/journeys/{id}/public/listed` and `DELETE /api/journeys/{id}/public/listed`, owner only, and `listedAt` in
  the owner's `publicLink`.
- `listed` on a journey wherever a signed-in Person sees it.
- `GET /api/public/journeys`, open to anyone.

What the routes do, for the web app:

- `PUT /api/journeys/{id}/public/listed` puts the journey on the list and answers its public link as
  `PUT /api/journeys/{id}/public` does, with `listedAt`, when it was listed. It is 200 with the same `listedAt` when it
  is listed already. It is 409 `publicLinkOff` when the journey has no public link, which is turned on first, by itself,
  and 409 `journeyArchived` when it is archived. `DELETE` is 204, also when it isn't listed. Both are 403 `ownerOnly` and
  404 as for the public link, and neither heeds a lock.
- `publicLink` has `listedAt`, null while the journey isn't listed.
- `listed`, true or false, is for everyone who may read the journey, not its owner alone: on its view from
  `GET /api/journeys/{id}`, on each journey of `GET /api/journeys`, in `setup` of `GET /api/journeys/{id}/overview`, and
  on each of `journeys` and `shared` of `GET /api/me/overview`. It doesn't say where: a journey's address on the list is
  in the list's own answer. A public link's page has no `listed`.
- `GET /api/public/journeys?skip=0&take=24` answers `{ total, journeys }`, the latest changed first, `total` counting
  them all. `take` is at most 24. With nothing listed it is 200 with `total` 0. Each journey is
  `{ link, name, summary, subject, goal, startedAt, updatedAt, topics, connections, crossLinks }`:
  - `link` is its address on the list, `{PublicUrl}/p/{token}`, or `/p/{token}` with no `PublicUrl`. The web app's public
    page opens it as it does any public link. It isn't the public link the owner has.
  - `summary` is the starting Concept's, empty until that is explored. `subject` and `goal` are null when it has none.
  - `topics`, `connections` and `crossLinks` count what the public map at `link` shows: its Concepts, the lines from a
    parent to its child, and the lines across.
- It has the headers, `ETag` and limit of the other public routes, and is the same whoever asks, in every mode.
- While the database is held it is 409 `databaseVersionUnsupported`, as the rest of the api.

The web app's side of the Public list, built:

- The list on the sign-in page, after the sign-in: beside it, or below it on a narrow screen. With nothing listed, or
  when the list can't be had, the page is as it was. **Show more** asks for the next page.
- The same list alone at `/p`, for anyone, in every mode. There it says when nothing is listed, or why it can't be had.
- A journey opened from the list leads back to `/p`. The list adds `#list` to the address, and the page takes it out
  again and keeps it in the browser's history, so an address copied from there is only the journey's.
- The switch in Share…, under the public link while that is on, with what listing shows and to whom.
- "On the Public list" on the journey's card or row in the library, under the masthead on the map, on its overview, and
  on a Person's own.
- Turning the public link off, and Archive journey, say that they take a listed journey off the list.

The public page reuses the map with nothing that writes, and loads outside the sign-in and database checks, whose
routes need a sign-in. The link is shown and copied whole: with no sign-in the server gives only the path, and the web
app puts its own address before it. Turning the link on shows first what it reveals, as in
[The Public preview](#the-public-preview), and turning it off is asked about.

The seventh, passkeys, data version 16, as in [Passkeys](#passkeys):

- The `Passkeys` table, `HowSignedIn` `Passkey`, and `passkeys` in `GET /api/sign-in` and in each Person of
  `GET /api/admin/people`.
- ASP.NET Core's `PasskeyHandler<Person>`, through `AddIdentityCore<Person>` and `PasskeyStore`, which reads Lapillos's own
  tables. The relying party is `SignIn:PublicUrl`'s host, and the origin must be exactly that address's.
- `/api/me/passkeys` and `/api/sign-in/passkey`, below, and `DELETE /api/admin/people/{id}/passkeys`.

What the routes do, for the web app:

- `GET /api/sign-in` has `passkeys`: true in Links mode at an `https://` address with a host name, or at
  `http://localhost`. When it is false, every passkey route answers 409: `notInThisMode` in the None and Access modes,
  else `passkeysUnavailable`.
- **Adding one.** `POST /api/me/passkeys/options` answers `{ ceremony, options }`. Pass `options` to
  `PublicKeyCredential.parseCreationOptionsFromJSON` and then `navigator.credentials.create({ publicKey })`, and post
  `{ ceremony, credential: credential.toJSON() }` to `POST /api/me/passkeys`, within 5 minutes. That answers 201 with
  the passkey, `{ id, name, createdAt, lastUsedAt, backedUp }`. A ceremony is used once, by the session that asked
  for it. Both are 403 `signInAgain` more than 10 minutes after the session signed in, and 409 `tooManyPasskeys` at 10.
  A credential that doesn't check out, a ceremony run out or used, or a passkey already added is 400 `passkeyRefused`.
  If the person cancels the browser's own prompt, nothing is posted.
- **Signing in.** `POST /api/sign-in/passkey/options` answers `{ ceremony, options }` for any passkey of this site, so
  the browser offers them all and the page asks for no address. Pass `options` to
  `PublicKeyCredential.parseRequestOptionsFromJSON` and `navigator.credentials.get({ publicKey })`, and post
  `{ ceremony, credential: credential.toJSON() }` to `POST /api/sign-in/passkey`. That sets the session cookie and
  answers the Person, as `POST /api/sign-in/link` does. Anything refused is 400 `passkeyRefused`, the same for a
  passkey nobody has, a removed Person's and one that doesn't check out. Each client may make 20 such requests a
  minute, then 429 `passkeyLimit` with `Retry-After`.
- **Their own.** `GET /api/me/passkeys` lists them, oldest first. `PUT /api/me/passkeys/{id}` with `{ name }` renames
  one, 400 `nameInvalid` for an empty name or one over 100 characters. `DELETE /api/me/passkeys/{id}` is 204. Another
  Person's passkey is 404, as one that doesn't exist.
- **Admin.** `DELETE /api/admin/people/{id}/passkeys` removes all of a Person's passkeys and answers `{ deleted }`, 404
  for an unknown Person.

The web app's side of slice 7, built, but for browser autofill:

- On the sign-in page, when `passkeys` is true, "Sign in with a passkey", beside the email form or in place of it when
  there is no email. Browser autofill (`mediation: "conditional"` on the email box) can come later.
- In the devices list, the Person's passkeys, with when each was added and last used, and whether it is synced, with
  Rename and Remove, which asks first. "Add a passkey", when `passkeys` is true, which on `signInAgain` says to sign in
  again first. After signing in by an invite or a link, a one-time offer to add one, as that is when it is allowed.
- The browser calls: `parseCreationOptionsFromJSON`, `parseRequestOptionsFromJSON`, `credentials.create`,
  `credentials.get` and `toJSON`, with a plain message where the browser has none of them.
- In People, each Person's passkey count, and "Remove their passkeys", which asks first and says how many.
- `passkeyRefused`, `signInAgain`, `tooManyPasskeys`, `passkeyLimit` and `passkeysUnavailable` shown in the server's
  words.

Locking a journey for editing, data version 22, as in [ADR 0012](adr/0012-locking-a-journey-for-editing.md):

- `LockedById`, `LockedAt` and `LockedUntil` on each journey, as in [Data](#data).
- `PUT /api/journeys/{id}/lock` and `DELETE /api/journeys/{id}/lock`, and `lock` in a journey's view.
- Every route that changes what a journey holds refuses anyone but the lock's holder, the owner too, with 423
  `locked`, as in [Who may do what](#who-may-do-what).

What the routes do, for the web app:

- `PUT /api/journeys/{id}/lock` locks the journey for the Person asking, or renews their own lock, and answers 200
  with the lock, `{ by: { id, name }, since, until }`. Anyone who may edit the journey may: the owner, or anyone it is
  shared with to edit. It is 403 `readOnly` for a journey shared to read, and 404 for one they can't read. When someone
  else holds the lock it is 423 `locked`, with a `message` naming them, the owner included.
- `DELETE /api/journeys/{id}/lock` unlocks it, 204, also when it isn't locked. The lock's holder may, and so may the
  owner, whoever holds it. Anyone else who may edit is 423 `locked`. Access is checked as for locking.
- A journey's view, from `GET /api/journeys/{id}`, has `lock`: `{ by: { id, name }, since, until }`, or null when it
  isn't locked. A lock past its `until` is none. When `lock.by.id` isn't the view's `readerId`, the Person can't change
  the journey until it is unlocked.
- While another Person holds the lock, Explore, Tell me more, more topics, Question, own topic, highlight, write
  afresh, restore a Version, tie together, delete or merge a Concept and the goal are 423 `locked`, with a `message` naming who holds it,
  before the writing limit, so a refused request counts against nothing. Everything else on the journey answers as
  before. The holder's own changes renew the lock once half of it has gone.
- A lock runs out 12 hours after it was taken or last renewed. Removing a Person lets go of their locks. Writing
  already under way when a journey is locked finishes. An export, an import and the public link carry no lock.

Closing the browser's own prompt says nothing, as nothing went wrong. The one-time offer comes after any sign-in by an
invite, the setup link or a sign-in link, whether copied or emailed. The end-to-end tests make and use passkeys with
Chrome's virtual authenticator, on the Links server at `http://localhost:5181`.

The web app's side of slice 3: when `emailLinks` is true, the sign-in page asks for an address and emails a link, and
People has "Email it to them" on a new invite with an address (on unless unticked), and "Email again" on an open
invite with one. When an invite wasn't emailed, People says why, from `notSent`, and shows the link to copy instead.
In the app [installed on a phone](using-the-app.md#installing-it-on-a-phone), the sign-in page also takes a pasted link.

Enums in the api are camelCase strings: `mode` is `none`, `access` or `links`, and `role` is `admin` or `reader`.

## Who uses it

- **Mostly one person**, on a computer at home or a small server in the cloud, with nobody else able to reach the app or
  its api.
- **Sometimes a few more**: the owner sets it up, then invites friends and family over time. Never hundreds, and never
  open sign-up. Inviting someone should take a minute.
- **Anyone, read-only**, through a journey's public link.

## What is decided

From Sean's answers on 13 December 2026:

- **Invite-only.** An admin makes an invite link, which works once and runs out, and carries a role, so an invite can
  make a co-admin. The admin copies the link and sends it however they like, or has the server email it.
- **The first admin** opens a one-time setup link that the server prints in its log on first start.
- **Sign-in by one-time links** to start, emailed through plain SMTP settings, with Resend or Postmark as examples. OAuth
  maybe later.
- **Staying signed in**: a cookie that lasts 30 days and renews while the app is used. Each sign-in is kept on the server,
  so a person sees their devices and signs one out, and an admin can sign out all of a person's devices. Without email,
  an admin copies a one-time sign-in link for someone, as for an invite. Passkeys maybe later.
- **Managing invites**: a list of open, used and expired invites with their role and expiry, to revoke or copy one. A
  list of People beside it, to change a role or remove someone.
- **Three modes**: no sign-in, Cloudflare Access, or the app's own links. A home install may have no email server, so it
  can use no sign-in, Access, or links copied by hand. With Access, the app still keeps its own People and roles,
  matched by Access's email.
- **Roles**: admin, for settings, AI models and keys, Sources, People and invites; and reader.
- **Journeys are private by default.** The owner can share one with the app's other People, to read or to edit. Once
  shared, it can't be unshared.
- **Shared to edit: the last write wins**, unless someone locks the journey. No editing together live. Concept Versions
  keep the old text. Locking is in [ADR 0012](adr/0012-locking-a-journey-for-editing.md): anyone who may edit locks it,
  and then only they change it, the owner too, until they or the owner unlock it, or 12 hours pass.
- **Public links**: read-only, for anyone, at a public address. Public Sources' text only, not Zotero's or a folder's,
  as an export without personal text. Public readers never cause a call to the AI. Never publicly editable.
- **One set of AI keys** for the app. Someone with keys of their own can run their own copy.
- **Writing limits** per Person, under the existing app-wide limit.

## Threat model

What is worth protecting: the AI keys and the money they spend, each Person's private journeys, the admin's personal
Sources (a Zotero library, code in folders on the server), and the admin's powers.

| Who | What they could try | What stops them |
| --- | --- | --- |
| Anyone on the internet | Reach the api, guess links, flood the sign-in form with email requests | Every api route needs a signed-in Person, except sign-in, invites, public links and the Public list, which names only the journeys their owners put on it. Links are 256 bits of randomness. Email requests are limited per address, per client and per day |
| A reader the admin invited | Read others' private journeys, use the admin's Zotero or folders, change settings, spend without limit | Every journey query checks access, and answers 404 when there is none. Personal Sources and admin routes check the role. The per-Person writing limit |
| Someone who gets a link later, from a forwarded email or old chat | Sign in as someone else | Links work once and run out: sign-in in 15 minutes, invites in 7 days by default. Used, revoked and expired links stay refused |
| A mail scanner that opens links | Use up a link before its person does | Opening a link changes nothing. The page asks the person to press a button, which posts the token |
| Another site open in the same browser | Make requests with the person's cookie | The existing check of `Sec-Fetch-Site` and `Origin`, a `SameSite=Strict` cookie, and a required `X-Requested-With` header on every request that changes something |
| Someone with a copy of the database, such as an off-site copy | Sign in, or redeem an invite | Only hashes of session and link tokens are stored. Public link tokens are stored as they are, since the owner copies them again, and give read-only access to public text |
| Someone watching the network at home | Read the cookie | Links mode needs HTTPS: see [Modes](#modes) |
| Whoever runs the server | Read journeys | Not defended, as [ADR 0006](adr/0006-one-container-behind-cloudflare-access.md) says: the server reads every Concept to write the prompt |

Someone who controls a Person's email account can sign in as them. An admin can sign that Person out everywhere and
change their address.

## Modes

`SignIn:Mode` is `None`, `Access` or `Links`. It replaces `Access:Enabled`; the other `Access:` settings stay.

| | None | Access | Links |
| --- | --- | --- | --- |
| Who gets in | Everyone who reaches the port, as the one admin | Whoever Access lets in, if they are a Person | Whoever has a session cookie |
| Where it fits | Home, on the household's network | Fly behind the tunnel, or home behind the tunnel | Fly behind Cloudflare's proxy (as deployed) or the tunnel, or home behind the tunnel or another HTTPS proxy |
| Invites | Not offered | Yes: accepting binds the Access email to the new Person | Yes |
| Sign-in links | No | No: Access signs people in | Emailed on request, or copied by an admin |
| Sessions and devices | No | No: Access keeps its own | Yes |
| Public links | Yes, on the same network | Yes, once Access lets their paths through (see [Public links](#public-links)) | Yes |
| Default | When run with `dotnet run`, and in `compose.yaml` | In the container image | Chosen in the settings |

- **None.** The database has one Person, the owner, an admin, made with the database and named from `Reader:Name`. Every
  request is that Person. Nothing changes from today for someone who stays in this mode.
- **Access.** The server checks Access's token as today, then finds the Person with that email. An email with no Person
  is refused with 403 `notInvited`, unless the request is for the invite or setup routes, so that a new Person can
  accept their invite. Access's policy and `Access:AllowedEmails` still apply first: an invitee must be let in by Access
  too.
- **Links.** The server reads the session cookie and finds its Person. No cookie, or a session that has run out or
  been ended, is 401 `signedOut`.

Changing mode keeps the People. The owner of `None` is the first admin's Person: opening the setup link in another mode
names them and gives them an email, so journeys made with no sign-in stay theirs.

**HTTPS for Links.** The session cookie is `Secure` with the `__Host-` prefix, which browsers keep only over HTTPS. So
Links mode needs `SignIn:PublicUrl` to start with `https://`, and the server won't start otherwise. Cloudflare's proxy
or the tunnel gives HTTPS on Fly, and the tunnel at home. `SignIn:AllowHttp=true` allows an `http://` address on purpose, with a cookie named without
the prefix and not `Secure`, for a network you trust; the logs warn about it each start. `localhost` is allowed over
HTTP without it, for development.

## Data

The data version goes up by one, with no upgrade: an older database is held, as in
[Database versions](database-versions.md), and journey files keep being read from version 5.

**People**

| Column | |
| --- | --- |
| `Id` | A new `Guid` (version 7). What every other table refers to. Never an email address |
| `Name` | Shown on the Concepts they make. At most 100 characters, on one line |
| `Email` | Unique among People not removed, case-insensitive, or empty. Where sign-in links go, and what Access's email is matched with |
| `EmailConfirmed` | True once a link sent to the address has been used, or Access has named it |
| `Role` | `Admin` or `Reader` |
| `CreatedAt`, `InvitedById` | |
| `RemovedAt` | Set when an admin removes them. A removed Person can't sign in and has no sessions |

There is always at least one admin who isn't removed: the server refuses a change that would leave none.

**Invites**, which the setup link is one of:

| Column | |
| --- | --- |
| `Id` | |
| `TokenHash` | SHA-256 of the token, unique. The token itself is never stored |
| `Role` | What the new Person will be |
| `Email` | Empty, or the address it was emailed to, which only that address can then accept in Access mode |
| `Note` | The admin's own label, such as "Mum", at most 100 characters |
| `CreatedById` | Empty for the setup link |
| `CreatedAt`, `ExpiresAt` | |
| `UsedAt`, `UsedById` | The Person it made |
| `RevokedAt` | |

**SignInLinks**: a one-time link for an existing Person, emailed on request or copied by an admin.

| Column | |
| --- | --- |
| `Id`, `TokenHash`, `PersonId` | |
| `Kind` | `Emailed` or `Copied` |
| `CreatedById` | The admin who copied it, or empty when emailed |
| `CreatedAt`, `ExpiresAt`, `UsedAt` | |

**Sessions**

| Column | |
| --- | --- |
| `Id`, `PersonId` | |
| `TokenHash` | SHA-256 of the cookie's value |
| `Device` | A short label made from the browser's `User-Agent`, such as "Safari on iPhone", at most 100 characters |
| `CreatedAt`, `LastSeenAt`, `ExpiresAt` | `LastSeenAt` and `ExpiresAt` are written at most once an hour |
| `HowSignedIn` | `Setup`, `Invite`, `EmailLink`, `CopiedLink` or `Passkey` |

**Changes to journeys**

- `KnowledgeJourney.OwnerId` becomes the owning Person's `Id`, with a foreign key. The constant `me` goes.
- `Sharing`: `Private`, `Read` or `Edit`, and `SharedAt`. It only ever widens.
- `LockedById`, `LockedAt`, `LockedUntil`: who locked it for editing, when, and when the lock runs out. Empty while
  it isn't locked. `LockedById` has a foreign key to People, and removing a Person empties it.
- `PublicToken`: empty, or the public link's token, unique, stored as it is so the owner can copy the link again.
  `PublicSince`.
- `ListedToken`, unique, and `ListedAt`: the token of its address on the Public list, and when it was put there. Empty
  while it isn't listed, and always when `PublicToken` is empty or it is archived.
- `Concept.ReaderId`: the Person who made it, beside the `Reader` name that is kept and exported. "Yours" is a Concept
  whose `ReaderId` is the one reading, or with no `ReaderId`, whose `Reader` name is theirs or empty, as now.
- Where reading stopped, and Visits, become each Person's: `Visit` gets a `PersonId`, and `LastReadConceptId` moves to a
  `JourneyReadings` table of journey, Person and Concept. A Replay shows the Visits of the Person watching it.
- `ModelCall.PersonId`: who asked. Kept, as the call is, when the Person is removed.

**Journey files** don't carry the owner, sharing, public link or listing. An imported journey belongs to whoever imports it,
private, and keeps its `Reader` names with no `ReaderId`.

## Tokens

Every token is 32 bytes from `RandomNumberGenerator`, written in base64url without padding (43 characters). The server
stores its SHA-256 and looks it up by that; a hash of a random token needs no salt or slow hashing.

| Link | Address | Lasts | Used |
| --- | --- | --- | --- |
| Setup | `{PublicUrl}/setup#{token}` | Until used, or the next start | Once. A new one each start while there is no admin who isn't removed, and none after |
| Invite | `{PublicUrl}/invite#{token}` | 7 days by default; the admin chooses 1 to 30 | Once |
| Sign-in, emailed | `{PublicUrl}/sign-in#{token}` | 15 minutes | Once. A newer one for the same Person makes older unused ones stop working |
| Sign-in, copied by an admin | `{PublicUrl}/sign-in#{token}` | 24 hours | Once |
| Public | `{PublicUrl}/p/{token}` | Until the owner turns it off | Any number of times |
| On the Public list | `{PublicUrl}/p/{token}` | Until the journey is off the list | Any number of times |

- **In the fragment.** The token comes after `#`, which browsers never send, so it stays out of the server's logs,
  Cloudflare's logs and `Referer`. The page reads it and posts it. The public link is the exception: it is in the path,
  so that a plain link opens it and Access can let its path through.
- **Nothing happens on opening.** Each page shows what the link is ("Ada invited you to Lapillos as a reader") and has
  one button. Only the button's post uses the token, so a mail scanner opening the link uses up nothing.
- **Once only, even when two arrive together.** Using a token is one `UPDATE ... SET UsedAt = @now WHERE TokenHash = @hash
  AND UsedAt IS NULL AND RevokedAt IS NULL AND ExpiresAt > @now`, and only the request that changed a row goes on.
- **Copying again makes a new token.** An invite's "Copy link" after the first shows a new link and stops the old one
  working, since the old token isn't kept. The list says so.
- **Setup.** At start, if no admin exists who isn't removed, the server makes a setup invite with the role Admin, ends
  any older one, and logs `Open {PublicUrl}/setup#{token} to become the first admin. It works once.` In None mode
  there is always the owner, so no setup link is made until the mode changes and the owner has no email.

## Sessions

Redeeming a link or accepting an invite makes a session and sets its cookie:

```
Set-Cookie: __Host-lapillos=<token>; Path=/; Secure; HttpOnly; SameSite=Strict; Max-Age=2592000
```

- **30 days, renewed.** `SignIn:SessionDays` (30). Each request with less than 29 days left pushes `ExpiresAt` and the
  cookie's `Max-Age` back to 30 days, so the database is written at most about once a day per device.
- **`SameSite=Strict`**: the browser never sends the cookie with a request another site starts. Opening Lapillos from a
  link in an email shows the web app, whose own requests to `/api` then carry the cookie.
- **Ending one.** Signing out deletes the session row and the cookie. A Person can end any of their own sessions. An
  admin can end all of someone's. Removing a Person ends theirs. An ended session is 401 `signedOut` on its next request.
- **Cross-site requests.** The existing check of `Sec-Fetch-Site` and `Origin` stays first. With sign-in on, every
  request to `/api` that isn't `GET` or `HEAD` must also carry `X-Requested-With: XMLHttpRequest`, which the web app
  already sends, and which no other site's page can add without the browser asking the server first. Missing, it is 403
  `requestRefused`.

## Passkeys

A passkey lets a Person sign in again without an email or a link from an admin, which matters most where Lapillos
can't send email. It is a way back in, not a way to join: a Person is still made only by accepting an invite.

- **Adding one.** A Person signed in by an invite, a link or another passkey adds one from their devices list. The
  server asks the browser to make a passkey for this site, with the Person's id as its user handle, their email as its
  name and their name as its display name, and keeps its id and public key. A session may add a passkey only in its
  first 10 minutes, so a session cookie copied from a device later can't add a passkey that outlives it: after that the
  Person signs in again first. At most 10 per Person. Each is named from the device that added it, as sessions are,
  and can be renamed.
- **Signing in with one.** The sign-in page offers "Sign in with a passkey". The browser shows the passkeys it has for
  this site, the Person picks one, and the server checks its signature and makes a session, as a link does, with
  `HowSignedIn` `Passkey`. A removed Person's passkeys don't sign in, and an unknown or refused passkey gets the same
  answer, so the answer says nothing about who has an account.
- **Listing and removing.** Each Person sees their own passkeys, with when each was added and last used, and removes
  any of them. Removing one doesn't end sessions it started; ending sessions is separate, as now. An admin sees how many
  passkeys each Person has, and can remove all of a Person's, such as for a lost phone.
- **Sessions stay as they are.** A passkey only starts a session. The cookie, its 30 days and ending sessions don't
  change.

**Modes.** Passkeys are for Links mode only. With no sign-in there is nothing to sign in to, and with Access, Access
signs people in, with its own login methods, so the passkey routes answer 409 `notInThisMode` there.
`GET /api/sign-in` says whether passkeys can be used, as `passkeys`.

**Site and HTTPS.** A passkey belongs to one site, and browsers make and use passkeys only on HTTPS pages, or on plain
HTTP at `localhost`. So the server takes the site from `SignIn:PublicUrl`: its host is the relying party id, and the
browser's origin, as signed by the passkey, must be exactly that address's origin, scheme and port included. Passkeys
can be used when `PublicUrl` is `https://`, or `http://localhost` with `SignIn:AllowHttp`. With any other plain HTTP
address, or an IP address, which can't be a relying party id, `passkeys` is false and the routes answer 409
`passkeysUnavailable`. Changing `PublicUrl` to another host makes the passkeys made for the old one useless: their
Persons sign in by a link again and add new ones.

**Code.** ASP.NET Core's own passkey handler, `PasskeyHandler<TUser>`, which ships with .NET 11 and checks the
browser's answers: the challenge, origin, relying party, flags, signature and counter. It needs a `UserManager`, so the
server registers `AddIdentityCore<Person>` with a small store over Lapillos's own `People` and `Passkeys` tables. No
Identity tables, `SignInManager`, Identity cookies or password hashing come with it, and no package outside .NET is
added. Each request for options keeps the handler's state on the server for 5 minutes, under a random `ceremony` id
the browser posts back once. Asking for sign-in options is limited to 20 a minute per client.

**Data.** A `Passkeys` table: `CredentialId` (unique), `PersonId`, `PublicKey`, `Name`, `CreatedAt`, `LastUsedAt`,
`SignCount`, `Transports`, `IsUserVerified`, `IsBackupEligible`, `IsBackedUp`, `AttestationObject`, `ClientDataJson` and
`Aaguid`, deleted with its Person. Journey files carry none of it.

## Email

Set in `Email:Smtp`: `Host`, `Port` (587), `UserName`, `Password` (a secret) and `From`, such as
`Lapillos <lapillos@example.com>`. Sent with STARTTLS through .NET's own `SmtpClient`, so no new package. Both examples
offer it on port 587, as their documentation says (checked 13 December 2026):

- **Resend**: host `smtp.resend.com`, user name `resend`, password an API key.
- **Postmark**: host `smtp.postmarkapp.com`, user name and password both the server's API token.

`SmtpClient` can't do TLS from the first byte (port 465), so only STARTTLS ports are supported. Without `Email:Smtp:Host`,
nothing is emailed: invites and sign-in links are copied, and the sign-in page says to ask an admin for a link.

**Asking for a sign-in link** always answers the same, `202`, whether or not the address is a Person, and the mail is
sent in the background, so the answer says nothing about who has an account. Limits, each refused with 429 and
`Retry-After`:

- 3 links per address in 15 minutes;
- 10 requests per client in an hour, by `CF-Connecting-IP` when the request came through the tunnel, otherwise the
  connection's address. Behind Cloudflare's proxy on Fly, every connection comes from Fly's proxy, so this counts
  everyone together until [Cloudflare adds a secret](deploying.md#telling-visitors-apart);
- 100 emails a day for the whole app, so a flood can't hurt the sending account, set by `Email:PerDay`. Invites count
  too. Over it, an invite is still made, with `notSent` `tooManyEmails`.

Emails say what the link is, who asked (for an invite, which admin), when it stops working, and that it can be ignored.
They are plain text, carry the link, say that replies aren't read, and are marked `Auto-Submitted: auto-generated` so
that mail servers don't answer them. The app's own log lines leave the address out, though an error from the
mail server, logged when sending fails, may name it.

To send through Resend, add and verify your domain there, make an API key that can only send, and set
`Email__Smtp__Host=smtp.resend.com`, `Email__Smtp__UserName=resend`, `Email__Smtp__Password` to the key and
`Email__Smtp__From` to an address on that domain. For Postmark, make a server, verify the sender's domain or address,
and set the host to `smtp.postmarkapp.com`, with the server's API token as both the user name and the password. Then set
`SignIn__Mode=Links` and sign in: the next invite with an address can be emailed.

## Who may do what

The server works out, for each journey and Person, one of `Owner`, `Edit`, `Read` or nothing:

- `Owner`: their own journey.
- `Edit` or `Read`: another Person's journey shared that way.
- Nothing: anything else, including another Person's private journey for an admin. It answers 404.

| Request | Owner | Edit | Read | Admin, not owner | Public link |
| --- | --- | --- | --- | --- | --- |
| Open the map, read text, Versions, Replay | Yes | Yes | Yes | No | Public text only |
| Where reading stopped, Visits (their own) | Yes | Yes | Yes | No | No |
| Explore, Tell me more, more topics, Question, own topic, highlight, write afresh, restore a Version, tie together after a merge | Yes | Yes | No | No | No |
| Correct or remove an Event of the Timeline | Yes | Those given for them | No | No | No |
| Export | Yes, with or without personal text | Without personal text | Without personal text | No | No |
| Lock it for editing, or unlock their own lock | Yes | Yes | No | No | No |
| Unlock anyone's lock | Yes | No | No | No | No |
| Costs of the journey | Yes | No | No | No | No |
| Share, turn the public link on or off, put it on the Public list or take it off | Yes | No | No | No | No |
| Delete, merge two Concepts | Yes | No | No | No | No |

While another Person holds a journey's lock, the rows above that change what it holds, and deleting or merging Concepts,
are refused with 423 `locked`, for its owner too. The rest, the owner's sharing, public link, archive and delete among them,
aren't.

**Admin only:** switching and testing AI models, updating a code repository, the held database's choices, the app's
costs, People, invites and copied sign-in links, and the server's settings once they can be changed in the app.

**Personal Sources** (Zotero, folders on the server, and Plex later) are the admin's. A reader isn't offered them when
starting a journey, can't browse them, and a journey they start can't use them, unless `Sources:{id}:Everyone` is
`true`. Public Sources (Wikipedia, Kentico's documentation, public GitHub repositories) are everyone's. A reader asking
at a shared journey that uses a personal Source writes without it: the Section records that Source as `Off` for them.
A PDF kept with a journey is no such Source: whoever may change the journey may
[ask a question of it](using-the-app.md#citing-a-pdf), as they may open it.

## Writing limits

Each Person has their own limit, checked first, and the app-wide limit stays above it as the backstop for a few
people at the same time. A 20-Concept journey is about 20 requests, so a Person can write a few journeys an hour. All
four are settings, to tune once the costs recorded show real numbers:

| Setting | Default |
| --- | --- |
| `WritingLimit:PerPerson:PerHour` | 120 |
| `WritingLimit:PerPerson:AtOnce` | 3 |
| `WritingLimit:PerHour`, for the whole app | 300, up from 60 |
| `WritingLimit:AtOnce`, for the whole app | 6, up from 4 |

A request counts against the Person who asks, whoever owns the journey, and so does its cost. In None mode, where
everyone is the one Person, only the app-wide limit applies. The new app-wide defaults come in with the per-Person
limit, in slice 4. The 429 says which limit was reached, as `code`: `personLimit` or `appLimit`.

What each Person, and everyone together, may spend in a day can be capped too, in dollars, as in
[A daily cap](costs-and-limits.md#a-daily-cap). Its codes are `personDailyCap` and `appDailyCap`, also 429.

## Public links

- **Turning one on** makes a token and returns the link. The owner can copy it again at any time. Turning it off
  deletes the token, and the address answers 404 from then on; turning it on again makes a new one.
- **What it shows**: the map of explored Concepts, their current text, Connections and Cross-links, and Wikimedia
  images. A Passage from a personal Source shows its title with no text, as in an export without personal text, and an
  anchor on a personal item is left out. One from a PDF the journey keeps doesn't show its title either. Concepts show no Reader names, which are People's names or emails. No Versions,
  Replay, costs or export.
- **No AI.** The public api has only `GET` routes, and none of them reaches the language model.
- **Web app.** `/p/{token}` is a page of the web app, which reads the token from the address. In Links mode the web app's
  files are open to all anyway. In Access mode, Cloudflare must let the public paths through: a second Access
  application for the same hostname with the paths `/p/*`, `/api/public/*`, `/assets/*`, `/icons/*`,
  `/manifest.webmanifest` and `/favicon.svg`, and a Bypass policy. The server skips its own Access check for exactly those paths, and for `/p` itself, which Cloudflare lets
  through only if you add it, for [the Public list](#the-public-list).
  [Deploying](deploying.md#public-links-with-access) gives the steps. The web app's files hold nothing private: they are built from this public repository.
- **Headers.** The content security policy stays as it is: images only from the hosts the Sources declare. Public
  answers also carry `Referrer-Policy: no-referrer`, so a click or an image never passes the link on,
  `X-Robots-Tag: noindex`, and `Cache-Control: private, no-cache` with an `ETag`: a browser keeps the answer but asks
  again on each load, getting 304 when nothing changed, so a link turned off stops working at once. `private` keeps
  shared caches, Cloudflare's included, from storing it; [Deploying](deploying.md#public-links-with-access) says to
  add no cache rule for these paths. The `ETag` hashes the answer itself rather than a version kept with the journey,
  so it changes with anything the answer shows, and no change to the journey can forget to bump it. The whole app gets `Referrer-Policy: same-origin`.
- **Limit.** 60 requests a minute per client to `/api/public`, as it is open to anyone, set by `PublicLinks:PerMinute`,
  and ten times as many for Assets' files, which are counted apart. The server tells visitors apart by address only
  through a Cloudflare Tunnel or on its own port. Behind Fly's proxy they all come from the proxy's address and share one
  limit, so `fly.toml` sets a higher one.
- **Owner removed.** A link stops working while its owner is removed, as the journey is then the owner's alone to keep.

### The Public preview

In Share, **Turn on the public link** opens the preview. Only **Make it public** turns the link on.
Once it is on, **What it shows** beside **Copy link** opens a fresh preview, as does **See what visitors can read**
beside **Put it on the list**. Expand a count to see its list. A place shows where it is, as a visitor sees it, and quotes
that show without their words are counted apart.
The preview flags Zotero papers missing an author or year and works quoted at least ten times.

`GET /api/journeys/{id}/public/preview` tells the owner what the journey's public link shows, before they turn it on and
at any time after. It asks nothing of a model and changes nothing. It is 403 `ownerOnly` for anyone else who can read the
journey, and 404 for anyone who can't. It is worked out from what the public routes answer with, so it can't say
something else than they do.

| In the answer | What it is |
| --- | --- |
| `name`, `goal` | The starting Concept's name, and the journey's goal, or null |
| `topics`, `events`, `eras` | How many Concepts, Events and Eras the link shows |
| `works` | What it quotes, the most quoted first: `{ sourceId, title, byline, named, personal, quotes, keptBack, topics, characters, unattributed }` |
| `files` | The Assets it shows, as [Assets](using-the-app.md#assets) has them, with the title the link gives them |
| `pictures` | The pictures, sound and film its text came with from Wikimedia, each once, as a Section's `asset` and `media` have them |
| `agents` | The agents it names, as they wrote parts of its text or dated things: `{ name, sections, dates }` |
| `hidden` | What belongs to the Concepts it shows and is left out: `{ sections, files, events, hopChecks, startedFrom }` |

- **A work** is an article, a paper, a page or a PDF that the text quotes, or a check of a Bridge's Hop on the map. Such
  a check keeps only a title, so its quote counts under the work cited by that title, or as a work of its own when more
  than one is, or the only one is personal. `quotes` counts the same words once, however many Sections quote them,
  `topics` says how many Concepts do, and `characters` how long the words shown are together. `personal` says that it
  comes from a Source of the owner's own, and `keptBack` how many of its quotes show without their words.
- **`named`** is false where the link doesn't say the title, which is there for the owner alone: a PDF kept with the
  journey whose words are left out shows as "A PDF kept with this journey", unless the link shows the PDF itself.
- **`unattributed`** marks a paper from Zotero whose byline has no name or no year, so that the owner can put that right
  in Zotero.
- **An agent** may have written from things the journey doesn't name, which no list can show. Who the agent wrote for
  isn't in the answer.
- **`hidden.sections`** has `{ id, concept, fromDocuments, quotes, agent }` for each personal Section, and
  **`hidden.events`** `{ id, concept, name, date, uncited }` for each Event, where `uncited` is a public one whose quoted
  words are no longer in the text. `hidden.hopChecks` counts the checks of a Bridge's Hops that stay out, as
  that of the Hop that closes one always does, and `hidden.startedFrom` names the Concepts that were started from a
  personal item and don't say which.
- **`hidden.files`** has the personal Assets linked with the Concepts shown, and each PDF their text cites, personal parts
  included, that is linked with none of them. Such a PDF has no `concepts`, and is left out even when it is public.
- **What is never public** isn't in the list, as no public link shows it: the owner's name, who read what, Chats, costs,
  Versions, the web pages readers added to a Concept, the tray of Loose topics, and topics nobody explored. A Bridge's
  stones are the exception, and count among `topics`.

### The Public list

An owner can put a journey that has a public link on a list that anyone who visits sees, beside the sign-in.

- **A choice of its own.** A public link stays with those it was sent to. No journey is listed until its owner says so.
- **An address of its own.** The list never tells the public link. It gives each journey another address, which shows the
  same. Taking the journey off the list ends that address, and the public link goes on for those who have it. Listed
  again, it has a new one.
- **What a visitor sees**: its name, summary, Subject and goal, when it was started and last changed, and how many
  topics, Connections and Cross-links its public map shows. Not whose it is, what it cost, or that it holds more. All but
  when it was started is on the public link too.
- **Off the list** when the public link is turned off, or the journey is archived or deleted, or its owner removed.
  Neither turning the link on again nor bringing the journey back lists it again.
- **No admin's say.** An admin sees the list as anyone does, but can't take another Person's journey off it, as they
  can't turn off its public link, other than by removing the Person.
- **Everyone who may read it is told** that it is listed, in the library, its overview and its map, so that a Person who
  adds to a journey shared with them knows that every visitor may read it. The link stays the owner's alone.
- **Agents** can't list a journey, as they can't turn on a public link. They see that one is listed, as the Person does.
- **With Access**, a visitor who isn't signed in to it never reaches the app's root. The list can be shown at `/p`, once
  [Cloudflare lets that path through](deploying.md#public-links-with-access).

## The api

Every error is JSON with `code` and `message`, as the api's are now. New codes: `nameInvalid`, `emailInvalid`,
`roleInvalid`, `daysInvalid`, `noteInvalid` (400), `signedOut` (401), `notInvited`, `adminOnly`, `requestRefused`
(403), `linkUnknown` (404), `linkUsed`, `linkExpired`, `linkRevoked` (410), `lastAdmin`, `emailTaken`, `notInThisMode`
(409), `personLimit`, `appLimit`, `personDailyCap`, `appDailyCap`, `tooManyEmails`, `publicLimit` (429), and for passkeys `passkeyRefused` (400), `signInAgain` (403), `tooManyPasskeys`, `passkeysUnavailable` (409) and `passkeyLimit` (429).

### Signing in

| Request | Who | What it does |
| --- | --- | --- |
| `GET /api/sign-in` | Anyone | `{ mode, emailLinks, person, accessEmail }`: the mode, whether email is set up, the signed-in Person or null, and in Access mode the address Access let in, so that a page can say who isn't invited. The web app asks this first |
| `POST /api/sign-in/email` | Anyone, Links mode with email set up | `{ email }`. 202 for any valid address. Sends a link if the address is a Person's |
| `POST /api/sign-in/link` | Anyone, Links mode | `{ token }`. Uses a sign-in link, makes a session, sets the cookie, returns the Person |
| `POST /api/sign-in/passkey/options`, `POST /api/sign-in/passkey` | Anyone, Links mode with `passkeys` | Signs in with a passkey, as in [What is built](#what-is-built) |
| `POST /api/sign-out` | Signed in, Links mode | Ends this session. 204 |
| `POST /api/invites/look` | Anyone | `{ token }`. What the invite is, without using it: `{ setup, role, invitedBy, note, expiresAt, email }`. Setup links too, with `setup` true and no `expiresAt` |
| `POST /api/invites/accept` | Anyone, or the Access email in Access mode | `{ token, name, email? }`. Makes the Person, uses the invite, and in Links mode signs in. Returns the Person, as `GET /api/me`. In Access mode, `email` is Access's, and must match the invite's if it has one. 409 `emailTaken` if a Person has it. The setup link names the owner and gives them the email, needed in Links mode, and is used once, even by two requests at the same time |

### The signed-in Person

| Request | What it does |
| --- | --- |
| `GET /api/me` | `{ id, name, email, emailConfirmed, role }` |
| `PUT /api/me` | `{ name }` |
| `GET /api/me/sessions` | Their sessions: `{ id, device, createdAt, lastSeenAt, current }` |
| `DELETE /api/me/sessions/{id}` | Ends one. Ending the current one signs out |
| `POST /api/me/sessions/end-others` | Ends all but this one |
| `GET /api/me/costs` | What their own requests have cost, this month and in all |
| `GET /api/me/overview?timeZone=` | Their own journeys together, with their spending and reading over time, as in [A Person's overview](using-the-app.md#a-persons-overview) |
| `GET /api/me/passkeys` | Their passkeys: `{ id, name, createdAt, lastUsedAt, backedUp }` |
| `POST /api/me/passkeys/options`, `POST /api/me/passkeys` | Adds one, as in [What is built](#what-is-built) |
| `PUT /api/me/passkeys/{id}`, `DELETE /api/me/passkeys/{id}` | Renames one, `{ name }`, or removes it |
| `GET /api/me/agent-tokens`, `POST /api/me/agent-tokens`, `DELETE /api/me/agent-tokens/{id}` | Their agent tokens, while `Mcp:Enabled` is on, as in [Lapillos as an MCP server](mcp-server.md#agent-tokens). `GET /api/me` has `mcp: { enabled, write }` |

### Admin

| Request | What it does |
| --- | --- |
| `GET /api/admin/invites` | Every invite: `{ id, role, note, email, state, createdBy, createdAt, expiresAt, usedBy, usedAt }`, `state` being `open`, `used`, `expired` or `revoked`. Newest first |
| `POST /api/admin/invites` | `{ role, days?, note?, email?, send? }`. Returns the invite and its `link`, shown this once. With `send` and email set up, emails it to `email` |
| `POST /api/admin/invites/{id}/link` | `{ send? }`. A new link for an open invite, stopping the old one, emailed to its address with `send` |
| `DELETE /api/admin/invites/{id}` | Revokes an open invite |
| `GET /api/admin/people` | `{ id, name, email, emailConfirmed, role, createdAt, lastSeenAt, sessions, journeys, costThisMonth, removed, removedAt, privateJourneys, passkeys }` |
| `PUT /api/admin/people/{id}` | `{ role?, email?, name? }`. 409 `lastAdmin` if it would leave no admin |
| `POST /api/admin/people/{id}/sign-in-link` | Returns a one-time sign-in `link` for them, for 24 hours |
| `POST /api/admin/people/{id}/sign-out` | Ends all their sessions |
| `DELETE /api/admin/people/{id}` | Removes them: no sign-in, no sessions. Their journeys stay, as below |
| `DELETE /api/admin/people/{id}/passkeys` | Removes all their passkeys. `{ deleted }` |
| `DELETE /api/admin/people/{id}/agent-tokens` | Revokes all their agent tokens. `{ deleted }`. People has each one's count as `agentTokens` |
| `GET /api/admin/costs` | What `GET /api/costs` returns now, with each Person's share. `GET /api/costs` goes |

The admin-only routes that exist now keep their addresses and gain the role check: `PUT /api/models/current`,
`POST /api/models/{provider}/test`, `POST /api/sources/git/repositories/{owner}/{repo}/update`, and the database
routes below.

### Journeys

- `GET /api/journeys` takes `whose`: `mine` (the default) or `shared`, other People's journeys shared with everyone.
  `GET /api/search` searches both, and says whose each result is.
- Each journey's view gains `owner: { id, name }`, `access` (`owner`, `edit` or `read`), `sharing` and, for the owner,
  `publicLink`. The web app hides what `access` doesn't allow; the server refuses it anyway, with 404 for a journey
  the Person can't read and 403 `readOnly` for a change to one they can only read.
- `PUT /api/journeys/{id}/sharing`, `{ sharing: "read" | "edit" }`, owner only. 409 `cantNarrow` for anything that would
  share less than now.
- `PUT /api/journeys/{id}/public` turns the public link on and returns it; `DELETE` turns it off.
- `PUT /api/journeys/{id}/public/listed` puts the journey on the Public list; `DELETE` takes it off. `listed` tells
  everyone who may read the journey whether it is there.
- `GET /api/journeys/{id}/public/preview`, owner only, tells what the public link shows, whether or not it is on, as in
  [The Public preview](#the-public-preview).
- `GET /api/journeys/{id}/export` ignores `personalText=true` for anyone but the owner.

### Public

| Request | What it does |
| --- | --- |
| `GET /api/public/journeys?skip=&take=` | The Public list, a page at a time |
| `GET /api/public/{token}` | The map, as a journey's view without owner, sharing, Readers or where reading stopped |
| `GET /api/public/{token}/concepts/{conceptId}/sections` | A Concept's current text, personal Passages without their text |
| `GET /api/public/{token}/timeline` | The public Events of the Concepts the map shows, and the Eras, as in [Dating a journey](mcp-server.md#dating-a-journey) |

### While the database is held

People and sessions are in the database, so while it is held (see [Database versions](database-versions.md)) the server
can't tell who is an admin. With sign-in on, the held database's three choices then also need the code the server
prints in its log when it holds the database: `{ confirm, code }` to delete or rename, and `?code=` to download the copy.
Without it, or with the wrong one, they answer 403 `codeRequired`. The status says whether they need it, as
`codeRequired`: true only while the database is held with sign-in on, so that the web app can ask for the code from the
start. The code is 12 letters and digits; spaces, dashes and
case don't matter. `GET /api/database` stays open, so the web app can explain. In None mode nothing changes.

## Settings

| Setting | |
| --- | --- |
| `SignIn:Mode` | `None`, `Access` or `Links` |
| `SignIn:PublicUrl` | The address people use, such as `https://lapillos.example.com`, to build links. Needed in Access and Links modes |
| `SignIn:AllowHttp` | `true` to allow an `http://` `PublicUrl` in Links mode |
| `SignIn:SessionDays` | 30 |
| `SignIn:InviteDays` | 7, the default for a new invite |
| `Email:Smtp:Host`, `Port`, `UserName`, `Password`, `From` | Optional. See [Email](#email) |
| `Email:Smtp:Tls` | `StartTls`, or `None` for a test server on this computer, such as Mailpit. See [Testing email with Mailpit](#testing-email-with-mailpit) |
| `Email:PerDay` | 100, the emails the whole app sends in 24 hours |
| `WritingLimit:PerPerson:PerHour`, `WritingLimit:PerPerson:AtOnce` | 120 and 3. The app-wide `WritingLimit:PerHour` and `AtOnce` become 300 and 6 |
| `Sources:{id}:Everyone` | `true` to let readers use a personal Source |
| `PublicLinks:PerMinute` | 60, the requests a minute one client may make to `/api/public`, beside ten times as many for Assets' files |
| `Reader:Name` | Now only the name of None mode's owner, until it is changed in the app |

The server won't start in Links mode without an `https://` `PublicUrl` (or `AllowHttp`), in Access or Links mode
without `PublicUrl`, with half the SMTP settings (a host with no `From`, or a user name with no password), port 465, a
`Tls` of `None` to a host other than `localhost` or `127.0.0.1`, an `Email:PerDay` below 1, or a `PublicLinks:PerMinute` below 1 or above 10000.

## Code

Starting points, not limits:

- `IReaderIdentity` becomes `ICurrentPerson`, filled by one middleware per mode after the database gate, and read by
  every endpoint in place of `JourneyEndpoints.Me`. `Readers.cs` keeps `Tidy` and the name rules.
- One `JourneyAccess` helper answers `Owner`, `Edit`, `Read` or nothing, and every query that has `OwnerId == Me`
  today goes through it, with a test for each route that a Person without access gets 404.
- Admin routes go in groups with one filter that checks the role.
- The writing limit becomes a partitioned limiter by Person, in front of the app's.
- `UseCloudflareAccess` stays as the Access mode's check, skipping only the public paths.
- Tests run every route in each mode with the scripted model, as the api tests do now.

## Testing email with Mailpit

Sean's suggestion, 13 December 2026: the invite and sign-in emails are tested end to end against
[Mailpit](https://github.com/axllent/mailpit), a mail server for tests that keeps what it receives and shows it through
a REST API. Its image is `axllent/mailpit`, with SMTP on port 1025 and the API on 8025 by default.

- **In GitHub Actions**, the `browser` jobs start Mailpit as a service container, its image pinned by digest as the
  package rules say. Playwright starts a second server for these tests, in Links mode on port 5181 with its own database,
  `Email:Smtp:Host=localhost`, `Port=1025` and `Tls=None`, and keeps its log in a file, where the tests find the setup
  link to become the first admin.
- **The tests** (`e2e/email.spec.ts`) make an invite with `send`, find the email to that address through Mailpit's API
  (`/api/v1/search` and `/api/v1/message/{id}`), take the link from its text, open it in the browser, join, and check
  that they are signed in. They ask for a sign-in link, open it, and check it can't be used twice; check that an
  address with no account gets no mail; and check the limit of 3 links per address. Each test sends to its own address,
  and each request gives its own client address, so tests don't read each other's mail or share a limit. They ask for
  sign-in links through the api until the web app has a form for it. Links running out are tested in the .NET tests,
  which can move the clock.
- **Locally**, the same with `docker run -p 1025:1025 -p 8025:8025 axllent/mailpit` and then
  `npm --prefix src/web run e2e`, and Mailpit's own page on port 8025 shows what was sent. `MAILPIT_URL` points the
  tests at another Mailpit. Without Mailpit they are skipped, except in GitHub Actions, where they fail.
- **The .NET tests** keep a fake sender, as they keep a fake model, so `dotnet test` needs no container.

Mailpit doesn't offer STARTTLS unless given a certificate, so `Email:Smtp:Tls` is `StartTls` by default and `None` for
it. The server refuses to start with `None` unless the host is `localhost` or `127.0.0.1`, so real mail never goes out
unencrypted.

## Build order

Each slice is a branch from main, with its tests, and the version goes up in the first slice that changes the
database.

1. **People, in every mode.** Built: see [What is built](#what-is-built). The People table, `OwnerId` as a Person, `ICurrentPerson`, None mode's owner, Access mode
   matched by email with `notInvited`, `SignIn:Mode` and `PublicUrl`, `GET /api/sign-in` and `/api/me`, the admin
   check on today's admin routes and the held database's code. Data version up.
2. **Invites and sessions.** Built. Invites with the setup link in the log, Links mode's cookie and sessions, copied sign-in
   links, the People and invites routes, devices and signing out, `X-Requested-With` on changes, personal Sources for
   admins only.
3. **Email.** Built. SMTP, emailed sign-in links and invites, the email limits, the docs for Resend and Postmark, and
   end-to-end tests against Mailpit.
4. **Per-Person writing and costs.** Built. The per-Person limit and the app-wide limit's new defaults, `ModelCall.PersonId`,
   `/api/me/costs`, each Person's share in `/api/admin/costs`.
5. **Sharing.** Built. Read and edit sharing, the library's `whose`, each Person's own Visits and reading place, `ReaderId`, and
   the access table above, tested route by route.
6. **Public links.** Built. The token, the public routes and their limit, the headers, and Access's bypass in the docs.
7. **Passkeys.** Built. As in [Passkeys](#passkeys).
8. **Locking a journey for editing.** Built, as in [ADR 0012](adr/0012-locking-a-journey-for-editing.md).
9. **Later, if wanted:** OAuth as another way to accept an invite.

The web app's pages for each slice (sign-in, setup and invite pages, devices, People and invites, the sharing and public
link controls, and the public page) are built locally with Claude Code, against these contracts.

## Decided after the first draft

Sean agreed to each of these on 13 December 2026:

1. **Sharing is with everyone in the app**, including People invited later, not with chosen People. Picking People per
   journey can come later.
2. **Sharing only widens.** A journey shared to read can later be shared to edit, never edit back to read.
3. **A public link can be turned off**, since its address can travel far beyond the app. "Can't be unshared" is about
   sharing with People.
4. **Removing a Person** ends their sign-in and sessions. Their journeys stay: private ones unseen by anyone, shared ones
   still readable by others. An admin can delete their private journeys, unread, from the People list. Deleting a
   Person outright can wait.
5. **Only admins invite.**
6. **Access mode still needs an invite.** No Person is made just because Access let an email in, so roles and the People
   list have one source, and Access's policy can stay broad.
7. **Personal Sources are admins' only** by default, with `Sources:{id}:Everyone` to open one to everyone.
8. **Personal text and public links.** The model's text can still paraphrase a personal Passage, even with the Passage's
   own text left out, as in an export now. The public link switch says so, rather than refusing public links for
   journeys that used personal Sources.
9. **Plain HTTP with links is refused** unless `SignIn:AllowHttp` is set.
10. **This design has its own page**, linked from [Ideas](ideas.md#inviting-others), though the repo keeps plans in
    `docs/ideas.md`, as it is long. It becomes how things work as slices land.
11. **Higher writing limits**: 120 an hour and 3 at once for each Person, and 300 an hour and 6 at once for the app, all
    settings, as in [Writing limits](#writing-limits). A cap in dollars came later, as in
    [A daily cap](costs-and-limits.md#a-daily-cap).

## Terms for CONTEXT.md, once built

Person, Invite, Owner and Sharing are in CONTEXT.md now.

- **Public link**: an address that shows a journey's public text to anyone, read-only.
