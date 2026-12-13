# Costs and limits

Each explored Concept makes two paid API calls to the AI provider.

## The writing limit

The server limits how much it asks the model to write, for the whole app, whoever asks: at most 4 requests at once and
60 in any hour. These are the requests to explore a Concept, tell more about it, suggest more Related Topics, answer a
question about it, make part of an answer a topic of its own, or make highlighted words a topic, and each costs
money. Asking again for an answer's topic, once it has one, is not counted, and neither is highlighting words that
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
