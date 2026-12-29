// Tries the lists and the checks on journeys from the scripted model, which is free. Refuses any other model.
import { mkdirSync, writeFileSync } from "node:fs";
import { check, read, report } from "./check.mjs";

const [server, out, ...names] = process.argv.slice(2);
if (!names.length) {
  console.error("node rehearse.mjs <server> <folder for the files> <list> [<list> ...]");
  process.exit(2);
}
if (!["localhost", "127.0.0.1"].includes(new URL(server).hostname)) throw new Error("Only a server on this computer.");

async function ask(path, method = "GET", body) {
  const response = await fetch(new URL(path, server), {
    method,
    headers: { "Content-Type": "application/json", "X-Requested-With": "XMLHttpRequest" },
    body: body === undefined ? undefined : typeof body === "string" ? body : JSON.stringify(body),
  });
  const text = await response.text();
  if (!response.ok) throw new Error(`${method} ${path}: ${response.status} ${text.slice(0, 300)}`);
  return JSON.parse(text);
}

const models = await ask("/api/models");
if (models.current !== "Scripted") throw new Error(`The server writes with ${JSON.stringify(models.current)}, not the scripted model.`);

mkdirSync(out, { recursive: true });
let failed = false;
for (const name of names) {
  const list = read(new URL(`${name}.json`, import.meta.url));
  // The scripted model plans the same three topics for anything, so the map is made here, in even groups.
  const groups = Math.ceil(list.items.length / Math.min(list.limits.maxWidth, 12));
  const size = Math.ceil(list.items.length / groups);
  const concepts = Array.from({ length: groups }, (_, g) => [
    { name: `Group ${g + 1}`, parent: list.concept, why: "What do these share?" },
    ...list.items.slice(g * size, (g + 1) * size).map((i) => ({ name: i.name, parent: `Group ${g + 1}`, why: "What is it?" })),
  ]).flat();
  const began = Date.now();
  const { id } = await ask("/api/journeys/planned", "POST", {
    request: { concept: list.concept, goal: list.goal, approach: list.approach, grouping: list.grouping, ...list.limits },
    map: {
      approach: list.approach, grouping: list.grouping, reason: "A rehearsal.", detail: "Scripted.",
      crossLinks: list.approach === "Sequence" ? list.items.length - 1 : 1,
      inventory: list.items.map((i) => i.name), concepts, notes: [],
    },
    sources: ["wikipedia"], detailed: list.detailed,
  });
  let plan;
  let steps = 0;
  do {
    plan = await ask(`/api/journeys/${id}/plan/next`, "POST", { retry: false });
    if (plan.stopped) throw new Error(`${name}: ${plan.stopped}`);
  } while (!plan.linked && ++steps < 250);
  const file = await ask(`/api/journeys/${id}/export`);
  const copy = await ask("/api/journeys/import", "POST", JSON.stringify(file));
  const again = await ask(`/api/journeys/${copy.id}/export`);
  writeFileSync(`${out}/${name}.json`, JSON.stringify(file, null, 1));
  writeFileSync(`${out}/${name}-again.json`, JSON.stringify(again, null, 1));
  const results = check(file, list, again);
  failed ||= !plan.finished || results.some((r) => !r.pass);
  console.log(`\n## ${list.concept}: ${plan.finished ? "finished" : "not finished"} in ${Math.round((Date.now() - began) / 1000)} s\n\n${report(results)}`);
}
process.exitCode = failed ? 1 : 0;
