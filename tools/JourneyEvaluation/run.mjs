// Plans or writes one journey with the model the server is set to. THIS SPENDS MONEY, unless that model is the scripted one.
import { appendFileSync, existsSync, mkdirSync, writeFileSync } from "node:fs";
import { read } from "./check.mjs";

const [step, server, name, folder, model, cap, stopAt, dates] = process.argv.slice(2);
if (!["plan", "write"].includes(step) || !(Number(cap) > 0) || !(Number(stopAt) > 0) || ![undefined, "dates"].includes(dates)) {
  console.error("node run.mjs <plan|write> <server> <list> <folder> <model> <the server's Daily cap> <pause at, in USD> [dates]");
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
  if (!response.ok) throw new Error(`${method} ${path}: ${response.status} ${text.slice(0, 500)}`);
  return JSON.parse(text);
}

// Nothing is asked of a model until the server is seen to have the right one, and the cap.
const { current, models } = await ask("/api/models");
const using = models.find((m) => m.provider === current);
if (using?.model !== model || using.state !== "Ready") throw new Error(`The server has ${JSON.stringify(using)}, not ${model}.`);
const { dailyCap } = await ask("/api/admin/costs");
if (dailyCap?.amount !== Number(cap)) throw new Error(`The server’s Daily cap is ${dailyCap?.amount ?? "not set"}, not ${cap}.`);
const lists = ["colonies", "mathematics", "presidency", "elements"].map((n) => read(new URL(`${n}.json`, import.meta.url)).concept);
for (const archived of [false, true]) {
  const { journeys } = await ask(`/api/journeys?archived=${archived}`);
  if (!journeys.every((j) => lists.includes(j.name))) throw new Error("The server has other journeys. Give it a database of its own.");
}

mkdirSync(folder, { recursive: true });
const at = (file) => `${folder}/${name}${file}`;
const save = (file, value) => writeFileSync(at(file), JSON.stringify(value, null, 1));
const list = read(new URL(`${name}.json`, import.meta.url));
const began = Date.now();
const seconds = () => Math.round((Date.now() - began) / 1000);

if (step === "plan") {
  if (existsSync(at("-plan.json"))) throw new Error("There is a plan already. Move it away to pay for another.");
  const plan = await ask("/api/journeys/plan", "POST", {
    concept: list.concept, goal: list.goal, approach: list.approach, grouping: list.grouping, ...list.limits,
  });
  save("-plan.json", { ...plan, seconds: seconds() });
  console.log(JSON.stringify({ seconds: seconds(), planningCost: plan.planningCost, preview: plan.preview }, null, 1));
} else {
  const { request, map } = read(at("-plan.json"));
  if (existsSync(at("-id.json"))) throw new Error("It was begun already. Go on with it in the app.");
  const { id } = await ask("/api/journeys/planned", "POST", {
    request, map, sources: ["wikipedia"], detailed: list.detailed, stopAt: Number(stopAt), dates: !!dates,
  });
  save("-id.json", { id });
  let plan;
  let steps = 0;
  do {
    const from = Date.now();
    plan = await ask(`/api/journeys/${id}/plan/next`, "POST", { retry: false });
    if (plan.busy) {
      // Something else is writing it. Asking again at once would only use up the steps.
      await new Promise((resolve) => setTimeout(resolve, 2000));
    }
    const written = plan.concepts.filter((c) => c.state === "Written").length;
    const line = `${++steps}: ${written} of ${plan.concepts.length} written${plan.dates ? `, ${plan.dates.tried} looked through for dates` : ""}, ${((Date.now() - from) / 1000).toFixed(1)} s, $${plan.spent?.toFixed(4)}${plan.stopped ? `. ${plan.stopped}` : ""}`;
    appendFileSync(at("-log.txt"), `${line}\n`);
    console.log(line);
  } while (!plan.stopped && (!plan.linked || plan.busy || plan.dates?.more) && steps < 250);
  save("-progress.json", { ...plan, seconds: seconds() });
  save(".json", await ask(`/api/journeys/${id}/export`));
  save("-costs.json", await ask(`/api/journeys/${id}/costs`));
  if (dates) save("-timeline.json", await ask(`/api/journeys/${id}/timeline`));
  console.log(`${plan.finished ? "Finished" : "Not finished"} in ${seconds()} s.`);
  process.exitCode = plan.finished ? 0 : 1;
}
