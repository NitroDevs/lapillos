/** Changes a reader makes to a proposed map before approving it. Each gives a new map, and the server checks it. */

export interface PlannedTopic {
  name: string;
  parent: string;
  why: string;
}

/** The parts of a map that an edit changes. */
export interface Editable {
  inventory: string[];
  concepts: PlannedTopic[];
}

const same = (a: string, b: string) => a.toLowerCase() === b.toLowerCase();

/** Parents before their children, as the server needs, and otherwise in the order they were. */
function inOrder(concepts: PlannedTopic[]): PlannedTopic[] {
  const names = new Set(concepts.map((c) => c.name));
  const placed: PlannedTopic[] = [];
  const add = (parent: string | null) => {
    for (const c of concepts) {
      if (placed.includes(c)) continue;
      if (parent === null ? !names.has(c.parent) : c.parent === parent) {
        placed.push(c);
        add(c.name);
      }
    }
  };
  add(null);
  return placed;
}

/** A topic and all that hangs from it, which it can't be moved under. */
export function branchOf(concepts: PlannedTopic[], name: string): Set<string> {
  const branch = new Set([name]);
  for (const c of inOrder(concepts))
    if (branch.has(c.parent)) branch.add(c.name);
  return branch;
}

export function renameTopic<T extends Editable>(
  map: T,
  name: string,
  to: string,
): T {
  const next = to.trim();
  if (!next || next === name) return map;
  return {
    ...map,
    inventory: map.inventory.map((n) => (same(n, name) ? next : n)),
    concepts: map.concepts.map((c) => ({
      ...c,
      name: c.name === name ? next : c.name,
      parent: c.parent === name ? next : c.parent,
    })),
  };
}

export function moveTopic<T extends Editable>(
  map: T,
  name: string,
  parent: string,
): T {
  if (branchOf(map.concepts, name).has(parent)) return map;
  return {
    ...map,
    concepts: inOrder(
      map.concepts.map((c) => (c.name === name ? { ...c, parent } : c)),
    ),
  };
}

/** Takes a topic out, and out of the agreed coverage. What hung from it hangs from its parent. */
export function removeTopic<T extends Editable>(map: T, name: string): T {
  const gone = map.concepts.find((c) => c.name === name);
  if (!gone) return map;
  return {
    ...map,
    inventory: map.inventory.filter((n) => !same(n, name)),
    concepts: inOrder(
      map.concepts
        .filter((c) => c !== gone)
        .map((c) => (c.parent === name ? { ...c, parent: gone.parent } : c)),
    ),
  };
}

/** Adds a topic the reader wants covered. */
export function addTopic<T extends Editable>(
  map: T,
  name: string,
  parent: string,
): T {
  const next = name.trim();
  if (!next) return map;
  return {
    ...map,
    inventory: map.inventory.some((n) => same(n, next))
      ? map.inventory
      : [...map.inventory, next],
    concepts: inOrder([
      ...map.concepts,
      { name: next, parent, why: "You asked for it" },
    ]),
  };
}
