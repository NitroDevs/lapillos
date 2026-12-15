# Locking a journey for editing

Accepted, 14 December 2026.

A journey shared to edit was "last write wins" ([ADR 0008](0008-invite-only-sign-in-with-one-time-links.md)). Now
anyone who may edit it can lock it, and then only they may change it until it is unlocked. The others who may edit it
still read it, see who locked it, and pick up where they were.

- **Anyone who may edit may lock.** The owner, or any Person it is shared with to edit. A reader can't lock a journey
  shared to read, as they can't change it either. Locking a journey that is already locked by someone else is refused
  with who holds it. Locking it again yourself renews your lock.
- **A lock keeps out the owner too.** Locking says "I'm changing this now", and that holds for the owner as for anyone
  else. The owner keeps the last say instead: they can unlock anyone's lock, in one step, and then change it or lock it
  themselves. Whoever holds the lock unlocks it; nobody else can.
- **It stops changes to what the journey holds, and nothing else.** Exploring, asking, Tell me more, more topics, own
  topics, highlights, writing afresh, restoring a Version, deleting a Concept and setting the goal are refused with
  423 `locked`. Reading, Versions, the Replay, export, each Person's place and Visits, and the owner's own say over the
  journey (sharing, the public link, archiving, deleting it, its costs) go on as before.
- **It runs out by itself.** A lock holds 12 hours from when it was taken, and its holder's changes renew it once half
  of that has gone, as does locking it again. A lock nobody remembers then frees itself overnight, and one in use never
  runs out under its holder. Removing a Person lets go of their locks at once.
- **Writing under way finishes.** A lock refuses new requests. Writing that started before it, as always, finishes on
  the server ([ADR 0007](0007-writing-finishes-on-the-server.md)).
- **It belongs to the database, not the journey's file.** An export doesn't carry it, an imported journey starts
  unlocked, and the public link doesn't show it. The database gains who holds it, since when and until when (data
  version 22).

## Considered

- **The owner edits through any lock**: simpler to say, but then a lock doesn't mean "nobody else is changing this", and
  the owner can unlock in one step anyway.
- **Locks with no end**: a lock left on would keep everyone else out until the owner noticed.
- **Locking single Concepts or branches**: finer, but the ask was a journey, and a Concept being written is already
  refused to anyone else asking at it.
- **Editing together live**: far more work, for a few People who take turns.

## Consequences

- Each change to a journey reads three more columns, and a holder's change writes once every 6 hours at most.
- 12 hours is a constant, `JourneyLocks.Lasts`, not a setting, until someone needs another length.
