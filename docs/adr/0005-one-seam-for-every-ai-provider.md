# Write with every AI provider through Microsoft.Extensions.AI, behind the app's own seam

Accepted, 12 December 2026.

The app asks a model for two things only: streamed text, and JSON that matches a schema. `ILanguageModel` is that seam.
It is implemented once, as `ChatClientLanguageModel`, over Microsoft.Extensions.AI's `IChatClient`, and each provider
(OpenAI, Anthropic, Gemini) is a few lines that build its client from its own official SDK.

- `IChatClient` gives everything the app uses: streamed text without the model's thinking, a JSON schema the provider
  enforces, a reasoning effort, a length limit and one reason for stopping across providers. Where an adapter falls
  short, `RawRepresentationFactory` passes the provider's own options through.
- Every provider is the same type, so switching while the app runs is choosing another item from a list.
- Citations, the passage numbers and the reader's error messages are the app's own, so nothing depends on a provider's
  own features.

The reader chooses which provider writes, among those with a key that has passed a check. When one runs out of credit,
nothing switches by itself: the app says so and offers the others. A provider with a different price, quota or data
policy is the reader's choice, not the app's.

## Considered

- **Each provider's SDK behind its own `ILanguageModel`**: no adapter in between, but a class per provider, and switching
  means keeping several kinds of object. Still the way out for one provider whose adapter blocks something.
- **Semantic Kernel**: orchestration the app doesn't need.

## Consequences

- The adapters are young and have open issues. Tests point each provider's client at a local server that records the
  request, to check what is really sent, with no key and no cost.
- Keys are always passed in explicitly, so a provider's own environment variables never choose the account.
- Gemini goes through `generateContent`, which Google now calls legacy, because the .NET SDK has no client for its newer
  Interactions API. Moving would mean turning its storing of conversations off, as the app does with OpenAI.
