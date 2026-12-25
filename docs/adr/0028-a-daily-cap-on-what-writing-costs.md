# A daily cap on what writing costs

Accepted, 25 December 2026. Built, as [A daily cap](../costs-and-limits.md#a-daily-cap) describes.

The writing limit counts requests, and a request may cost a fraction of a cent or tens of cents, so 300 an hour says
little about money. Every Model Call has been recorded with its Cost and its Person since data version 13, which is
enough to stop writing once a day's Costs pass an amount.

- **Two amounts, in the settings beside the writing limit**: `WritingLimit:DollarsPerDay` for the whole app and
  `WritingLimit:PerPerson:DollarsPerDay` for each Person. Either may be set alone. They need no table, so no new data
  version, and they are changed as the other limits are, by whoever runs the server.
- **Neither is set by default.** A deploy that takes this version writes as it did before. An amount that suits one
  server's bill would stop another's writing without warning.
- **A day is a UTC day, unless the server is given a time zone**, as `WritingLimit:TimeZone` (added the same day). For
  someone far from UTC, midnight UTC is the middle of an evening's reading. `today` in Costs is the same day, so that it
  is always what the cap counts. `thisMonth` stays a UTC month, as providers bill.
- **Checked before a request writes, never during.** What is being written when a cap is reached is finished and saved,
  since stopping it would lose text already paid for. Write the bridge is the exception: each stone is an exploration of
  its own, so it stops between stones, and the stones written stay. Writing a Concept afresh is kept only whole, so it
  finishes. The day can therefore end over the cap by what was in progress: usually a few requests, and at worst as many
  as the writing limit lets start in an hour, since writing in the background gives up its place among those at once.
- **Added up from the recorded Model Calls each time**, not kept in memory, so a restart forgets nothing, and there is
  no second count to disagree with Costs. Both sums use indexes that are there already.
- **A cap needs prices.** A call to a model with no price costs nothing on record, so the cap would never be reached.
  With a cap set, the server won't start while a provider that can be switched to, or the model trusted websites are
  searched with, has no price. A price of 0 is a price, for a free tier.
- **Admins have the same cap as anyone, and with no sign-in the one owner has it too.** The writing limit leaves the
  owner's own limit out there, as its default would halve theirs; an amount is only ever set on purpose.

## Considered

- **An admin setting it in the app.** Handier on the day a cap is reached, but it needs a table and a new data version,
  and would be the only limit kept there. It can come later, over the settings.
- **Reserving an estimate for each request in progress**, so that several at once can't pass the cap together. Costs
  aren't known until a call ends, so the estimates would refuse requests that fit. The overrun is usually a few
  requests' worth.
- **Stopping a call part way.** The provider charges for what it wrote, and the app may not hear how much.
- **A day in each Person's own time zone.** The app's cap needs one day for everyone, and Costs would then be added up
  over many kinds of day. The app shows when writing starts again by the reader's own clock.

## Consequences

- The amounts are estimates, as Costs are: a call stopped part way may not be counted, nor a provider's own fee for a
  web search. A spend limit at the provider is still the only hard stop.
- Agents over MCP write without asking the app's model, so a cap doesn't stop them.
