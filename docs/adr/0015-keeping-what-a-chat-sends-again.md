# Keeping what a Chat sends again

Accepted, 15 December 2026.

Each reply in a Chat about a Concept is given the Concept, what is near it on the map, the Chat so far (up to about
24,000 characters) and, when the Chat draws on Sources, up to about 24,000 characters of passages. Most of that is the
same as what the message before sent.

- **The input goes to the provider in parts.** `ILanguageModel` has a second `StreamTextAsync` that takes the input in
  parts, the last one new each time and the ones before likely sent again. Providers that keep nothing join the parts,
  so the model reads exactly what it read before. A Chat's parts are the Concept and what is near it, then one for each
  message of the Chat so far, then the passages and the new message.
- **Each provider keeps what it can, its own way.** For Anthropic the first part and the last one sent again are marked
  to be kept (`cache_control`), which keeps the Concept for every Chat about it and the whole Chat so far for the next
  message. OpenAI keeps the start of a request by itself; its requests carry a `prompt_cache_key` made from the Chat's
  instructions and its first part, so that one Chat's requests go where their start is kept. Gemini keeps the start of
  a request by itself, and nothing is set.
- **The Chat so far is cut in steps.** It loses its oldest messages a quarter of its room at a time, counted from the
  first message, rather than one at a time, since a start that moves with every message could never be kept.
- **The passages come last and are not kept.** They are read afresh for each message, with what the reader said as
  what to look for, so they differ every time.
- **The amounts can be lowered, not raised.** `Chat:History` and `Chat:Passages`, for every provider or for one, from
  2,000 to 24,000 characters, for a provider whose limit on tokens a minute is low.

Costs counts kept input at `CachedInput` where a price is set. Anthropic's adapter counts input written to be kept as
ordinary input, so the first reply in a Chat is estimated a little low; this is left as it is rather than reading the
provider's own usage apart from `Microsoft.Extensions.AI`.

Considered and left: Anthropic's explicit cache on the request's instructions (the Chat's rules are short, below the
least a model keeps), Gemini's cached contents API (it bills for storage by the hour, and a Chat is short), and keeping
passages between messages (what to look for changes with each message).
