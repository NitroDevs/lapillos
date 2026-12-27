import type { Concept } from "./journey";

/** Fewer than this many stones in a row are quicker to read across than down. */
const LONG_RUN = 4;

/**
 * The long runs on a map: Concepts that follow one another, each the only one explored from the one before. Each is
 * under its first Concept's id, in order. The Start is in none, as both sides of the map hang from it. Topics not yet
 * explored don't count, so a run stays as it is while they fold in and out.
 */
export function longRuns(
  concepts: Pick<Concept, "id" | "parentId" | "status">[],
  rootId: string,
): Map<string, string[]> {
  const explored = new Set(
    concepts.filter((c) => c.status !== "Unexplored").map((c) => c.id),
  );
  const grown = new Map<string, string[]>();
  for (const c of concepts)
    if (c.parentId && explored.has(c.id))
      grown.set(c.parentId, [...(grown.get(c.parentId) ?? []), c.id]);

  const runs = new Map<string, string[]>();
  for (const [parentId, ids] of grown) {
    // The only one explored from an explored Concept goes on a run that started before it. One from a Bridge's stone
    // that was passed over starts its own.
    if (parentId !== rootId && ids.length === 1 && explored.has(parentId))
      continue;
    for (const id of ids) {
      const run = [id];
      for (let next = grown.get(id); next?.length === 1;)
        next = grown.get(run[run.push(next[0]) - 1]);
      if (run.length >= LONG_RUN) runs.set(id, run);
    }
  }
  return runs;
}
