# 42. Repair unsupported Hops once

A Bridge can fit the map yet depend on a relationship the model invented. A completed
[Passage check](0041-admins-choose-who-can-check-bridge-hops.md) that finds no support
gives us a specific sentence to reconsider. A missing Wikipedia link, an unavailable
Source or an unreadable answer gives us no such signal.

Before saving, ask once per try for all the failing stretches together, with the same
bounded Passage excerpts that the check saw. Keep the endpoints fixed so neighbouring
sentences and their evidence still apply. Check the whole proposal against the reach
and the map, then collect evidence again only for the replacement Hops.

Accept the changes together only if every replacement has a supporting quote. Combining
partial successes could break the reach or introduce a duplicate Concept. Keep the
original proposal and its marks if repair fails. Validate against the live map at save.

The existing admin setting governs the entire process. The repair and recheck share the
try's time limit, Costs and Daily cap. No repair history or extra Passage text is saved.
