# 0041. Admins choose who can check Bridge Hops against Sources

Amended by [ADR 0045](0045-a-journey-is-private-or-public.md): nothing in a journey is personal any more, so what is said of
that below is how it was.

A Wikipedia link can have little to do with the label on a Hop (ADR 0040). To judge the relationship itself,
ask the model for one supporting quote from Passages about the Hop. The person running Lapillos needs to try
the additional expense and delay on their own Bridges before offering it to readers.

## Availability

Keep one typed setting in the application database. Its three choices are Disabled, Admins only and Everyone.
An empty database or an upgrade starts disabled. Only admins can read or change the setting. Keep the Person
who last saved it and when. Look up the requesting Person's role and take the setting at the start of each
request, including One more try. A restart, deployment or change of journey does not reset it. Restoring a
database restores that database's setting.

This controls who can initiate checks. Readers of a shared journey see the resulting evidence as they see the
journey's Sections. Changing availability leaves saved results alone. Wikipedia article links remain independent.
Source configuration and credentials stay outside these settings.

## Evidence and expense

- Check only plans that fit the map. Recheck the map at save time after the external requests.
- Read only enabled Sources of the journey that give Passages and that the requesting Person may use. Give each
  the next Concept's name and the whole Hop sentence. Use a single ten-second retrieval window and the Sources'
  own timeouts. Read up to three Sources at once for one Hop at a time. Account for a paid search before
  starting another. A slow Source can leave later Hops unchecked.
- Take at most two Passages per Source, each Source's first before any second, at most five per Hop. Divide
  24,000 characters of Passage text across the Bridge. One structured Model Call judges all Hops with Passages.
  Costs include paid searches. Check both spending limits with the current request's pending usage before another
  paid call. As with planning, the last call can cross a cap.
- Require a verbatim substring of the numbered Passage offered for that Hop as well as the word and length
  checks in CitationCheck.IsIn. A missing minus sign could reverse a measurement. Keep the quote, title, Source
  and whether it is personal. The model judges the relationship. The text match cannot prove it.
  An explicit answer of no support is distinct from missing data, an invalid quote or an unavailable check.
- Keep an assessment beside the Wikipedia result on each stone and the closing Hop on the Bridge. Omit personal
  results from public links, exports without personal text and Agents without that access. A negative assessment
  is personal when any Passage considered for it was personal. Data version 45 carries assessments in journey
  files. Runtime settings stay with the database.
- Agents need both permission to read personal text and permission to use the personal Source. No item key is
  saved, so a personal result from a mixed Source requires access to all its items.
- If an Agent renames an endpoint, discard the Wikipedia and Passage results for just the Hops touching it.
  If either endpoint changed names during planning, refuse to save the stale Bridge.
