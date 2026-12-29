import type { Concept } from "./journey";

type Node = Pick<Concept, "id" | "parentId" | "status" | "bridgeId">;

/** A Related Topic folds in and out with the stone it hangs from, so it isn't counted as hidden or shown. */
const isShown = (c: Node) => c.status !== "Unexplored" || !!c.bridgeId;

/** The Concepts a Concept grew from, the nearest first. */
function* above(concepts: Record<string, Node>, id: string) {
  for (let at = concepts[id]?.parentId; at; at = concepts[at]?.parentId)
    yield at;
}

/** Every Concept in a collapsed branch, under the id of the stone it is hidden behind: the outermost collapsed one. */
export function hiddenBehind(
  concepts: Record<string, Node>,
  collapsed: ReadonlySet<string>,
): Map<string, string> {
  const hidden = new Map<string, string>();
  if (!collapsed.size) return hidden;
  // With no stones left beyond it, a collapsed one has no button to open it again, so its topics fold as any others do.
  const sizes = branchSizes(concepts);
  for (const id of Object.keys(concepts))
    for (const up of above(concepts, id))
      if (collapsed.has(up) && sizes.has(up)) hidden.set(id, up);
  return hidden;
}

/** How many stones each Concept's branch has beyond its own. Those with none have nothing to collapse. */
export function branchSizes(concepts: Record<string, Node>) {
  const sizes = new Map<string, number>();
  for (const c of Object.values(concepts))
    if (isShown(c))
      for (const up of above(concepts, c.id))
        sizes.set(up, (sizes.get(up) ?? 0) + 1);
  return sizes;
}

/** What stays collapsed once a Concept is to be seen: the same set when nothing hid it. */
export function revealing(
  concepts: Record<string, Node>,
  collapsed: ReadonlySet<string>,
  id: string,
): ReadonlySet<string> {
  const hiding = new Set(
    [...above(concepts, id)].filter((up) => collapsed.has(up)),
  );
  return hiding.size
    ? new Set([...collapsed].filter((c) => !hiding.has(c)))
    : collapsed;
}
