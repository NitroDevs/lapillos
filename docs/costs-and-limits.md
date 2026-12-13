# Costs and limits

Each explored Concept makes two paid API calls to the AI provider.

## The writing limit

The server limits how much it asks the model to write, for the whole app, whoever asks: at most 4 requests at once and
60 in any hour. These are the requests to explore a Concept, tell more about it, suggest more Related Topics, answer a
question about it, make part of an answer a topic of its own, or make highlighted words a topic, and each costs
money. Writing a Concept afresh counts once for each Section it has, since each is a request to the model, and takes
one of the places at once for all of them. A Concept with more Sections than the hour allows can't be written afresh. Asking again for an answer's topic, once it has one, is not counted, and neither is highlighting words that
were highlighted in that Concept before, since the model isn't asked. Checking a provider out of credit again counts,
as it asks for a few words.

Over the limit, the request is refused before anything is written, and the app says to try again in a few minutes.
Starting, reading, searching, exporting, importing and deleting journeys are not limited, and importing never asks the
model.

Change the limits in `WritingLimit` in `src/Lapillos/appsettings.json`, or with `--WritingLimit:PerHour` and
`--WritingLimit:AtOnce`.

## A spend limit at the provider

**Before the first deploy, also set a spend limit with the provider.** Give Lapillos its own project and key, such as
an OpenAI project with a monthly budget, and test that it stops requests with a tiny amount first. The app's limit
counts requests, not money, and cannot stop a key used somewhere else.

When a provider stops because the account is out of credit, the app says so and offers the others: see
[When a provider runs out of credit](ai-providers.md#when-a-provider-runs-out-of-credit).

## Knowing what it costs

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
call; without it, that input is counted at the full price, so the estimate errs high. To set the price of whatever
model one provider writes with, such as in an environment variable, use `{Provider}:Prices`, such as
`Gemini__Prices__Input` and `Gemini__Prices__Output`; it comes before `Prices`. The defaults are the list prices in
[the model providers report](research/model-providers.md); check them against the provider's pricing page before
relying on them. A model with no price set is still counted, as `unpriced`, with a cost of nothing.

A model's thinking is counted as output, as providers charge for it. A call stopped part way, by the reader leaving or
the connection dropping, may not be counted, though the provider may still charge for it. The paid check of a provider
out of credit, "Check again", is counted for the app but no journey.

| Request | What it returns |
| --- | --- |
| `GET /api/journeys/{id}/costs` | The journey's `total`, each Concept's in `concepts` (for every request made at it) and each model's in `models` |
| `GET /api/costs` | The whole app's `total` and `thisMonth` (since the 1st, in UTC), and each model's in `models`, deleted journeys and checks included |

Each cost has `cost` in US dollars, `inputTokens`, `outputTokens`, `calls` and `unpriced`, the calls whose model had
no price. Deleting a journey keeps what it cost in the app's totals.
