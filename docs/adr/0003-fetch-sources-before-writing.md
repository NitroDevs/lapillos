# Fetch Sources on the server before writing, and keep only citations it handed out

Accepted, 12 December 2026.

When a journey uses a Source, the server fetches its text before the model writes, splits it into numbered Passages,
and gives them to the model, which cites them by number. The server keeps only numbers it handed out, and keeps each
cited Passage with its Section, so a citation can always show the words it rests on.

- Fetching first is honest: the Passages informed the text. Sources found after the text is written were only found to
  fit it, and their numbers would claim otherwise.
- With the Passage stored, the reader can judge a citation. A link alone can't show whether the page supports the
  sentence, and a study of AI search engines found about a quarter of citations did not
  ([Liu et al., 2023](https://arxiv.org/abs/2304.09848)).
- The model gets no tools and the server fetches only from fixed hosts, at addresses it builds from ids, without
  following redirects. A page that carries instructions can slant the text, but it can't make the model fetch,
  spend or act.
- The scheme is the app's own, so it works the same with every provider.

## Considered

- **The provider's web search** (OpenAI's, limited to trusted sites): wider coverage, but text starts 5 to 10 seconds
  later, each search costs more, the model reads untrusted pages with a tool in hand, and the citations give a URL and
  title, not the passage. Built instead as a separate search that only finds pages, which the server then reads itself ([ADR 0010](0010-trusted-websites-and-mcp-servers-as-sources.md)).
- **Asking the model for sources after it writes**: cheaper, but the sources did not inform the text.

## Consequences

- Each Source adds input tokens, and a wait: every Source the journey uses is asked at once, under its own time limit,
  with one budget of characters shared between them. A Source that is slow or unreachable is left out of that piece of
  text, and the line under the text says why.
- Numbered sentences read as more reliable than they are. The app says "cited", never "verified", shows the Passage
  behind each number, and says in the line under the text that unnumbered sentences are the model's own.
- Passages are text from outside: they reach the model marked as material, not instructions, and nothing in them can
  put a link or image on the page. See [Security](../security.md#text-from-outside).
