# A journey is private or public, with nothing hidden inside

Accepted, 1 January 2027, from [issue 270](https://github.com/NitroDevs/lapillos/issues/270).
[Who sees, copies, exports and imports a journey](../asset-rules.md) describes it as built.

Parts of a journey could be marked personal: a Section, a quote, an Asset, a dated Event, the check of a Hop
([ADR 0017](0017-one-journey-schema-for-import-and-an-mcp-server.md)). A public link, an export and an agent's token each
left them out in their own way. What the app wrote in a private journey went without them too, where nobody else could see
it: a later answer, a summary, a Chat and a search each had to work out what they might be told.

The marks promised more than they kept. A public page hid a quote, and showed what the AI wrote from it. Every new
feature had to settle again what a mark meant for it, and where one got that wrong, something meant to be hidden showed.

## Decided

- **A journey has one reach, and all of it goes that far.** It is the owner's alone, shared with the People of the server,
  or has a public link as well. A public link shows its whole text, its quotes, its dates and its files, a PDF in full.
- **The Public preview is the one guard.** It says what a public link shows, counted by the code that builds the page,
  before the link is turned on and at any time after
  ([The Public preview](../sign-in-and-sharing.md#the-public-preview)).
- **Some things aren't the journey's.** A public link still never shows whose it is, who read what, Chats, costs, earlier
  Versions, web pages readers added, a topic nobody has explored unless a Bridge runs through
  it, or a file that nothing shown uses.
- **Only its owner exports a journey, and exports all of it.** Somebody it is shared with got an export without the
  personal parts. With nothing to leave out it would be a copy of everything, files included, so it waits for a choice of
  its own.
- **An agent sees what its Person sees.** A token that searches its Person's own Sources is a separate choice, `ownSources`.
- **Whose Sources may be used is a different question, and stays as it was.** A Zotero or Plex library and folders on the
  server are an admin's, unless opened to everyone. What was written from them is part of the journey.
- **What was marked is kept, and shows.** The upgrade to version 48 takes the marks off and deletes no text. Public links
  stay on, so what they hid shows once the server is upgraded, which the release notes say. An older file still
  imports, as a private journey, and the answer says how many of its parts were marked.
- **Tokens that were promised less stop.** One made without personal text would have read more than its maker agreed to. So
  would one of a reader's: with personal text it still didn't read all of another Person's journey.
- **Whoever still asks for a personal part is refused,** rather than having it kept where everyone sees it: an agent, a file
  that says it is of version 48, or a page of an earlier release still open, which may also ask for an export, or a token,
  with nothing personal in it. So the file for a repository is asked for with a new name, `for=commit`.
  A file, a place or a question of a PDF that such a page sends says nothing of being personal, though the page does, so it
  is taken: the release notes say to close open pages before the upgrade.
- **That a Hop's check quotes a Source of the owner's own is kept,** as a fact and not a mark, where nothing else says so, for
  the Public preview to name it as theirs.

## Considered

- **Leaving the marks, and ignoring them in a private journey.** It is less work, and keeps one part of a public journey
  hidden without a copy. It also keeps every rule above for public links, exports and agents.
- **Turning public links off in the upgrade,** for owners to turn on again. Every address already sent would stop working
  for good.
- **Asking the owner about each marked part.** That is the marks again, for as long as it takes to answer.
- **Letting an older token read public journeys only.** One that writes would fail in the middle of its work, and its agent
  would have to explain why.

To share less than the whole, make a copy without the rest, and share that.
