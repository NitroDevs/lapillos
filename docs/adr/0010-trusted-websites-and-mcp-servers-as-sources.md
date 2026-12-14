# Trusted websites and MCP servers are Sources the server reads, chosen in settings

Accepted, 14 December 2026.

An admin can name websites and MCP servers they trust, and a journey can be written from them. Both are Sources like
any other ([ADR 0003](0003-fetch-sources-before-writing.md), [ADR 0004](0004-sources-compiled-into-the-server.md)):
the server reads them before the model writes, gives the model numbered passages, and the model has no tool.

- **Websites: the provider's search finds pages, the server reads them.** OpenAI's and Anthropic's web search can keep
  to a list of domains, but a model that searches while it writes reads untrusted pages with a tool in hand, and its
  citations give only an address. So one separate call, with the search as its only tool and at most two searches,
  asks for the best three pages. The server keeps the addresses on the list, reads each page itself (HTML only, at most
  2 MB, redirects only to the list), and gives the model the parts that share the most words with the Concept. A
  citation then shows the words it rests on.
- **Either provider.** The search uses OpenAI or Anthropic, whichever has a key or the admin names, so the writing model
  can still be any provider. Gemini's grounding can't keep to a list of sites.
- **One Source each, one switch each.** The list of sites and the list of servers are settings, so the start page
  offers "Trusted websites" and "Trusted MCP servers" with what each includes, not a Source per site or server. Ids
  stay fixed, so a journey's choice survives the lists changing.
- **Links are checked against the settings, when made and when imported.** These two Sources' link hosts aren't fixed
  in code, so their manifests say so (`LinksCheckedWhenStored`) and each checks a page's address against today's
  settings when a passage is made, and again when a journey is imported. Their text is kept either way.
- **Their text is public.** Both are for text anyone using the app may read: exported, shown on public links, open to
  every reader. A server holding the reader's own text is left for later.

## Considered

- **The search inside the writing call** (OpenAI's `web_search` in the same request): one call, but the model holds a
  tool while reading untrusted pages, structured output has been reported to empty its citations, and it is OpenAI's
  only.
- **A search api of our own, such as Bing's or Brave's, with `site:` filters**: another key and contract to keep, for
  what the providers already sell with the key the admin has.
- **Asking MCP servers' tools from the model**: the model would choose tools and arguments from untrusted text. One
  named search tool per server, called by the server, is all a Source needs.

## Consequences

- Trusted websites are slower than the other Sources: a search, then the pages. The server waits up to 15 seconds.
- The search's tokens are counted in Costs with the Section's own; the provider's fee per search isn't yet.
- A page's own text can still slant what is written, as Wikipedia's can, but can't make anything fetch, spend or act.
