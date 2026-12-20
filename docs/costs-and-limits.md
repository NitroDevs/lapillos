# Costs and limits

Each explored Concept makes two paid API calls to the AI provider.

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

## Long Chat replies

A reply in a Chat can be the dearest call the app makes. It is given the Concept, what is near it, the Chat so far, up to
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
an OpenAI project with a monthly budget, and test that it stops requests with a tiny amount first. The app's limit
counts requests, not money, and cannot stop a key used somewhere else.

When a provider stops because the account is out of credit, the app says so and offers the others: see
[When a provider runs out of credit](ai-providers.md#when-a-provider-runs-out-of-credit).

## Knowing what it costs

![What the AI has cost, for the Coffee journey: about 10 cents so far, its dearest topics, by model, and what you asked for this month](screenshots/costs.png)

**Costs**, in the Menu on every page, shows what the AI has cost: on a map, that journey so far, its dearest topics and
each model's share; and on every page, all journeys this month and in all, model by model.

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

Each call is also recorded with the Person who asked for it, so each Person can see what their own requests have cost,
and an admin can see each Person's share. A removed Person's calls stay theirs.

A model's thinking is counted as output, as providers charge for it. A call stopped part way, by the reader leaving or
the connection dropping, may not be counted, though the provider may still charge for it. The paid check of a provider
out of credit, "Check again", is counted for the app and the admin who asked, but no journey.

| Request | What it returns |
| --- | --- |
| `GET /api/journeys/{id}/costs` | The journey's `total`, each Concept's in `concepts` (for every request made at it), each model's in `models` and each kind of request's in `kinds` |
| `GET /api/me/costs` | What the signed-in Person's own requests have cost, `total` and `thisMonth`, in every journey |
| `GET /api/me/overview` | The same `total` and `thisMonth`, with each of the past 12 months, by kind, by model, and by journey, as in [A Person's overview](using-the-app.md#a-persons-overview) |
| `GET /api/admin/costs` | Admins only. The whole app's `total` and `thisMonth` (since the 1st, in UTC), each model's in `models`, and each Person's share in `people`, deleted journeys and checks included. It was `GET /api/costs` |

Each cost has `cost` in US dollars, `inputTokens`, `outputTokens`, `calls` and `unpriced`, the calls whose model had
no price. Deleting a journey keeps what it cost in the app's totals. Each of `people` is `{ id, name, removed, total,
thisMonth }`, for each Person who has asked for anything, removed People included, the dearest this month first.
`GET /api/admin/people` gives each Person's `costThisMonth` too.

Each of `kinds` is `{ kind, cost }`, the dearest first. `kind` is what was asked for: `explore`, `tellMeMore`,
`moreTopics`, `question`, `ownTopic`, `highlight`, `refresh`, `picture` (naming the Start from a picture), `chat` (a
Chat's reply), `chatTopic` (naming a topic, or a new journey's Start, from words in a Chat's reply) or `bridge` (planning
a Bridge to a Loose topic, counted at the stone it starts from, or at the Start when it found none). It is empty for
calls recorded without one. Calls made before 15 December 2026 to name a topic from a Chat are counted as `chat`.

In the web app, the journey's Costs can show `kinds` beside its dearest topics and its models, one line for each,
in words: Explore, Tell me more, More topics, Questions, Topics of their own, Highlights, Writing afresh, Pictures,
Chat replies, Topics named from a Chat and Bridges.
