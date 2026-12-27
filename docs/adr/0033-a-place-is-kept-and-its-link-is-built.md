# A place is kept as what it is, and the link that opens it is built

Accepted, 27 December 2026. Issue [#203](https://github.com/NitroDevs/lapillos/issues/203), which has what was compared and
what Google's pages said then. Builds on [ADR 0024](0024-diagrams-and-journey-assets.md).

A journey about an eruption, a battle or a building is easier to follow with the place at hand. Google Maps can show one as
a link, as a map inside the page, or as a picture. The map inside needs a key and a billing account on every server that
runs Lapillos, and shows Google who reads. The picture may not be stored by Google's terms.

**A link comes first, with nothing to set up, and what is stored is enough to draw a map in the app later.**

- **The place is kept, not the link.** A Map Asset is a definition: a place, coordinates or both, with a zoom and Google's
  place ID when known. The server builds the link for each answer, as it does a Source's, so a stored or imported journey can't carry
  one that leads elsewhere, and a change in how Google's links are written changes one method. All but the place ID belongs
  to no one map service.
- **Everything a link gives of those is kept**, even what the first link doesn't use: what is dropped at saving can't be got
  back. Beside a place, the coordinates are where the place is when the link says, and otherwise the middle of the view.
- **A pasted link is read, never opened.** A shortened one holds no place, only an address that Google redirects. Following it
  would add Google to the hosts the server contacts, at an address someone else chose, so it is refused, with what to do
  instead. Directions, Street View, My Maps and saved lists are refused whole rather than kept in part.
- **A link copied from the address bar is read as far as it can be.** Google documents the links others may make, not those.
  If their layout changes, reading them gives less or is refused, and nothing already kept is touched. The app shows what was read
  before it is saved, through `POST /api/maps`.
- **A kind with no file is named as one.** A Diagram was told from an image by having text. With a second kind whole in its
  row, `AssetKinds` says which kinds have a file, for exports, imports, the room left, deleting, backups and the check for missing files.

A live map would need a setting for the key, `frame-src` in the content security policy while it is set, and a reader's choice to load it.
Coordinates alone would show there without a pin unless they are turned into a plus code, and nothing kept says whether a
place's words mean one place or a search for many.
