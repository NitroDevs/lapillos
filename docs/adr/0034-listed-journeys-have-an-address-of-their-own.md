# Listed journeys have an address of their own

Accepted, 27 December 2026. [The Public list](../sign-in-and-sharing.md#the-public-list) describes it as built.

A visitor to a hosted Lapillos saw only its sign-in page. An owner can now put a journey that has a public link on a list
that every visitor sees there. A public link is a secret held by those it was sent to: 256 random bits in an address that
no list, index or `Referer` gives away. A list that linked to it would tell it to everyone, for good.

- **Listing is a second choice, after the public link.** It doesn't turn the link on, and turning the link on doesn't list
  the journey. Links that were on when this came aren't listed.
- **The list has its own token for each journey.** It opens the same public page through the same routes, so both show the
  same, and nothing in the web app has to know which it was given. Unlisting deletes it, so the address the list gave out
  answers 404, and the public link goes on for those who have it. Listed again, the journey has a new one.
- **The list says only what the public link shows, or counts it.** Topics, Connections and Cross-links are counted on
  the public map itself, by the code that makes it, not in the database: a count from there would tell of topics not
  explored, of a Bridge not cemented and of the tray. When the journey was started is the one thing added, as Sean asked.
- **Counts are remembered, and nothing else is.** Making 24 maps of 200 Concepts took most of a second, for a page anyone
  may ask for without signing in. A count is kept under the journey and when it last changed. Who is listed, and the name,
  summary and goal of each, is read every time, so a journey taken off is gone from the next answer.
- **Archiving takes a journey off the list, and bringing it back doesn't put it on again.** Its public link still works
  while it is archived, as before. An owner who puts a journey away doesn't expect it on the front page, nor
  to find it there again one day.
- **Owner only, with no say for an admin or an agent**, as with the public link.
- **Everyone who may read the journey is told that it is listed**, an agent too, and only that. Someone who may add to a
  journey shared with them should know that what they add is there for every visitor. The public link stays the owner's:
  that a journey is listed is public already, and the link isn't.
- **A data version of its own**, 40. It is in the database only: a journey file carries no sharing, and an imported journey
  is private.

## Considered

- **Linking to the public link itself.** Nothing new to store but a date. But unlisting could then take nothing back: whoever
  copied the address from the list would keep it until the owner broke it for everyone they had sent it to.
- **The journey's own id in the address**, open only while it is listed. No second token, but a second way into every public
  route, and an id that is in agents' answers and links between journeys would become a public address.
- **Listing that turns the public link on.** One step fewer, but it hides that the journey is open to anyone with the link
  as well, which stays so after it is taken off.
- **A setting to turn the list off.** Nothing shows until an owner lists something, so an instance that doesn't want a list
  has none. It can come if an admin needs one.
- **Letting search engines have it.** The list keeps `noindex`, as public links do. An owner who lists a journey chose the
  visitors of this site, not everyone who searches.
- **Filters and search on the list.** For later, once a list is long enough to need them.
