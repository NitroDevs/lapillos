// Finds a completed Mermaid fence in a Section's Markdown. The Markdown parser has already applied CommonMark's rules
// (info strings, container indentation, closing fences), so its tree gives the diagram's text and the stored text only
// shows whether the fence was closed.

/** The part of a rendered markdown tree that matters here. */
interface Node {
  type: string;
  tagName?: string;
  value?: string;
  properties?: Record<string, unknown>;
  children?: Node[];
  position?: { start: { offset?: number }; end: { offset?: number } };
}

const textOf = (node: Node): string =>
  node.value ?? (node.children ?? []).map(textOf).join("");

const lines = (text: string) => text.split(/\r\n|\r|\n/);

/**
 * Whether some Markdown may hold a Mermaid fence, for where it isn't parsed: of backticks or tildes, in a list or a quote
 * too. It takes an unclosed one for one as well.
 */
export const mayHoldMermaid = (markdown: string) =>
  /^[ \t>*+\-\d.)]*(?:`{3,}|~{3,})[ \t]*mermaid(?=\s|$)/m.test(markdown);

/** The text of a `pre` that is a closed Mermaid fence in `markdown`, or null for anything else. */
export function completedMermaid(markdown: string, pre: Node): string | null {
  const code = pre.children?.find((c) => c.tagName === "code");
  const classes = code?.properties?.className;
  if (!code || !Array.isArray(classes) || !classes.includes("language-mermaid"))
    return null;
  const { start, end } = pre.position ?? {};
  if (start?.offset === undefined || end?.offset === undefined) return null;
  const block = lines(markdown.slice(start.offset, end.offset));
  // The parser adds a line break to the end of a code element's text.
  const text = textOf(code).replace(/\n$/, "");
  const content = text === "" ? 0 : lines(text).length;
  // An unclosed fence runs to the end of its container, and its last line belongs to its text.
  if (block.length !== content + 2) return null;
  const opener = /^(`{3,}|~{3,})/.exec(block[0])?.[1];
  // The block starts at its opening fence, but later lines keep a list's or quote's indentation and markers.
  const closer = /(`{3,}|~{3,})[ \t]*$/.exec(block.at(-1)!)?.[1];
  const closed =
    opener !== undefined &&
    closer !== undefined &&
    closer[0] === opener[0] &&
    closer.length >= opener.length;
  return closed ? text : null;
}
