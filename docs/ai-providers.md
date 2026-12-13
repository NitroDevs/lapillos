# AI providers

## Choosing one

`LanguageModel` names the provider that writes when the server starts: `OpenAI` (the default), `Anthropic`, `Gemini`,
or `Scripted`. Each provider has its own key and model, and only the one chosen needs a key:

| Provider | Key | Model | Default model |
| --- | --- | --- | --- |
| OpenAI | `OpenAI:ApiKey` | `OpenAI:Model` | `gpt-6.2-sol` |
| Anthropic | `Anthropic:ApiKey` | `Anthropic:Model` | `claude-sonnet-5-5` |
| Gemini | `Gemini:ApiKey` | `Gemini:Model` | `gemini-3.8-flash` |

The models are set in `src/Lapillos/appsettings.json`. Keys never go there: keep them in user secrets. To write with
Gemini, create a key in [Google AI Studio](https://aistudio.google.com/apikey), save it, and choose Gemini:

```powershell
dotnet user-secrets set "Gemini:ApiKey" (Read-Host "Gemini key" -MaskInput) --id lapillos
dotnet user-secrets set "LanguageModel" "Gemini" --id lapillos
```

Anthropic's keys come from its Claude Console, and are saved the same way as `Anthropic:ApiKey`.

Or choose it for one run only, with `dotnet run --project src/Lapillos -- --LanguageModel Gemini`.

Every setting can also come from an environment variable, with `__` in place of `:`, such as `Gemini__ApiKey` and
`LanguageModel=Gemini`. Lapillos reads the key only from these settings. It ignores `OPENAI_API_KEY`,
`ANTHROPIC_API_KEY`, `GEMINI_API_KEY`, `GOOGLE_API_KEY`, the providers' address variables and Google Cloud's
variables, so it never sends text, or spends, from an account you didn't choose for it.

The server won't start if `LanguageModel` names a provider it doesn't know, or one with no key or no model, and it says
which setting to fix. Keys stay on the server: no page shows them, and error messages name the provider, never the key.
Give Lapillos a key of its own, so its use is easy to see and to stop.

Every provider writes through the same code, Microsoft.Extensions.AI's `IChatClient`, as
[ADR 0005](adr/0005-one-seam-for-every-ai-provider.md) explains. Providers' ideas not built yet are in
[Ideas](ideas.md#ai-providers).

**Gemini's free tier.** A Google AI Studio key can be on the free tier or the paid tier. On the free tier, Google may
use what is sent to it, here the Concepts, your questions and any Wikipedia or Zotero passages, to improve its
products. On the paid tier it doesn't. Which to use is your choice. See
[Google's pricing page](https://aistudio.google.com/docs/pricing) for the terms of each.

## Switching while it runs

Every provider with a key and a model can be switched to while the app runs, for every reader, without a restart.
**AI models** opens the list: from Menu, at the top left of every page, or from "Change model" at the foot of the
start page. It shows each provider, its model, whether it can write, and which one writes now. "Use this one" switches,
and "Check again" checks a provider's key again.

When the server starts, it checks each key by looking up its model, which costs nothing, and each provider is then
shown as one of:

| State | Shown as | Meaning |
| --- | --- | --- |
| `Checking` | Checking… | Its key is being checked. |
| `Ready` | Ready | Its key was accepted. It can be switched to. |
| `NotAccepted` | Key not accepted | It refused the key, or doesn't offer the model. Change the key or model in the settings and restart. |
| `OutOfQuota` | Out of credit | The account is out of credit or quota. Add credit, or wait for the quota to reset, then check it again. |
| `Unavailable` | Unavailable | It couldn't be reached, or had a problem of its own, when last checked. |

Only a `Ready` provider can be switched to. A check older than five minutes, or one that found the provider
unavailable, is made again before switching. The choice is kept in a small file next to the database
(`lapillos.model-choice.json`), so it lasts after a restart. Changing `LanguageModel` starts again from the provider
it names.

## When a provider runs out of credit

Nothing switches by itself. When the provider writing runs out of credit or quota, the AI models list opens, naming
it, and nothing is written. Choose another ready provider, then **Write it now** to write the Concept with it. The card
also says it couldn't be written, with Try again and "Choose another model".

Or add credit to the account and choose "Check again". For a provider out of credit, that asks it for a few words,
which costs a small fraction of a cent and counts against the [writing limit](costs-and-limits.md). One provider can be
checked every ten seconds at most.

## Trying the switch without a key

With `LanguageModel` set to `Scripted`, setting `Scripted:Spare` to `true` adds a second scripted provider, "Scripted
spare", to switch to. A Concept whose name contains "out of quota" fails with Scripted as a provider out of credit
would, and Scripted spare writes it. Both cost nothing:

```powershell
dotnet run --project src/Lapillos -- --LanguageModel Scripted --Scripted:Spare true --Database:Path data/scripted.db
```

`--Database:Path` keeps these journeys apart from your own. Start a journey named "Out of quota" to see the flow.

To see it with a real provider, give a key a tiny monthly spend cap, such as Gemini's, and use it until it stops.

## Endpoints

The web app uses these:

| Request | What it does |
| --- | --- |
| `GET /api/models` | Each provider, its model and state, and which one writes now |
| `PUT /api/models/current` with `{ "provider": "Anthropic" }` | Switches; `409` with the list if it isn't ready, `404` if it has no key |
| `POST /api/models/{provider}/test` | Checks it again; `429` if asked again within ten seconds |

A Concept whose writing fails because the provider is out of credit ends its stream with an error whose `code` is
`outOfQuota`, naming the `provider`.
