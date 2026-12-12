# Swappable model providers

Research, 12 December 2026. No application code was written and no paid model calls were made. Code findings come
from `main` at commit `67f2475` and the unmerged `hosting` and `self-hosting` branches. SDK details come from the
linked docs and from the published NuGet packages, which I downloaded and read but did not compile against. Prices
were checked on 12 December 2026, in US dollars. Anything marked **Estimate** or **Judgement** is mine.

## Verdict

**Viable, and small.** The app already talks to OpenAI through one narrow seam, `ILanguageModel`, with two calls:
stream some text, and return JSON that matches a schema. Anthropic and Google both publish official, current .NET SDKs
that do both natively. Each provider is one new class of roughly 100 lines, plus a setting that picks it.

**Recommended design:** keep `ILanguageModel` as the app's own seam and implement it once per provider with that
provider's SDK. Choose the provider per install, with the setting `LanguageModel` (`OpenAI`, `Anthropic`, `Gemini` or
`Scripted`). Keep the scripted model for tests, and add contract tests that every provider must pass.

**Not recommended now:** putting `Microsoft.Extensions.AI` (`IChatClient`) in the middle. It is a reasonable
abstraction and all three SDKs support it, but our seam is already smaller than it, and the details that matter here
(strict JSON schema, reasoning effort, how a stopped answer is reported, the reader's error messages) are exactly the
ones a common layer blurs. See [the comparison](#provider-sdks-or-microsoftextensionsai).

| Part | Effort (judgement) |
| --- | --- |
| Provider choice plus Gemini, with contract tests | Small, 1 to 2 days |
| Anthropic | Small, about a day |
| Settings and README for local, home and Fly installs | Small, about half a day, after `hosting` and `self-hosting` merge |
| Choice per journey | Small to medium, 1 to 2 days, later |
| A key per person | Medium to large, needs sign-in first |

**Cost per explored Concept** stays in the same range: from about 0.06¢ (Claude Haiku 5.5) to about 2.5¢ (Claude Opus
5.5), against about 1.3¢ today. See [Cost](#cost-per-explored-concept).

## First slice

**Decided 12 December 2026: Gemini first.** Start a journey with Google's Gemini instead of OpenAI, by changing one
setting and adding a key.

1. Read `LanguageModel` in `Program.cs` as one of `OpenAI`, `Anthropic`, `Gemini` or `Scripted`, and stop at startup
   with a clear message for any other value, or for a provider whose `Model` is missing.
2. Add `GeminiLanguageModel` using the official `Google.GenAI` package, through `generateContent`: text from
   `GenerateContentStreamAsync` with thought parts skipped, JSON from `GenerateContentAsync` with `ResponseJsonSchema`
   and `ResponseMimeType = "application/json"`, `ThinkingLevel` low, `MaxOutputTokens` 8,000, a length or safety stop
   reported as unfinished, and the reader's error messages mapped from `ApiException`. Pass the key from settings,
   so the client never falls back to `GEMINI_API_KEY` or Google Cloud.
3. Make reading the JSON forgiving where providers differ: compare `subject` and the cross-link direction without
   regard to case, and turn unreadable JSON into a `LanguageModelException` with a message for the reader. This
   matters more with Gemini, which guarantees valid JSON but asks you to check the values.
4. Add the provider contract tests (see [Testing](#testing)). They run against the scripted model always, and
   against a real provider only when its key is present.
5. Document choosing a provider and where its key goes, in the README, with a note on Gemini's free tier.

**Test before going further:** run the 20-Concept test from [sources.md](sources.md) with Gemini, with Use Wikipedia
on and off. Continue if text starts as quickly as with OpenAI, the Related Topics read as well, and citations keep
their `[n]` form.

Anthropic comes next, as the same shape of class. I had suggested it first, because its structured output is
enforced while the model writes, as OpenAI's is. With Gemini first, steps 3 and 4 carry that weight. Two things to
keep in mind: `generateContent` is the API that Google now calls legacy (see
[Gemini's two APIs](#gemini-generatecontent-or-interactions)), and Gemini 3.8 Flash doubles in price on
1 January 2027.

## How the app uses OpenAI today

Everything provider-specific is in one file, [`OpenAiLanguageModel.cs`](../../src/Lapillos/OpenAiLanguageModel.cs).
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
All three SDKs implement it, and [`ChatOptions`](https://learn.microsoft.com/dotnet/api/microsoft.extensions.ai.chatoptions)
has typed properties for everything we set: `Instructions`, `MaxOutputTokens`, `ResponseFormat` (a JSON schema) and
`Reasoning` (an effort). One `ChatClientLanguageModel` could then serve every provider, with each provider reduced to
a line that builds its client.

| | Provider SDKs behind `ILanguageModel` | One class over `IChatClient` |
| --- | --- | --- |
| Code | About 100 lines per provider | One class, plus a few lines per provider |
| Strict JSON schema | Set exactly as each provider documents it | Depends on each adapter mapping `ResponseFormat` to the provider's enforced mode. Not verified for Anthropic or Gemini |
| Reasoning effort | Exact per provider | Depends on each adapter mapping `ReasoningOptions`. Not verified |
| Stopped or failed answers | Read from each provider's own stop reason | Normalised `FinishReason`, which is a plus |
| Reader's error messages | Mapped per provider | Still mapped per provider: the abstraction does not normalise exceptions |
| OpenAI | Unchanged | Needs `Microsoft.Extensions.AI.OpenAI` 11.1.0, whose Responses adapter is [marked experimental](https://source.dot.net/Microsoft.Extensions.AI.OpenAI/OpenAIClientExtensions.cs.html) |
| Extras | None | Logging, OpenTelemetry, caching middleware; any other `IChatClient`, such as a local model |
| New dependencies | `Anthropic`, `Google.GenAI` | The same, plus `Microsoft.Extensions.AI.OpenAI` |

**Judgement:** use the provider SDKs. The saving from `IChatClient` is a couple of hundred lines; the cost is
uncertainty in the two settings that make this app work (an enforced schema and low reasoning effort), and error
handling still has to be written per provider. `ILanguageModel` already does the abstraction's job, and
`ScriptedLanguageModel` already proves the seam. Reconsider if we add a fourth or fifth provider, a local model, or
want OpenTelemetry traces of model calls; switching then means replacing the provider classes, not the app.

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

One provider per install, chosen in settings:

```json
"LanguageModel": "Anthropic",
"OpenAI":    { "Model": "gpt-6.2-sol" },
"Anthropic": { "Model": "claude-sonnet-5-5" },
"Gemini":    { "Model": "gemini-3.8-flash" }
```

Keys follow the pattern the app already uses, and only the chosen provider's key is needed:

| Where | OpenAI (today) | Anthropic | Gemini |
| --- | --- | --- | --- |
| Local | user secrets `OpenAI:ApiKey` | `Anthropic:ApiKey` | `Gemini:ApiKey` |
| Home, Docker Compose (`.env`) | `OpenAI__ApiKey` | `Anthropic__ApiKey`, plus `LanguageModel=Anthropic` | `Gemini__ApiKey`, plus `LanguageModel=Gemini` |
| Fly (`fly secrets set`) | `OpenAI__ApiKey` | `Anthropic__ApiKey` | `Gemini__ApiKey` |

**Keys never reach the browser or the model.**

- Keys are read only on the server, from configuration, and passed straight to the SDK client. No endpoint returns
  settings, and no prompt contains them.
- Always pass the key explicitly. Both SDKs otherwise look for their own environment variables
  (`ANTHROPIC_API_KEY`, `GEMINI_API_KEY`) and Gemini can switch to Google Cloud on `GOOGLE_GENAI_USE_ENTERPRISE`. A
  stray variable could then spend from an account the person didn't choose. The Anthropic client has a
  `ShouldAutoResolveCredentials` switch for this.
- Reader-facing messages name the provider and the problem, never the key. A contract test checks this.
- `Section` already records `model.Name`. Model IDs name their maker (`gpt-`, `claude-`, `gemini-`), so the record
  stays clear without adding the provider.

**Per journey, later.** Each Section is written in one call and stands alone, so a journey could mix providers
without harm. Choosing per journey would mean a small factory in place of the single `ILanguageModel` service and a
choice stored on the journey, like Use Wikipedia. It only helps someone with keys for more than one provider.

**Per person, much later.** Keys per person need sign-in (the Owner is always `me` today) and keys stored encrypted,
write-only in the interface, never echoed back. Until then, "people have credits with different providers" is met by
each person running their own install with their own key, which `self-hosting` already makes easy.

**Spending.** The README tells people to give Lapillos its own OpenAI project with a budget. The same advice is
needed for each provider. Separately, Gemini's free tier
[lets Google use the data to improve its products](https://aistudio.google.com/docs/pricing); the paid tier does
not. Journeys and Wikipedia passages would be sent under those terms.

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
3. **Offline adapter tests.** The Anthropic client accepts an `HttpClient`, so recorded responses can test the
   mapping without a key: thinking blocks skipped, length stops reported, 401, 404, 429 and overloaded turned into the
   right messages. Do the same for Gemini if its client allows it.
4. **Quality** is the 20-Concept test, run once per provider before it is offered in the README.

## Risks

- **Different writing.** The prompts were tuned on OpenAI. Another model may write longer, ignore the word limits or
  choose duller Related Topics. Only the 20-Concept test will show it.
- **Lost citations.** A model that writes numbers another way loses them silently. The contract test catches the
  common case.
- **Reasoning cost.** The estimates assume similar reasoning at "low". Opus 5.5 in particular may spend more.
- **Gemini's direction.** If Google later gives new features only to Interactions, and the .NET SDK adds it, the
  Gemini class may need rewriting. It is one file.
- **Price and model churn.** Gemini 3.8 Flash doubles in price on 1 January 2027, and Gemini 4 Argon is retired on
  15 December. Pin package versions and keep model IDs in settings.
- **SDK churn.** Both new SDKs release often, and Anthropic's has changed major version (12.x to 13.x). Pin them and
  upgrade deliberately.

## Decisions for you

1. **Which provider first?** Decided 12 December 2026: Gemini, then Anthropic.
2. **Default model for each provider?** I suggest `claude-sonnet-5-5` (same price as today) and `gemini-3.8-flash`.
3. **Provider SDKs directly, or `Microsoft.Extensions.AI`?** I recommend the SDKs, for the reasons above.
4. **Choice per install only, for now?** I recommend yes, with per journey left until someone has two keys.
5. **Should the README allow Gemini free-tier keys, with a warning, or ask for a paid key?**

## What this asks of storage and hosting

- No schema change. `Section` already records the model's name.
- `.env.example`, the README's "Deploying" and "Hosting at home" sections, and the `fly secrets` line on the
  `hosting` and `self-hosting` branches name only OpenAI. They need the other keys and `LanguageModel`, best done
  after those branches merge.
- The writing limit is unchanged by this work, but must cover the new `highlight` endpoint when `hosting` merges.

## Not verified

- The exact C# names for Anthropic's stream events and stop reasons. The request types (`OutputConfig`, `Effort`,
  `Format`, `MaxTokens`, `System`) and exception types are from the package itself.
- Whether the Anthropic and Gemini `IChatClient` adapters map `ResponseFormat` to each provider's enforced schema mode,
  and `ReasoningOptions` to effort or thinking level.
- That `Google.GenAI` has no Interactions client: I looked at the public types of 2.5.0 only.
- Gemini's SDK retry behaviour, and whether its client accepts an `HttpClient` for recorded tests.
- Whether `ShouldAutoResolveCredentials` can be set from app code.
- Rate limits for new accounts on each provider, and Gemini's free-tier limits.
- How spend limits work: whether Anthropic's console limits and Google Cloud budgets stop spending or only warn.
- Real token use and reasoning per provider. The costs are estimates.
- Nothing here was compiled or run, and no provider was called.
