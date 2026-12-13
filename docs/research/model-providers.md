# Swappable model providers

Research, 12 December 2026. No application code was written and no paid model calls were made. Code findings come
from `main` at commit `67f2475` and the unmerged `hosting` and `self-hosting` branches. SDK details come from the
linked docs and from the published NuGet packages, which I downloaded and read but did not compile against. Prices
were checked on 12 December 2026, in US dollars. Anything marked **Estimate** or **Judgement** is mine.

## Verdict

**Viable, and small.** The app already talks to OpenAI through one narrow seam, `ILanguageModel`, with two calls:
stream some text, and return JSON that matches a schema. Anthropic and Google both publish official, current .NET SDKs
that do both natively, and all three SDKs plug into Microsoft's common interface, `IChatClient`.

**Recommended design (updated 12 December 2026):** keep `ILanguageModel` as the app's own seam, and implement it once,
as `ChatClientLanguageModel`, over `Microsoft.Extensions.AI`'s `IChatClient`. Each provider is then a few lines that
build its client from its own SDK. Choose providers in settings (`appsettings.json` or environment variables), allow
several to be configured at once, and let the reader switch between them while the app runs. Keep the scripted model
for tests, and add contract tests that every provider must pass.

**Why Microsoft.Extensions.AI:** applying your rule, it gives us everything this app uses (streamed text, a JSON
schema the provider enforces, a reasoning setting, a length limit and a normalised "why it stopped"), and it makes
switching providers at runtime simple: they are all the same type. Nothing we use is blocked, and where an adapter
falls short, its escape hatch passes the provider's own options through. See
[the comparison](#provider-sdks-or-microsoftextensionsai). This can change later without touching the rest of the
app, because `ILanguageModel` stays.

| Part | Effort (judgement) |
| --- | --- |
| Shared class, settings, Gemini, contract tests | Small, 1 to 2 days |
| OpenAI moved onto the shared class | Small, half a day |
| Anthropic | Small, half a day |
| Switching provider while the app runs, among configured ones | Small to medium, 1 to 2 days |
| Out-of-quota dialog: server side (quota error, model list, re-test) | Small, about a day, after switching; the dialog itself is UI work for Claude Code |
| Recording tokens and estimated cost per provider | Small to medium, 1 to 2 days |
| Settings and README for local, home and Fly installs | Small, about half a day, after `hosting` and `self-hosting` merge |
| A key per person, entered in the app | Medium to large, needs sign-in first |

**Cost per explored Concept** stays in the same range: from about 0.06¢ (Claude Haiku 5.5) to about 2.5¢ (Claude Opus
5.5), against about 1.3¢ today. See [Cost](#cost-per-explored-concept).

## First slice

**Decided 12 December 2026: Gemini first.** Start a journey with Google's Gemini instead of OpenAI, by changing one
setting and adding a key.

1. Read the provider settings at startup (see [Configuration](#configuration-and-keys)): `LanguageModel` names the
   provider to use, and each provider whose key is set is available. Stop at startup with a clear message for an
   unknown name, or a chosen provider with no key or no `Model`.
2. Add `ChatClientLanguageModel : ILanguageModel` over `IChatClient`:
   - text from `GetStreamingResponseAsync`, passing on each update's `Text`, which holds only the answer, not the
     model's thinking;
   - JSON from `GetResponseAsync` with `ResponseFormat = ChatResponseFormat.ForJsonSchema(...)` built from our schema;
   - `Instructions`, `MaxOutputTokens` 8,000 and `Reasoning` effort low on every call;
   - a `FinishReason` of length or content filter turned into "stopped before the text was finished";
   - the reader's error messages, mapped from each SDK's exceptions in one place.
3. Build Gemini's client with `new Google.GenAI.Client(apiKey: ...).AsIChatClient(model)`, always passing the key
   from settings, so it never falls back to `GEMINI_API_KEY` or Google Cloud.
4. Make reading the JSON forgiving where providers differ: compare `subject` and the cross-link direction without
   regard to case, and turn unreadable JSON into a `LanguageModelException` with a message for the reader. This
   matters more with Gemini, which guarantees valid JSON but asks you to check the values.
5. Add the provider contract tests (see [Testing](#testing)), including a recorded request that shows Gemini really
   received our schema and a low thinking level. If it did not, set them through the adapter's escape hatch
   (`RawRepresentationFactory`), still inside the same class.
6. Document choosing a provider and where its key goes, in the README, with a short note on Gemini's free tier.

`OpenAiLanguageModel` stays as it is in this slice. OpenAI moves onto the shared class next, once a recorded request
shows it still sends a strict schema and asks OpenAI not to store the answer; Anthropic follows the same way.
Switching providers while the app runs comes after both.

**Test before going further:** run the 20-Concept test from [sources.md](sources.md) with Gemini, with Use Wikipedia
on and off. Continue if text starts as quickly as with OpenAI, the Related Topics read as well, and citations keep
their `[n]` form.

Two things to keep in mind with Gemini: `generateContent` is the API that Google now calls legacy (see
[Gemini's two APIs](#gemini-generatecontent-or-interactions)), and Gemini 3.8 Flash doubles in price on
1 January 2027.

## How the app uses OpenAI today

Everything provider-specific was in one file, `OpenAiLanguageModel.cs` (since replaced by [`OpenAiProvider.cs`](../../src/Lapillos/OpenAiProvider.cs) on the shared class).
The rest of the app sees [`ILanguageModel`](../../src/Lapillos/ILanguageModel.cs):

```csharp
public interface ILanguageModel
{
    string Name { get; }   // recorded with every Section it writes
    IAsyncEnumerable<string> StreamTextAsync(string instructions, string input, CancellationToken ct);
    Task<string> GetJsonAsync(string instructions, string input, string jsonSchema, CancellationToken ct);
}
```

- **Two calls per explored Concept.** `ConceptGenerator` streams the text with `StreamTextAsync`, then asks
  `GetJsonAsync` for the summary, Subject, Related Topics and Cross-links. "Tell me more" and Questions only stream
  text. Making part of a Section, or highlighted words, a Concept of its own only asks for JSON.
- **Single turn, no tools.** Each call is one instruction string plus one input string. There is no chat history, no
  function calling, no images. That keeps every provider's job small.
- **Streaming is plain text.** The model's text arrives as deltas. The JSON call is not streamed, so partial JSON
  never needs parsing. The one-JSON-event-per-line stream (`application/x-ndjson`) is between our server and the
  browser, built in `JourneyEndpoints`, and does not depend on the provider.
- **Structured output.** OpenAI's Responses API with a strict JSON schema
  (`CreateJsonSchemaFormat(..., strict: true)`). The schemas use only `type`, `properties`, `required`,
  `additionalProperties: false`, `items` and `enum`, which all three providers support.
- **Reasoning.** Effort `Low`, and `MaxOutputTokenCount` 8,000, which includes reasoning tokens. Nothing is stored at
  OpenAI (`StoredOutputEnabled = false`).
- **Citations are ours, not the provider's.** The prompt hands the model numbered Wikipedia passages and asks for
  `[n]` after sentences. `CitationFilter` keeps only numbers the server issued, as the text streams. No provider
  citation feature is used, so this works the same with any model that follows the instruction.
- **Errors.** SDK failures become a `LanguageModelException` whose message is written for the reader ("OpenAI
  rejected the API key..."). `JourneyWriter` shows that message, and a generic one for anything else.
- **Settings and secrets.** `LanguageModel` (`OpenAI` or `Scripted`), `OpenAI:Model` (now `gpt-6.2-sol`) in
  `appsettings.json`, and `OpenAI:ApiKey` from user secrets. On the unmerged branches: `OpenAI__ApiKey` in `.env`
  for Docker Compose (`self-hosting`) and in `fly secrets` (`hosting`).
- **The writing limit** on the `hosting` branch (4 at once, 60 an hour, app-wide) counts requests, not providers, so
  it needs no change for this work. Separately, `main` has since gained a sixth writing endpoint, `highlight`, which
  the limit will need to cover when `hosting` merges.

Two small things in `ConceptGenerator` would break quietly with another provider:

- `Enum.TryParse<Subject>(found.Subject, ...)` is case-sensitive, and the Cross-link direction checks
  `link.Subject == "other"`. Anthropic says its structured output
  [may change the capitalization of enum values](https://platform.claude.com/docs/en/build-with-claude/structured-outputs).
  An `"Other"` would silently reverse a Cross-link.
- JSON that fails to parse throws a `JsonException`, which the reader sees as "Something went wrong". Gemini promises
  [syntactically valid JSON matching the schema, but says to validate the values](https://ai.google.dev/gemini-api/docs/generate-content/structured-output).

## The SDKs

| | OpenAI (today) | Anthropic | Google Gemini |
| --- | --- | --- | --- |
| Package | `OpenAI` 2.15.0 | [`Anthropic` 13.20.0](https://www.nuget.org/packages/anthropic), 10 December 2026 | [`Google.GenAI` 2.5.0](https://www.nuget.org/packages/google.genai), 9 December 2026 |
| Official | Yes | [Yes, "the official Anthropic SDK for C#"](https://platform.claude.com/docs/en/cli-sdks-libraries/sdks/csharp) | Yes, published by Google ([docs](https://googleapis.github.io/dotnet-genai/index.html)) |
| Targets | | .NET Standard 2.0, .NET 8, .NET 9 | .NET Standard 2.0, .NET 8 |
| Streaming text | `CreateResponseStreamingAsync` | `Messages.CreateStreaming`, `IAsyncEnumerable` | `Models.GenerateContentStreamAsync`, `IAsyncEnumerable` |
| JSON schema | Strict JSON schema format | `OutputConfig.Format` of type `json_schema`, enforced while writing | `ResponseJsonSchema` with `ResponseMimeType = "application/json"` |
| Reasoning | `ReasoningEffortLevel.Low` | `OutputConfig.Effort` `low` | `ThinkingConfig.ThinkingLevel` `low` |
| Errors | `ClientResultException` with status | `AnthropicException` tree: `AnthropicUnauthorizedException`, `AnthropicNotFoundException`, `AnthropicRateLimitException`, `AnthropicOverloadedException`, `AnthropicEnforcedSpendLimitReachedException`, `AnthropicIOException` | `ApiException`, with `ClientError` and `ServerError` |
| Retries | Built in | [2 retries by default](https://platform.claude.com/docs/en/cli-sdks-libraries/sdks/csharp) on connection errors, 408, 409, 429 and 5xx | Not checked |
| `IChatClient` | Through `Microsoft.Extensions.AI.OpenAI` | Built in, `AsIChatClient(model)` | Built in, `AsIChatClient(model)` |

Both new SDKs already depend on `Microsoft.Extensions.AI.Abstractions`, so that package arrives either way.

### Anthropic

The [Messages API](https://platform.claude.com/docs/en/build-with-claude/streaming) streams content blocks. Text
arrives as `text_delta`. Thinking arrives as separate `thinking_delta` blocks, which we skip. A stop for length is
reported as `stop_reason: "max_tokens"`, which we turn into "stopped before the text was finished". Errors in the
middle of a stream reach our code as an exception from the SDK.

[Structured outputs](https://platform.claude.com/docs/en/build-with-claude/structured-outputs) work on all current
models without a beta header, through `output_config.format`. Things to know:

- `additionalProperties` must be `false`. Ours already is.
- The first request with a new schema is slower while it compiles. Compiled schemas are kept for 24 hours from last
  use, so the first Concept after a quiet day is a little slower. We have two schemas.
- Enum values may come back with different capitalization (see above).
- It cannot be combined with Anthropic's own citations feature. We don't use that feature.

**Effort and thinking.** Effort is set in `output_config.effort`
([steering and cost](https://platform.claude.com/docs/en/build-with-claude/thinking-steering-and-cost)). Opus 5.5
always thinks adaptively; Sonnet 5.5 and Haiku 5.5 can think. Thinking is billed as output and counts toward
`max_tokens`, as with OpenAI.

**Models** ([overview](https://platform.claude.com/docs/en/models/overview)): `claude-opus-5-5` (Anthropic's
recommended default), `claude-sonnet-5-5`, `claude-haiku-5-5`, and `claude-fable-5-2` for the hardest reasoning,
which this app does not need.

### Google Gemini

`Google.GenAI` reads `GEMINI_API_KEY` or takes `new Client(apiKey: ...)`. The same package also reaches Google
Cloud's enterprise platform when `GOOGLE_GENAI_USE_ENTERPRISE` is set, which we should never pick up by accident.

[Structured output](https://ai.google.dev/gemini-api/docs/generate-content/structured-output) supports a subset of
JSON Schema that covers ours: `object`, `array`, `string`, `properties`, `required`, `additionalProperties` and
`enum`. Output keeps the schema's key order. Google guarantees syntactically valid JSON, and recommends validating the
values.

**Thinking.** Gemini 3.8 Flash takes `thinking_level` `low`, `medium` (the default) or `high`. `minimal` returns an
error on that model ([what's new](https://ai.google.dev/gemini-api/docs/whats-new-gemini-3.8)). Thinking is billed as
output. Google also [warns against lowering the temperature](https://ai.google.dev/gemini-api/docs/gemini-3), which
we don't set.

**Models:** `gemini-3.8-flash` is the sensible default. `gemini-4-argon` is
[deprecated](https://aistudio.google.com/docs/pricing): from 15 December 2026 its requests go to `gemini-4-carbon` at
the same price.

#### Gemini: generateContent or Interactions

Google now labels `generateContent` as "Legacy". The
[Interactions API reached general availability](https://blog.google/innovation-and-ai/technology/developers-tools/interactions-api-general-availability)
on 22 June 2026 and is recommended for new projects, but Google says `generateContent` "remains fully supported" and
keeps getting new models, with no deprecation date
([migration guide](https://ai.google.dev/gemini-api/docs/migrate-to-interactions.md.txt)).

I found no Interactions client among the public types of `Google.GenAI` 2.5.0, so in .NET the choice is made for us:
use `generateContent` through `GenerateContentStreamAsync` and `GenerateContentAsync`. Our two single-turn calls need
nothing that only Interactions has. If we ever move, note that Interactions stores conversations by default
(`store=true`), so we would set `store=false`, as we do with OpenAI.

## Provider SDKs or Microsoft.Extensions.AI

[`IChatClient`](https://learn.microsoft.com/dotnet/ai/ichatclient) is Microsoft's common interface for chat models.
[`ChatOptions`](https://learn.microsoft.com/dotnet/api/microsoft.extensions.ai.chatoptions) has typed properties for
everything we set: `Instructions`, `MaxOutputTokens`, `ResponseFormat` (a JSON schema) and `Reasoning` (an effort).
`RawRepresentationFactory` passes a provider's own options object through, for anything the common properties don't
cover.

**What each adapter supports.** I checked the published packages, not just the docs:

| | OpenAI | Anthropic | Gemini |
| --- | --- | --- | --- |
| Where the adapter lives | [`Microsoft.Extensions.AI.OpenAI` 11.1.0](https://packages.nuget.org/packages/Microsoft.Extensions.AI.OpenAI), stable, from Microsoft | Inside `Anthropic` 13.20.0 | Inside `Google.GenAI` 2.5.0 |
| Responses API | Adapter [marked experimental](https://source.dot.net/Microsoft.Extensions.AI.OpenAI/OpenAIClientExtensions.cs.html), as the OpenAI types we use already are | | |
| JSON schema | Supported | Sent as `output_config.format`, [only when the schema has a `required` list](https://github.com/anthropics/anthropic-sdk-csharp/issues/302) (open bug). Ours always do | The adapter reads `ResponseFormat`; that it sends it as `ResponseJsonSchema` is not verified |
| Reasoning effort | Supported | The adapter reads `Reasoning` | The adapter reads `Reasoning`; [an open issue](https://github.com/googleapis/dotnet-genai/issues/580) is about the extreme values only |
| Why it stopped | Supported | Supported | Supported, but [unknown stop reasons are reported as a content filter](https://github.com/googleapis/dotnet-genai/issues/575) (open issue) |
| Token counts | Supported | Supported | [Output count leaves out thinking tokens](https://github.com/googleapis/dotnet-genai/issues/574) (open issue) |

"The adapter reads" means the package's `IChatClient` code uses that property; I could not run it to see the request,
so the recorded-request tests in the first slice confirm it.

**Deciding features.** What this app needs from a provider, and whether `IChatClient` gives it:

- **Streamed text without the thinking:** yes. Thinking arrives as separate reasoning content, and `Text` leaves it out.
- **A JSON schema the provider enforces:** yes for OpenAI and Anthropic. Gemini to be confirmed by test, with the
  escape hatch if needed.
- **Low reasoning effort:** yes, through `Reasoning`, with the escape hatch for provider-only levels.
- **A length limit, and knowing when it was hit:** yes, and simpler than today: one `FinishReason` for all providers.
- **The Wikipedia citation flow:** it needs nothing from the provider. Passages go in the prompt as text and
  `CitationFilter` reads the streamed text, so any adapter works.
- **Switching providers at runtime:** much simpler. Every provider is an `IChatClient`, so the app keeps a list of
  them, not a class per provider.
- **The reader's error messages:** not covered. Each SDK throws its own exceptions, so one small mapping per provider
  remains, in the shared class.

**What we would give up:** nothing we use today. Provider-only features we might want later (Anthropic's own
citations, Gemini's Interactions API) would need provider code, but the escape hatch or one provider-specific
`ILanguageModel` covers that without undoing the rest.

**Constraints, all small:** one more package for OpenAI (`Microsoft.Extensions.AI.OpenAI`); its Responses adapter is
experimental, so its warning is suppressed the way `OPENAI001` already is; and the open adapter bugs above, which the
contract and recorded-request tests guard against.

**Verdict:** use `Microsoft.Extensions.AI`. If an adapter blocks something we need and the escape hatch can't fix it,
write that one provider as its own `ILanguageModel` with its SDK. Nothing else in the app changes either way.

## Feature gaps that matter here

- **Structured output.** All three enforce or guarantee a schema-shaped answer. Anthropic and OpenAI enforce it while
  writing. Gemini guarantees valid JSON and asks you to check values. Our code already filters names and links it
  doesn't recognise, so the remaining work is the case-insensitivity and parse-error handling above.
- **Streaming partial JSON.** Not needed. We stream text only.
- **Citation numbers.** The `[n]` scheme is ours and provider-neutral. The risk is a model that writes citations in
  another form, such as `[1, 2]` (handled), `【1】` or `^1` (silently dropped). Dropped citations show as "nothing
  suitable" under the text, not as wrong text. A contract test checks the form.
- **Prompt caching.** Not worth it now. The fixed rules are a few hundred tokens and Wikipedia passages differ per
  Concept. Anthropic only caches prompts of
  [512 tokens or more](https://platform.claude.com/docs/en/build-with-claude/prompt-caching), and only where asked;
  Gemini charges for cache storage. Revisit if the instructions grow.
- **Rate limits.** Our writing limit (4 at once, 60 an hour) is the binding limit for one person. Provider 429s
  become "too many at once, or out of credit", mapped per provider. Anthropic also has an overloaded error and an
  enforced spend limit, which deserve their own messages. A new provider account may start with low limits; see
  [Not verified](#not-verified).

## Cost per explored Concept

**Estimate**, using the same assumptions as [sources.md](sources.md): about 1,350 tokens in and 1,000 out across both
calls, including some reasoning, and about 4,000 more tokens in with Wikipedia.

| Model | Price per million, in / out | Per Concept | With Wikipedia |
| --- | --- | --- | --- |
| OpenAI `gpt-6.2-sol` (today) | [$2 / $10](https://developers.openai.com/api/docs/pricing) | 1.3¢ | 2.1¢ |
| OpenAI `gpt-6.1-terra` | $1 / $5 | 0.6¢ | 1.0¢ |
| Claude Opus 5.5 | [$4 / $20](https://platform.claude.com/docs/en/about-claude/pricing) | 2.5¢ | 4.1¢ |
| Claude Sonnet 5.5 | $2 / $10 | 1.3¢ | 2.1¢ |
| Claude Haiku 5.5 | $0.10 / $0.50 | 0.06¢ | 0.1¢ |
| Gemini 3.8 Flash, to 31 December 2026 | [$0.75 / $3.75](https://aistudio.google.com/docs/pricing) | 0.5¢ | 0.8¢ |
| Gemini 3.8 Flash, from 1 January 2027 | $1.50 / $7.50 | 1.0¢ | 1.6¢ |
| Gemini 3.5 Flash-Lite | $0.30 / $2.50 | 0.3¢ | 0.4¢ |
| Gemini 4 Carbon (replaces Argon) | $4 / $20 | 2.5¢ | 4.1¢ |

Reasoning tokens are the soft spot in these numbers. Opus 5.5 always thinks, Gemini 3.8 Flash cannot go below `low`,
and each provider spends a different amount at "low". Anthropic's structured output also adds a short hidden system
prompt. Replace these with real usage after the 20-Concept test.

**Judgement:** Claude Sonnet 5.5 costs the same as today's model and is the fair comparison. Claude Haiku 5.5 and
Gemini Flash-Lite are cheap enough that a later split, a cheaper model for the Related Topics call only, would cut
costs by about half; not part of this work.

## Configuration and keys

**Decided 12 December 2026:** providers are chosen in configuration at least, and can be switched while the app runs,
because a person may have different quotas with different providers.

### Configuration

```json
"LanguageModel": "Gemini",
"OpenAI":    { "Model": "gpt-6.2-sol" },
"Anthropic": { "Model": "claude-sonnet-5-5" },
"Gemini":    { "Model": "gemini-3.8-flash" }
```

`LanguageModel` names the provider used when nothing else has been chosen. A provider is configured when its key is
set, and can be used once its key has been checked (see below). `Scripted` stays as it is today.

**Default models, decided 12 December 2026:** `gemini-3.8-flash` for Gemini and `claude-sonnet-5-5` for Anthropic.
OpenAI keeps `gpt-6.2-sol`. Each can be changed with its `Model` setting.

Keys follow the pattern the app already uses:

| Where | OpenAI (today) | Anthropic | Gemini |
| --- | --- | --- | --- |
| Local | user secrets `OpenAI:ApiKey` | `Anthropic:ApiKey` | `Gemini:ApiKey` |
| Home, Docker Compose (`.env`) | `OpenAI__ApiKey` | `Anthropic__ApiKey` | `Gemini__ApiKey` |
| Fly (`fly secrets set`) | `OpenAI__ApiKey` | `Anthropic__ApiKey` | `Gemini__ApiKey` |

Set `LanguageModel` the same way (`LanguageModel=Gemini` in `.env` or as a Fly secret or environment variable).

### Switching while the app runs

What it needs, in the order I'd build it:

1. **Several keys at once.** Already covered by the configuration above. The app builds one `IChatClient` per
   configured provider at startup and keeps them by name.
2. **Enabling only with a working key.** Decided 12 December 2026: a provider can be switched on only when its key is
   in settings or the environment, and only after a cheap test call shows the key works. A provider with no key is
   not offered at all. One with a key shows as "checking", then "ready" or "key not accepted", and only "ready" can
   be chosen. The check runs at startup, again when someone picks that provider, and before the app switches to it
   for any other reason. The result is kept for a few minutes, not saved. Each provider has a free way to do this:
   ask it for the configured model.

   | Provider | Test call | SDK method |
   | --- | --- | --- |
   | OpenAI | [`GET /v1/models/{model}`](https://developers.openai.com/api/reference/resources/models/methods/retrieve) | `OpenAIModelClient.GetModelAsync` |
   | Anthropic | [`GET /v1/models/{model_id}`](https://platform.claude.com/docs/en/api/models/retrieve) | `client.Models.Retrieve` |
   | Gemini | [`GET /v1beta/models/{model}`](https://ai.google.dev/api/models#v1beta.models.get) | `client.Models.GetAsync` |

   This checks the key and the model name together, writes nothing and, as far as I can tell, costs nothing. It does
   not show that the account has credit or quota left. A one-word generation would, but it costs a little each time
   and counts against quota, so I'd leave that out: an empty account shows up on the first real request, with the
   quota dialog below. The check uses the same client as real requests, so it can't pass with a different key.
   A failed check names the provider and "key not accepted" or "model not found", never the key.
3. **Choosing.** One app-wide choice, "Write with", among the available providers, changed from the Library and saved
   in the database, so it survives a restart. It starts as `LanguageModel`. This meets the quota case: when one
   account runs low, switch everything to another. **Judgement:** per journey or per request adds little for one
   person, and each Section already records the model that wrote it, so journeys can mix providers without harm.
   Add a per-journey choice later only if it is asked for.
4. **Running out of quota.** Decided 12 December 2026: no automatic fallback; the reader chooses. The server tells
   "out of credit or quota" (OpenAI's quota error, Anthropic's spend-limit error, Gemini's resource-exhausted error)
   apart from a passing rate limit, which keeps today's message. On quota, the web app opens a dialog the reader can
   dismiss:
   - **Another model is ready:** it names the provider that ran out and lists the other enabled models to switch to.
     Picking one switches the app-wide choice and sends the reader's request again.
   - **No other model is ready:** it says to change the API keys in settings or the environment and restart the app,
     or to add credit to the configured keys.
   - **Either way, a Retry button** tests the provider that ran out again. If it now works, the dialog closes, that
     provider is ready again, and the reader's request is sent again.

   The dialog is UI work, which Claude Code does locally. What the server has to give it:
   - **A distinct quota error.** A request that fails for quota ends with its own code and the provider's name, in the
     NDJSON stream for streamed calls and in the JSON body otherwise, so the web app can tell it from "too many at
     once" and other errors. The provider is then marked "out of quota" until a re-test passes.
   - **The list of models.** `GET /api/models` returns each configured provider's name, model and state ("ready",
     "checking", "key not accepted", "out of quota") and which one is in use. It never returns keys.
   - **Switching.** `PUT /api/models/current` with a provider name, refused unless that provider is ready.
   - **A re-test.** `POST /api/models/{provider}/test` runs the provider's test again and returns its new state.

   The re-test needs one more step than the key check at startup. Asking for the model shows that the key works, not
   that credit is back. So for a provider marked "out of quota", the re-test also makes a tiny generation (a few
   tokens in and out, a small fraction of a cent) and clears the mark only if that succeeds. It runs only when the
   reader presses Retry, at most once every few seconds per provider.

   Restarting with new keys needs nothing extra: the startup check runs again.
5. **The writing limit** stays app-wide and counts reader requests, not providers or retries. It protects the server
   and total spend, whichever provider answers. Sending a request again after a switch or Retry counts as a new
   request. Key tests and re-tests are not counted.
6. **Cost tracking** is new. `IChatClient` reports token counts for every provider. Record input and output tokens
   per Section, with the model, and estimate cost from a price table in settings. The provider's console stays the
   source of truth for billing. Gemini's count currently leaves out thinking tokens, so its estimate will run low
   until that is fixed.
   *Built (cost-tracking):* recorded per call to the AI rather than per Section, since one request can make several
   calls and write several Sections, and totalled per Concept, per journey and for the app. Gemini's thinking tokens
   are added to its output, so its estimate no longer runs low. See the README's "Knowing what it costs".

**First slice vs later:** the first slice reads the configuration for several providers but only uses `LanguageModel`.
Switching, the quota dialog and cost tracking come after OpenAI and Anthropic are on the shared class.

**Keys stay in configuration.** The switch chooses among providers whose keys are already configured; it never
accepts a key. Entering keys in the app is the "key per person" step, which needs sign-in and keys stored encrypted,
write-only, never shown again. Until then, each person runs their own install with their own keys, which
`self-hosting` already makes easy.

### Keys never reach the browser or the model

- Keys are read only on the server, from configuration, and passed straight to the SDK client. No endpoint returns
  settings; the switch lists provider names only. No prompt contains a key.
- Always pass the key explicitly. Both new SDKs otherwise look for their own environment variables
  (`ANTHROPIC_API_KEY`, `GEMINI_API_KEY`), and Gemini can switch to Google Cloud on `GOOGLE_GENAI_USE_ENTERPRISE`. A
  stray variable could then spend from an account the person didn't choose. The Anthropic client has a
  `ShouldAutoResolveCredentials` switch for this.
- Reader-facing messages name the provider and the problem, never the key. A contract test checks this.
- `Section` already records `model.Name`. Model IDs name their maker (`gpt-`, `claude-`, `gemini-`).

### Spending and data

The README tells people to give Lapillos its own OpenAI project with a budget. The same advice is needed for each
provider.

**Decided 12 December 2026:** Gemini free-tier keys are allowed. The README gets a short, neutral note: on the free
tier, [Google may use what is sent to improve its products](https://aistudio.google.com/docs/pricing), and on the paid
tier it does not; which to use is the person's choice.

## Testing

1. **Keep the scripted model.** All existing tests use it and need no change. It remains the default for CI and
   for trying the app.
2. **Contract tests every provider must pass**, written once as an abstract test class and run per provider:
   - streams non-empty text, and stops promptly when cancelled;
   - returns JSON for the real Connections schema that deserialises, with the requested number of Related Topics
     and a valid Subject;
   - given two numbered passages, cites in the `[n]` form that `CitationFilter` keeps;
   - with a wrong key, throws a `LanguageModelException` whose message does not contain the key.

   They always run against `ScriptedLanguageModel`. For a real provider they run only when its key is in an
   environment variable, through a `[Fact]` subclass that marks itself skipped otherwise. They are never run in
   GitHub Actions unless secrets are added deliberately. **Estimate:** a few cents a run.
3. **Recorded-request tests.** Point each provider's client at a local test server that records the request and
   replies with a saved answer. They check what the adapter really sends (our schema, low reasoning, no storing at
   OpenAI) and how replies are read (thinking left out, length stops reported, quota and key errors turned into the
   right messages), with no key and no cost. The Anthropic client takes an `HttpClient` or a base address; Gemini's
   needs checking.
4. **Quality** is the 20-Concept test, run once per provider before it is offered in the README.

## Risks

- **Different writing.** The prompts were tuned on OpenAI. Another model may write longer, ignore the word limits or
  choose duller Related Topics. Only the 20-Concept test will show it.
- **Lost citations.** A model that writes numbers another way loses them silently. The contract test catches the
  common case.
- **Reasoning cost.** The estimates assume similar reasoning at "low". Opus 5.5 in particular may spend more.
- **Gemini's direction.** If Google later gives new features only to Interactions, and the .NET SDK adds it, the
  Gemini setup may need its own `ILanguageModel` with the SDK. It is one file.
- **Price and model churn.** Gemini 3.8 Flash doubles in price on 1 January 2027, and Gemini 4 Argon is retired on
  15 December. Pin package versions and keep model IDs in settings.
- **Adapter bugs.** The `IChatClient` adapters are young and have open issues (see the table above). The
  recorded-request tests catch the ones that matter here, and any one provider can drop back to its SDK alone.
- **SDK churn.** Both new SDKs release often, and Anthropic's has changed major version (12.x to 13.x). Pin them and
  upgrade deliberately.

## Decisions for you

1. **Which provider first?** Decided 12 December 2026: Gemini, then OpenAI on the shared class, then Anthropic.
2. **Default model for each provider?** Decided 12 December 2026: `gemini-3.8-flash` and `claude-sonnet-5-5`.
3. **Provider SDKs or `Microsoft.Extensions.AI`?** Decided by your rule on 12 December 2026:
   `Microsoft.Extensions.AI`, for the reasons above.
4. **Where is the provider chosen?** Decided 12 December 2026: in configuration, and switchable while the app runs,
   among providers whose key is set and has passed a test call.
5. **Gemini free-tier keys?** Decided 12 December 2026: allowed, with a short note on data use.
6. **What happens when a provider runs out?** Decided 12 December 2026: a dialog the reader can dismiss offers the
   other enabled models, or says to change keys or add credit, with a Retry that tests the provider again. No
   automatic fallback.

## What this asks of storage and hosting

- No schema change for the first slice. `Section` already records the model's name.
- Switching while the app runs saves one app-wide choice. Cost tracking adds token counts to each Section. Both
  replace the single migration, as journeys are disposable until deployed.
- `.env.example`, the README's "Deploying" and "Hosting at home" sections, and the `fly secrets` line on the
  `hosting` and `self-hosting` branches name only OpenAI. They need the other keys and `LanguageModel`, best done
  after those branches merge.
- The writing limit is unchanged by this work, but must cover the new `highlight` endpoint when `hosting` merges.

## Not verified

- The exact C# names for Anthropic's stream events and stop reasons. The request types (`OutputConfig`, `Effort`,
  `Format`, `MaxTokens`, `System`) and exception types are from the package itself.
- What the Anthropic and Gemini `IChatClient` adapters actually send. Both read `ResponseFormat` and `Reasoning`;
  Anthropic's is reported to send `output_config.format`; I could not run either. I also could not read two of the
  Gemini adapter issues in full, only their titles.
- How the OpenAI adapter sends a strict schema and "don't store", and whether `RawRepresentationFactory` is needed.
- That a few-token generation reliably shows whether credit is back at each provider, and what it costs.
- That `Google.GenAI` has no Interactions client: I looked at the public types of 2.5.0 only.
- Gemini's SDK retry behaviour, and whether its client accepts an `HttpClient` for recorded tests.
- Whether `ShouldAutoResolveCredentials` can be set from app code.
- Rate limits for new accounts on each provider, and Gemini's free-tier limits.
- How spend limits work: whether Anthropic's console limits and Google Cloud budgets stop spending or only warn.
- Real token use and reasoning per provider. The costs are estimates.
- The exact error each provider returns when credit or quota runs out.
- That the model lookups used to check a key are free and don't count against quota at each provider, and what each
  returns for a key that is valid but has no credit.
- Nothing here was compiled or run, and no provider was called.
