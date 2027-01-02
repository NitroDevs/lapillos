# Costs and limits

Each explored Concept makes two paid API calls to the AI provider, and a third when [citations are
checked](#checking-citations).

## The writing limit

The server limits how much it asks the model to write, in two ways. Each Person signed in may have at most 3 requests
at once and 120 in any hour, which is a few journeys. Beneath that, the whole app, everyone together, may have at most
6 at once and 300 in any hour. A request is checked against the Person's limit first, then the app's, and counts
against both only when both let it through. A request counts against the Person who asks, whoever owns the journey.
With no sign-in, where everyone is the one owner, only the app's limit applies. These are the requests to explore a Concept, tell more about it, suggest more Related Topics, answer a
question about it, make part of an answer a topic of its own, or make highlighted words a topic, and each costs
money. Writing a Concept afresh counts once for each Section it has, since each is a request to the model, and takes
one of the places at once for all of them. A Concept with more Sections than the hour allows can't be written afresh. Asking again for an answer's topic, once it has one, is not counted, and neither is highlighting words that
were highlighted in that Concept before, since the model isn't asked. Checking a provider out of credit again counts,
as it asks for a few words.

Over a limit, the request is refused before anything is written, with 429 and `code` saying which limit was reached,
`personLimit` or `appLimit`, and `Retry-After` when the hour's allowance is spent, and the app says to try again in a
few minutes.
Starting, reading, searching, exporting, importing and deleting journeys are not limited, and importing never asks the
model.

Change the limits in `WritingLimit` in `src/Lapillos/appsettings.json`, or with `--WritingLimit:PerHour`,
`--WritingLimit:AtOnce`, `--WritingLimit:PerPerson:PerHour` and `--WritingLimit:PerPerson:AtOnce`. Each must be at
least 1, or the server won't start.

## A daily cap

Set an amount in US dollars, and writing stops for the day once what the day has cost reaches it. There are two, and
neither is set unless you set it:

| Setting | What it caps |
| --- | --- |
| `WritingLimit:DollarsPerDay` | What everyone together may spend in a day |
| `WritingLimit:PerPerson:DollarsPerDay` | What each Person may spend in a day, admins included |
| `WritingLimit:TimeZone` | Whose midnight the day starts at, by its IANA name, such as `America/New_York`. UTC if left out |

In environment variables they are `WritingLimit__DollarsPerDay=5` and `WritingLimit__PerPerson__DollarsPerDay=1`. Each
must be above 0, or the server won't start; leave one out, or empty, for no cap. Changing one takes a restart, and what
the day has cost so far still counts.

The day's cost is what [Costs](#knowing-what-it-costs) has recorded since midnight, and writing starts again at the next
midnight. That is midnight UTC, or in the time zone set as `WritingLimit__TimeZone=America/New_York`, the same for
everyone. It follows the zone's clock changes, so a day then has 23 or 25 hours. A name the server doesn't know stops it
starting. Setting it changes which day `today` in Costs is too, with or without a cap, but months stay in UTC, as
providers bill. Checks of a provider out of credit count towards the day's cost too.

Once a cap is reached, every request that would ask the AI is refused before anything is written, with 429, `code`
`personDailyCap` (the Person's own, checked first) or `appDailyCap` (everyone's), a `message` that says so, and
`Retry-After` in seconds until that midnight. A request refused this way doesn't count against the writing limit.
Everything else goes on: reading, searching, starting a journey by name, adding a page, importing and exporting, and
agents building journeys over MCP, which don't use the app's AI. The refusal goes by what is asked for, as the writing
limit does: exploring a topic that turns out to be on the map already waits for the next day too.

What is being written when a cap is reached is finished and saved, so a day can end over its cap by what the requests in
progress cost. That is usually a few. Writing that goes on after its request was answered, such as a new journey's Start,
or after the reader left, no longer holds a place among those at once, so what bounds a burst is the hour's allowance.
Write the bridge stops before its next stone, with an `error` event that has the same `code`, and `resetsAt` for when
writing starts again. The stones already written stay.

Costs are estimates by the prices set, so keep a spend limit at the provider too. A model with no price would never
reach a cap, so with a cap set the server won't start until every model it may ask has one: each provider with a key,
and the model [trusted websites](sources.md#trusted-websites) are searched with. For a free tier, set its prices to 0.
Price a model by its name, in `Prices`, where you can: `{Provider}:Prices` prices every model of that provider alike, so
a cheaper model's price there would count the dearer ones for too little.
[ADR 0028](adr/0028-a-daily-cap-on-what-writing-costs.md) gives the reasons.

## Checking citations

With `Citations:Check` set to `true`, each Section that cites anything is followed by one more call, which [checks its
citations](using-the-app.md#checking-citations). It is off unless you set it. In an environment variable it is
`Citations__Check=true`.

Measured with `gpt-6.2-sol` and Wikipedia in December 2026, it added 1.1 cents to exploring a Concept, which cost 1.3
without it, and 0.5 cents to Tell me more: about 2,100 tokens in, with the rules, the text and the cited passages, and 700
out, with the quotes. Passages at their longest, about 24,000 characters, would make it about 3 cents, by estimate.
[ADR 0030](adr/0030-check-citations-after-the-text-is-saved.md#tried-with-a-real-model) has what it found.

The call is counted in Costs with the kind of writing it checks, such as `explore`, and against a [daily cap](#a-daily-cap):
once a cap is reached, nothing more is checked, and what was written keeps its citations. It takes nothing from the writing
limit, and at most three checks run at once.

## Long Chat replies

A reply in a Chat can be the most expensive call the app makes. It is given the Concept, what is near it, the Chat so far, up to
about 24,000 characters, and, when the Chat draws on Sources, up to about 24,000 characters of passages shared between
the journey's Sources. Most of that is sent again with the next message, so the providers that can keep it are told
which part to keep:

- **Anthropic** keeps what is marked for about five minutes: the Concept and what is near it, and the Chat so far up to
  the last message sent before. Kept input costs a tenth of the usual price or less; keeping it costs a quarter more the
  first time.
- **OpenAI** keeps the start of a request by itself, and each Chat's replies carry a key of their own, so that they are
  sent to the same place and more of it is kept.
- **Gemini** keeps the start of a request by itself, on the models that can, with nothing to set.

The Chat so far loses its oldest messages a quarter of its room at a time, not one by one, so that what is sent again
starts the same way from message to message and can be kept. The passages are read afresh for every message and are
never kept. [ADR 0015](adr/0015-keeping-what-a-chat-sends-again.md) explains why.

To send less with each reply, such as for a provider whose limit on tokens a minute is low, lower either for every
provider, `Chat:History` and `Chat:Passages`, or for one, such as `Anthropic:Chat:Passages`, which comes first. Each is
a number of characters from 2,000 to 24,000, and the server won't start with any other. Less history means the model
remembers less of a long Chat, and fewer passages that it has less to cite.

## A spend limit at the provider

**Before the first deploy, also set a spend limit with the provider.** Give Lapillos its own project and key, such as
an OpenAI project with a monthly budget, and test that it stops requests with a tiny amount first. The app's
limits count requests and estimated costs, and cannot stop a key used somewhere else.

When a provider stops because the account is out of credit, the app says so and offers the others: see
[When a provider runs out of credit](ai-providers.md#when-a-provider-runs-out-of-credit).

## Knowing what it costs

![What the AI has cost, for the Coffee journey: about 12 cents so far, its most expensive topics, by kind of request, and by model](screenshots/costs.webp)

**Costs**, in the Menu on every page (`/costs`), shows what the AI has cost: what you asked for, and for an admin every
journey, today, this month and in all, model by model. On a map, **Costs of this journey** in the Journey menu shows its
owner what it has cost so far, its most expensive topics and each model's share. With a
[daily cap](#a-daily-cap), today shows against it, such as "$0.4200 of $1.00". Once a cap is reached, Costs and every open
topic say whose it is and when writing starts again, by the reader's own clock.

Every call to the AI is recorded with its provider, model, tokens in and out, and what it cost by the price set for
the model at the time. The cost is an estimate: the provider's own bill is what counts. Prices are in US dollars for a
million tokens, in `Prices` in `src/Lapillos/appsettings.json`, by the model's name as the provider names it:

```json
"Prices": {
  "gemini-3.8-flash": { "Input": 0.75, "Output": 3.75, "Changes": { "2027-01-01": { "Input": 1.50, "Output": 7.50 } } }
}
```

`Changes` gives a price from a day on, in UTC. `CachedInput` gives the price of input the provider kept from an earlier
call; without it, that input is counted at the full price, so the estimate errs high. Anthropic's input written to be
kept is counted at the usual input price, though Anthropic charges a quarter more for it, so a Chat's first reply with
Anthropic is estimated a little low. To set the price of whatever
model one provider writes with, such as in an environment variable, use `{Provider}:Prices`, such as
`Gemini__Prices__Input` and `Gemini__Prices__Output`; it comes before `Prices`. The defaults are the providers' list
prices on 12 December 2026; check them against the provider's pricing page before relying on them. A model with no
price set is still counted, as `unpriced`, with a cost of nothing.

[Trusted websites](sources.md#trusted-websites) are found with OpenAI's or Anthropic's web search, which charges a fee
for each search beside the tokens. `WebSearchPrices` gives each provider's fee, in US dollars for a thousand searches:

```json
"WebSearchPrices": { "OpenAI": 10, "Anthropic": 10 }
```

The defaults are the list prices on 27 December 2026. The fee is part of what the search's call cost, in Costs and towards
a daily cap, and isn't shown apart. Anthropic says how many searches it charged for. OpenAI doesn't, so each search in its
answer is counted, one that failed included, and the estimate may err high. With no fee set, or set to 0, only the tokens
are counted, and with no price for the model, the fee isn't counted either. In an environment variable it is
`WebSearchPrices__OpenAI`.

Each call is also recorded with the Person who asked for it, so each Person can see what their own requests have cost,
and an admin can see each Person's share. A removed Person's calls stay theirs.

A model's thinking is counted as output, as providers charge for it. A call stopped part way, by the reader leaving or
the connection dropping, may not be counted, though the provider may still charge for it. The paid check of a provider
out of credit, "Check again", is counted for the app and the admin who asked, but no journey.

| Request | What it returns |
| --- | --- |
| `GET /api/journeys/{id}/costs` | The journey's `total`, each Concept's in `concepts` (for every request made at it), each model's in `models` and each kind of request's in `kinds` |
| `GET /api/me/costs` | What the signed-in Person's own requests have cost, `total`, `thisMonth` and `today`, in every journey, the `timeZone` that `today` is in, and their `dailyCap` |
| `GET /api/me/overview` | The same `total` and `thisMonth`, with each of the past 12 months, by kind, by model, and by journey, as in [A Person's overview](using-the-app.md#a-persons-overview) |
| `GET /api/admin/costs` | Admins only. The whole app's `total`, `thisMonth` (since the 1st, in UTC) and `today` (since midnight in `timeZone`), the `timeZone`, the `dailyCap`, each model's in `models`, and each Person's share in `people`, deleted journeys and checks included. It was `GET /api/costs` |

Each cost has `cost` in US dollars, `inputTokens`, `outputTokens`, `calls` and `unpriced`, the calls whose model had
no price. Deleting a journey keeps what it cost in the app's totals. Each of `people` is `{ id, name, removed, total,
thisMonth, today }`, for each Person who has asked for anything, removed People included, the most expensive this month first.
`GET /api/admin/people` gives each Person's `costThisMonth` too.

`timeZone` is the IANA name of the time zone whose midnight `today` started at: `UTC`, unless
[`WritingLimit:TimeZone`](#a-daily-cap) names another.

`dailyCap` is null when the server has no [daily cap](#a-daily-cap). In `GET /api/me/costs` it is
`{ amount, reached, resetsAt }`: `amount` is the Person's own cap, or null when only the whole app has one, and
`reached` is the `code` their next request that writes would be refused with, or null while they may write. In
`GET /api/admin/costs` it is `{ amount, perPerson, reached, resetsAt }`: the app's cap and each Person's, either of them
null when not set, with `reached` true once the app's is. `resetsAt` is the next midnight in
`timeZone`, as a moment in UTC.

Each of `kinds` is `{ kind, cost }`, the most expensive first. `kind` is what was asked for: `explore`, `tellMeMore`,
`moreTopics`, `question`, `ownTopic`, `highlight`, `refresh`, `picture` (naming the Start from a picture), `chat` (a
Chat's reply), `chatTopic` (naming a topic, or a new journey's Start, from words in a Chat's reply), `bridge` (planning
a Bridge to a Loose topic, counted at the stone it starts from, or at the Start when it found none), `tieTogether` (a
Section on the links that merging two Concepts brought), `relationships` (a look across a planned journey for Cross-links)
or `dates` (finding a planned journey's Events and Eras). The last two are counted at no Concept. It is empty for calls recorded without one. Calls made before 15 December 2026 to name a topic from a Chat are counted as `chat`.

In the web app, the journey's Costs can show `kinds` beside its most expensive topics and its models, one line for each,
in words: Explore, Tell me more, More topics, Questions, Topics of their own, Highlights, Writing afresh, Pictures,
Chat replies, Topics named from a Chat, Bridges and Tying merged topics together.
