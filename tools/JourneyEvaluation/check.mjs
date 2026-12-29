// Checks an exported journey against a list fixed before it was written. Asks no model anything. See README.md.
import { readFileSync } from "node:fs";
import { pathToFileURL } from "node:url";

/** A name without case, accents, punctuation, or what is in brackets. */
const plain = (name) =>
  name
    .normalize("NFD")
    .replace(/\p{M}/gu, "")
    .toLowerCase()
    .replace(/['’]s\b/g, "")
    .replace(/[^\p{L}\p{N}]+/gu, " ")
    .trim();
/** Without brackets, words that don't matter, or the number of a numbered name, such as "3. Thomas Jefferson". */
const bare = (name, ignore) =>
  plain(name.replace(/^\d+\.\s+/, "").replace(/\([^)]*\)/g, " "))
    .split(" ")
    .filter((w) => !ignore.includes(w))
    .join(" ");

/** Whether a Concept is an agreed item: by its name or another of its names, never by a name that only contains the item's. */
export function isItem(concept, item, ignore = []) {
  const names = [concept.name, ...(concept.otherNames ?? [])];
  if (item.match) return new RegExp(item.match).test(plain(concept.name));
  const wanted = [item.name, ...(item.also ?? [])].map((n) => bare(n, ignore));
  return names.some((n) => wanted.includes(bare(n, ignore)));
}

/** The numbers a text cites, outside code and links. */
export const citedIn = (text) =>
  new Set(
    [
      ...text
        .replace(/```[\s\S]*?```|`[^`]*`/g, "")
        .matchAll(/\[(\d{1,3}(?:\s*,\s*\d{1,3})*)\](?!\()/g),
    ].flatMap((m) => m[1].split(",").map(Number)),
  );

export function check(file, list, again = null) {
  const { concepts, crossLinks } = file;
  const byId = new Map(concepts.map((c) => [c.id, c]));
  const nameOf = (id) => byId.get(id)?.name ?? `(${id}, not in the file)`;
  const results = [];
  const add = (name, problems, count) =>
    results.push({ name, pass: problems.length === 0, count, problems });

  const start = concepts.find((c) => c.parentId === null);
  const found = list.items.map((item) =>
    concepts.filter((c) => c !== start && isItem(c, item, list.ignore)),
  );
  const coverage = [];
  list.items.forEach((item, i) => {
    if (found[i].length > 1)
      coverage.push(
        `${item.name} is there ${found[i].length} times: ${found[i].map((c) => c.name).join(", ")}`,
      );
    if (found[i].length) return;
    // A near name is for a person to judge, so it never counts by itself.
    const last = plain(item.name.split(",")[0]).split(" ").at(-1);
    const near = concepts.filter((c) => plain(c.name).split(" ").includes(last));
    coverage.push(
      `${item.name} is missing${near.length ? `. Look at: ${near.map((c) => c.name).join(", ")}` : ""}`,
    );
  });
  add(
    "Coverage",
    coverage,
    `${found.filter((f) => f.length === 1).length} of ${list.items.length} there once`,
  );

  if (list.items.some((i) => i.number)) {
    const wrong = [];
    let told = 0;
    list.items.forEach((item, i) => {
      for (const c of found[i])
        for (const s of c.sections)
          for (const m of s.text.matchAll(/atomic number(?: of| is|,)? \**(\d+)/gi)) {
            told++;
            if (Number(m[1]) !== item.number)
              wrong.push(`${c.name} says “${m[0]}”, and is ${item.number}. It may mean another element`);
          }
    });
    add("Atomic numbers", wrong, `${told} told in the text`);
  }

  const depthOf = (c) => {
    let depth = 0;
    for (let at = c; at?.parentId && depth <= concepts.length; at = byId.get(at.parentId)) depth++;
    return depth;
  };
  const children = Map.groupBy(concepts, (c) => c.parentId);
  children.delete(null);
  const sizes = {
    maxConcepts: concepts.length,
    maxDepth: Math.max(...concepts.map(depthOf)),
    maxWidth: Math.max(0, ...[...children.values()].map((c) => c.length)),
    maxCrossLinks: crossLinks.length,
  };
  add(
    "Limits",
    Object.entries(sizes)
      .filter(([limit, size]) => size > list.limits[limit])
      .map(([limit, size]) => `${limit} is ${list.limits[limit]}, and the map has ${size}`),
    `${sizes.maxConcepts} Concepts, depth ${sizes.maxDepth}, ${sizes.maxWidth} children, ${sizes.maxCrossLinks} Cross-links`,
  );

  if (list.approach === "Sequence") {
    const gaps = [];
    for (let i = 1; i < list.items.length; i++) {
      const [from, to] = [found[i - 1][0], found[i][0]];
      const step = `${list.items[i - 1].name} to ${list.items[i].name}`;
      if (!from || !to) gaps.push(`${step}: one of them is missing`);
      else if (to.parentId === from.id || crossLinks.some((l) => l.from === from.id && l.to === to.id)) continue;
      else if (from.parentId === to.id || crossLinks.some((l) => l.from === to.id && l.to === from.id))
        gaps.push(`${step}: joined the other way round`);
      else gaps.push(`${step}: not joined`);
    }
    const steps = list.items.length - 1;
    add("Sequence", gaps, `${steps - gaps.length} of ${steps} steps joined in order`);
  }

  const unwritten = concepts.flatMap((c) => [
    ...(c.sections.some((s) => s.text.trim()) ? [] : [`${c.name} has no Section`]),
    ...(c.summary?.trim() ? [] : [`${c.name} has no summary`]),
  ]);
  const words = concepts
    .map((c) => c.sections.reduce((n, s) => n + s.text.split(/\s+/).filter(Boolean).length, 0))
    .sort((a, b) => a - b);
  add("Writing", unwritten, `${words[words.length >> 1]} words in the middle Concept, ${words[0]} in the shortest`);

  const pairs = new Set();
  const links = [];
  for (const l of crossLinks) {
    const [a, b] = [byId.get(l.from), byId.get(l.to)];
    const told = `${nameOf(l.from)} ${l.label} ${nameOf(l.to)}`;
    const pair = [l.from, l.to].sort().join(" ");
    if (!a || !b) links.push(`${told}: an end isn’t in the file`);
    else if (a === b) links.push(`${told}: joins a Concept to itself`);
    else if (a.parentId === b.id || b.parentId === a.id) links.push(`${told}: repeats a Connection`);
    else if (pairs.has(pair)) links.push(`${told}: repeats a pair`);
    if (!l.label?.trim()) links.push(`${told}: has no label`);
    pairs.add(pair);
  }
  add("Cross-links", links, `${crossLinks.length}`);

  const evidence = [];
  let citations = 0;
  let uncited = 0;
  const thin = [];
  for (const c of concepts) {
    let any = false;
    for (const s of c.sections) {
      for (const { sourceId, use } of s.sources ?? [])
        if (["Unreachable", "TooSlow", "Limited"].includes(use))
          evidence.push(`${c.name} was written without ${sourceId}, which was ${use}`);
      const passages = new Map((s.passages ?? []).map((p) => [Number(p.number), p]));
      for (const n of citedIn(s.text)) {
        citations++;
        any = true;
        if (!passages.has(n)) evidence.push(`${c.name} cites [${n}], and has no such Passage`);
      }
      for (const p of passages.values())
        if (["pages", "wikipedia"].includes(p.source) && !/^https:\/\//.test(p.link ?? ""))
          evidence.push(`${c.name}, Passage ${p.number} “${p.title}” has no https link`);
    }
    if (!any) uncited++;
    // Often a sign that the Source was asked about something else with the same name.
    if (c.sections.reduce((n, s) => n + (s.passages?.length ?? 0), 0) < 2) thin.push(c.name);
  }
  // Text with no citation isn't a fault by itself, but a reader can't trace it.
  add("Evidence", evidence, `${citations} citations, ${uncited} Concepts cite nothing${thin.length ? `. Fewer than 2 Passages: ${thin.join(", ")}` : ""}`);

  if (again) {
    const told = (f) => {
      const names = new Map(f.concepts.map((c) => [c.id, c.name]));
      return [
        ...f.concepts.map((c) =>
          JSON.stringify([
            "Concept",
            c.name,
            names.get(c.parentId) ?? null,
            c.summary,
            c.sections.map((s) => [
              s.text,
              (s.passages ?? []).map((p) => [Number(p.number), p.title, p.text, p.link, !!p.paraphrased]),
            ]),
          ]),
        ),
        ...f.crossLinks.map((l) => JSON.stringify(["Cross-link", names.get(l.from), l.label, names.get(l.to)])),
      ];
    };
    const [before, after] = [told(file), told(again)];
    const less = (a, b, what) =>
      a.filter((x) => !b.includes(x)).map((x) => `${JSON.parse(x).slice(0, 2).join(" ")} ${what}`);
    add(
      "Export",
      [...less(before, after, "didn’t come back the same"), ...less(after, before, "isn’t as it was")],
      `${before.length} Concepts and Cross-links compared`,
    );
  }
  return results;
}

/** Always the same picks for a list, so that each route and model is read at the same places. */
export function sample(file, list, concepts = 8, links = 10) {
  const order = (text) => {
    let h = 2166136261;
    for (const ch of `${list.concept}|${text}`) h = Math.imul(h ^ ch.codePointAt(0), 16777619);
    // Without this, names with the same ending sort together.
    h = Math.imul(h ^ (h >>> 15), 2246822507);
    return (h ^ (h >>> 13)) >>> 0;
  };
  const pick = (all, key, n) => all.toSorted((a, b) => order(key(a)) - order(key(b))).slice(0, n);
  const names = new Map(file.concepts.map((c) => [c.id, c.name]));
  return {
    concepts: pick(list.items, (i) => i.name, concepts).map((i) => i.name),
    links: pick(
      file.crossLinks.map((l) => `${names.get(l.from)} ${l.label} ${names.get(l.to)}`),
      (l) => l,
      links,
    ),
  };
}

export const read = (path) => JSON.parse(readFileSync(path, "utf8"));

export function report(results, most = 10) {
  const lines = ["| Check | Result | Count |", "| --- | --- | --- |"];
  for (const r of results) lines.push(`| ${r.name} | ${r.pass ? "Pass" : "**Fail**"} | ${r.count} |`);
  for (const r of results.filter((r) => !r.pass)) {
    lines.push("", `${r.name}:`, ...r.problems.slice(0, most).map((p) => `- ${p}`));
    if (r.problems.length > most) lines.push(`- and ${r.problems.length - most} more`);
  }
  return lines.join("\n");
}

if (process.argv[1] && import.meta.url === pathToFileURL(process.argv[1]).href) {
  const [listPath, filePath, againPath] = process.argv.slice(2);
  if (!filePath) {
    console.error("node check.mjs <list.json> <export.json> [<export of the imported copy>.json]");
    process.exit(2);
  }
  const [list, file] = [read(listPath), read(filePath)];
  const results = check(file, list, againPath ? read(againPath) : null);
  console.log(report(results));
  if (!againPath) console.log("\nExport wasn’t checked: give the imported copy’s export too.");
  const { concepts, links } = sample(file, list);
  console.log(`\nRead the start and: ${concepts.join("; ")}.`);
  if (links.length) console.log(`\nJudge these Cross-links:\n${links.map((l) => `- ${l}`).join("\n")}`);
  process.exitCode = results.every((r) => r.pass) ? 0 : 1;
}
