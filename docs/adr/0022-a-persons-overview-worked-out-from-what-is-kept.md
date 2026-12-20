# A Person's overview, worked out from what is kept

Accepted, 16 December 2026, with the eight choices at the end as suggested. The server side is built, as
[A Person's overview](../using-the-app.md#a-persons-overview) describes; the web page is still to come.

The [journey overview](../using-the-app.md#a-journey-overview) answers questions about one journey. Nothing answers
them across a Person's journeys: "Which journey is my most expensive?", "When did I start journeys this past year?",
"What do I explore most?" The Costs page gives a Person's own total and this month's, and nothing by journey or by
time. Lapillos is now deployed with invited People, so each of them has a Library worth looking back on.

Everything these questions need is already kept: journeys with their `StartedAt`, `Subject`, `Sources`, `Began` and
`ArchivedAt`; Concepts with `ExploredAt`; each Person's Visits; and every Model Call with its `PersonId`, `JourneyId`,
`Kind`, model and cost, kept when a journey is deleted. `ModelCalls` already has indexes on `(PersonId, At)` and
`JourneyId`.

- **One page per Person, worked out on request, with no table change and no call to the AI.** It needs no new
  version, no step up under [ADR 0021](0021-a-step-up-for-every-version-from-28.md), and no change to journey files.
  Nothing is stored or cached: a Person has tens or a few hundred journeys, and a handful of grouped queries cover
  them.
- **`GET /api/me/overview?timeZone=America/New_York`**, beside `GET /api/me/costs`, answering for the signed-in Person
  only. Days and months are counted in `timeZone`, as the journey overview does, or UTC. A bad name is 400
  `timeZoneInvalid`. With no sign-in, the one owner gets it.
- **The server sends a row per journey and a few series; the web app ranks, groups and draws.** The server holds the
  rules on who may see what, so it does the counting. Which journey is dearest, how many began each month, or which
  Subject has the most are sorts and groupings of rows the web app already has, so new questions don't need new
  endpoints.
- **Called a Person's overview in code, not an account's.** CONTEXT.md avoids "account" and "user". The class is
  `PersonOverview`, the route is under `/api/me`, and the page is called "Overview" in the Library and the Menu.

## What it holds

```jsonc
{
  "timeZone": "America/New_York",
  "journeys": [                       // the Person's own, archived included, newest first
    {
      "id": "…", "name": "Coffee", "subject": "everydayLife",
      "startedAt": "2026-03-04T…", "began": "home",      // home, chat, topic, agent or import
      "archivedAt": null, "sharing": "private",
      "explored": 23, "onMap": 61,
      "lastReadAt": "2026-12-10T…",                       // the Person's own Visits
      "cost": { "cost": 0.42, "inputTokens": …, "outputTokens": …, "calls": 51, "unpriced": 0 },  // everyone's requests in it
      "yourCost": { … }                                   // the Person's own requests in it
    }
  ],
  "shared": [                         // others' journeys the Person asked for anything in, or read
    { "id": "…", "name": "Basalt", "owner": "Ana", "lastReadAt": "…", "yourCost": { … } }
  ],
  "spending": {                       // the Person's own requests, everywhere
    "total": { … }, "thisMonth": { … },
    "months": [ { "month": "2026-01", "cost": { … } } ],   // the past 12 months, oldest first, empty ones included
    "kinds": [ { "kind": "explore", "cost": { … } } ],     // as on the Costs page
    "models": [ { "provider": "Gemini", "model": "…", "cost": { … } } ],
    "deletedJourneys": { … },          // calls whose journey has since been deleted
    "noJourney": { … }                 // checks of a provider out of credit, and the like
  },
  "readDays": [ { "day": "2026-12-10", "visits": 14 } ],   // the past 365 days, across every journey they read
  "totals": { "journeys": 34, "archived": 3, "explored": 512, "sharedWithYou": 5, "daysReadOn": 88 }
}
```

The web app then draws, in SVG with no chart library, as the journey overview does:

- **When journeys began**: a bar for each month of the past year, from `journeys[].startedAt`, imports marked apart.
- **Where the money went**: the dearest journeys, the top five with the rest as one line; the past 12 months of
  spending; and by kind and by model, as the Costs page shows them.
- **When you read**: a year's strip of days from `readDays`, as the journey overview's strip, for every journey.
- **What you explore**: journeys and explored topics by Subject; the Sources the journeys use; how journeys began.
- **A few facts**, only those that say something: the biggest journey, the one read most lately, the one not opened
  longest, the busiest month.

## Who sees what

- **Only the Person's own.** Nobody else's overview, and no admin view of another Person's, as the journey
  overview's Visits and Highlights are the reader's own.
- **A journey's whole cost is its owner's to see**, as on the journey's Costs today: `journeys[].cost` counts every
  Person's requests in it, editors' included, and `yourCost` the owner's own.
- **On others' journeys, only what the Person did.** `shared[]` gives the Person's own Visits and costs there, never
  the journey's total or what others asked. It lists a journey only while the Person may still read it; their costs on
  one they no longer may, or one deleted, count in `spending` and `deletedJourneys` without its name.
- **Calls stay where the Costs page puts them.** A request counts for the Person who asked, whoever owns the journey.
  `spending.total` equals `GET /api/me/costs`'s `total`, and a test checks it.
- **Deleted journeys show only as money.** Their rows are gone, so their start and Subject are too; what they cost
  stays, as `deletedJourneys`.

## Considered

- **Working it out in the web app from the endpoints it has.** The Library pages 60 at a time and has no costs per
  journey; the per-journey cost endpoint is one call each. Dozens of calls, and the rules on whose costs show would
  live in two places.
- **Answers the server ranks itself** (`dearestJourney`, `journeysByMonth`): smaller, but every new question would need
  a server change. Rows are small enough to send whole.
- **Storing totals per journey**, kept up as calls are recorded: a table change, a step up, and two records of cost
  that could disagree, for queries that take milliseconds.
- **An app-wide overview for admins** in the same page: the admin Costs page already gives each Person's share, and an
  overview of other People's reading would show what they read, which nothing else does. Left for later, as choice 3 settles.

## Consequences

- No version change: the feature can merge in any order with the upgrade and bridge branches.
- The page is only as right as the record of costs: calls stopped part way may be missing, and prices are estimates,
  as the Costs page already says.
- The web side is the page, its pictures, and opening it from the Library and the Menu.

## Choices settled

1. **What to call it.** "Overview" in the Library's header and the Menu, `PersonOverview` in code. Not
   "Account", which CONTEXT.md avoids.
2. **Shared journeys.** The Person's own journeys are the overview; others' appear only in a short "Shared
   with you" part, with the Person's own reading and costs there.
3. **An admin's app-wide view.** Not now. The admin Costs page covers money; reading across People is
   theirs.
4. **Time range.** Totals for all time, pictures for the past 12 months, with no picker in the first
   version. A year picker can come later, as `?year=2026`.
5. **Which cost "most expensive" ranks by.** The journey's whole cost, everyone's requests, since the owner
   pays for the journey as a whole; `yourCost` beside it when editors have asked too.
6. **Archived journeys.** Counted, and marked in the list, since they keep everything.
7. **Server or web app.** The server sends rows and series, the web app ranks and draws, as above.
8. **Through MCP too.** Later, as a read-only `get_overview` tool, once the page has settled what it says.
