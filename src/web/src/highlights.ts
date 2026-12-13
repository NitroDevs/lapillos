// Highlights in a Section's text: words the reader made a Concept of, which lead there from then on. A Highlight is
// found again by how many characters come before it on screen. Spaces do not count, as they differ between the page
// and the markdown, and neither do citations.

import type { HighlightView } from "./ai";

/** The part of a rendered markdown tree that matters here. */
interface Node {
  type: string;
  tagName?: string;
  value?: string;
  properties?: Record<string, unknown>;
  children?: Node[];
}

export const countCharacters = (text: string) =>
  text.replace(/\s+/g, "").length;

/** Wraps every highlighted piece of text in a mark that names its topic. Where two overlap, the earlier one wins. */
export function rehypeHighlights(highlights: HighlightView[]) {
  const ranges = highlights.map((h) => ({
    from: h.start,
    to: h.start + countCharacters(h.words),
    topic: h.topic,
  }));
  return (tree: Node) => {
    let at = 0;
    const visit = (parent: Node) => {
      parent.children = parent.children?.flatMap((child) => {
        if (child.type === "text") return split(child.value!);
        if (!(child.tagName === "sup" && child.properties?.dataCite))
          visit(child);
        return [child];
      });
    };
    const split = (text: string): Node[] => {
      const pieces: { text: string; topic?: HighlightView["topic"] }[] = [];
      for (const character of text.split("")) {
        const last = pieces.at(-1);
        if (/\s/.test(character)) {
          // A space belongs to what it follows, unless the highlight ends there.
          const goesOn =
            last?.topic &&
            ranges.some(
              (r) => r.topic === last.topic && r.from < at && at < r.to,
            );
          if (last && (!last.topic || goesOn)) last.text += character;
          else pieces.push({ text: character });
          continue;
        }
        const topic = ranges.find((r) => r.from <= at && at < r.to)?.topic;
        at++;
        if (last && last.topic === topic) last.text += character;
        else pieces.push({ text: character, topic });
      }
      return pieces.map(({ text, topic }) =>
        topic
          ? {
              type: "element",
              tagName: "mark",
              properties: { dataTopic: topic.id, dataName: topic.name },
              children: [{ type: "text", value: text }],
            }
          : { type: "text", value: text },
      );
    };
    if (ranges.length) visit(tree);
  };
}
