---
name: AI providers
parent: Running Lapillos
why: Choose which AI writes
summary: OpenAI, Anthropic or Gemini. Set up more than one, and switch between them while the app runs.
written: 2026-12-27
model: claude-opus-5-6
also: AI models
page: docs/ai-providers.md | AI providers
next: Adding another AI provider | Extending: the one seam that every provider goes through | docs/adr/0005-one-seam-for-every-ai-provider.md, docs/ai-providers.md
event: 2026-12-12 | A choice of AI providers
---
Lapillos writes with OpenAI, Anthropic or Gemini, using a key of your own. Set up as many as you like, and the **AI models** page shows which are ready. An admin can switch at any time, with no restart, and the change is for everyone.

Every text says which model wrote it, so you can tell later, and have it written afresh by another.

**Out of credit.** If a provider's account runs out, Lapillos says so and offers the others. It never switches by itself.

**Trying it free.** There is also a pretend provider, called Scripted, that writes the same few sentences everywhere. It is for trying the app without a key.
