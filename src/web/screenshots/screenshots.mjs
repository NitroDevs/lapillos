// Takes the README's screenshots, into docs/screenshots.
//
//   npm run screenshots            takes the screenshots, of the sample journeys built before
//   npm run screenshots -- --build builds the sample journeys first, which is paid for
//
// The sample journeys (samples.mjs) are written by the AI provider the server is set up with, which costs about 40
// cents, and kept in src/Lapillos/data/showcase.db, which git ignores. They are built only when asked. The screenshots are taken from a copy, with the scripted
// model, so taking them again costs nothing. They are taken signed in, as the owner of the samples, with two more
// People and an invite, so that the menu shows People, You and Share.

import { spawn, spawnSync } from "node:child_process";
import {
  existsSync,
  mkdtempSync,
  readdirSync,
  rmSync,
  writeFileSync,
} from "node:fs";
import { tmpdir } from "node:os";
import { dirname, join, resolve } from "node:path";
import { DatabaseSync } from "node:sqlite";
import { fileURLToPath } from "node:url";
import { chromium, request } from "@playwright/test";
import { createLogger, createServer } from "vite";
import { dates, samples } from "./samples.mjs";

const repo = resolve(dirname(fileURLToPath(import.meta.url)), "../../..");
const server = join(repo, "src/Lapillos");
const showcase = join(server, "data/showcase.db");
const out = join(repo, "docs/screenshots");
// Away from the ports used in development and by the end-to-end tests.
const API_PORT = Number(process.env.SCREENSHOTS_API_PORT ?? 5190);
const WEB_PORT = 5193;
const api = `http://localhost:${API_PORT}`;
const web = `http://localhost:${WEB_PORT}`;

// Chromium as Playwright installs it, or a browser that is here already, such as msedge.
const browserOptions = { channel: process.env.SCREENSHOTS_BROWSER };

const log = (...args) => console.log(new Date().toLocaleTimeString(), ...args);

// ---- Running the app

async function runApp(database, env) {
  log(`starting the server on ${database}`);
  const dotnet = spawn(
    "dotnet",
    ["run", "--project", server, "--no-launch-profile"],
    {
      env: {
        ...process.env,
        ASPNETCORE_URLS: api,
        Database__Path: database,
        ...env,
      },
      stdio: ["ignore", "pipe", "pipe"],
      detached: process.platform !== "win32",
    },
  );
  let output = "";
  dotnet.stdout.on("data", (d) => (output += d));
  dotnet.stderr.on("data", (d) => (output += d));
  let exited = false;
  dotnet.on("exit", () => (exited = true));
  const stopServer = () => {
    if (exited) return;
    if (process.platform === "win32")
      spawnSync("taskkill", ["/pid", String(dotnet.pid), "/t", "/f"]);
    else process.kill(-dotnet.pid);
  };
  process.on("exit", stopServer);

  for (const started = Date.now(); ;) {
    if (exited) throw new Error(`The server stopped:\n${output}`);
    if (Date.now() - started > 180_000)
      throw new Error(`The server didn't start:\n${output}`);
    try {
      if ((await fetch(`${api}/health`)).ok) break;
    } catch {
      // Not listening yet.
    }
    await new Promise((r) => setTimeout(r, 500));
  }

  // The browser's harmless "ResizeObserver loop" warnings, which the dev server repeats, are left out.
  const logger = createLogger("warn");
  const error = logger.error.bind(logger);
  logger.error = (message, options) =>
    message.includes("ResizeObserver loop") || error(message, options);
  const vite = await createServer({
    root: join(repo, "src/web"),
    customLogger: logger,
    server: { port: WEB_PORT, strictPort: true, proxy: { "/api": api } },
  });
  await vite.listen();
  return {
    output: () => output,
    stop: async () => {
      await vite.close();
      stopServer();
      // Let go of the database before it is read.
      // Set when the server's process exits.
      // oxlint-disable-next-line no-unmodified-loop-condition
      while (!exited) await new Promise((r) => setTimeout(r, 100));
    },
  };
}

// ---- Building the sample journeys

/** The migration every database the server can upgrade begins with. */
const migration = () =>
  readdirSync(join(server, "Migrations"))
    .find((f) => /^\d+_\w+\.cs$/.test(f) && !f.endsWith(".Designer.cs"))
    ?.replace(/\.cs$/, "");

/** Why the samples can't be used as they are, or null. The server upgrades older ones itself. */
function needsBuilding() {
  if (!existsSync(showcase)) return `${showcase} is missing`;
  const db = new DatabaseSync(showcase, { readOnly: true });
  try {
    const built = db
      .prepare("SELECT MigrationId FROM __EFMigrationsHistory")
      .all()
      .map((r) => r.MigrationId);
    return built.includes(migration())
      ? null
      : `they are from before ${migration()}, and can't be upgraded`;
  } finally {
    db.close();
  }
}

async function call(path, init = {}) {
  const response = await fetch(`${api}/api/journeys${path}`, {
    ...init,
    headers: {
      "Content-Type": "application/json",
      "X-Requested-With": "XMLHttpRequest",
    },
    body: init.json === undefined ? undefined : JSON.stringify(init.json),
  });
  if (!response.ok)
    throw new Error(
      `${init.method ?? "GET"} ${path} answered ${response.status}`,
    );
  return response;
}

/** Asks for writing and waits until it is all written and saved. */
async function ask(journeyId, conceptId, kind, json) {
  const text = await (
    await call(`/${journeyId}/concepts/${conceptId}/${kind}`, {
      method: "POST",
      json,
    })
  ).text();
  const events = text
    .split("\n")
    .filter(Boolean)
    .map((line) => JSON.parse(line));
  const failed = events.find((e) => e.type === "error");
  if (failed) throw new Error(`${kind} failed: ${failed.message}`);
  if (events.at(-1)?.type !== "done")
    throw new Error(`${kind} stopped before it was done`);
}

const journeyOf = async (id) => (await call(`/${id}`)).json();

async function untilWritten(journeyId) {
  for (
    const started = Date.now();
    Date.now() - started < 120_000;
    await new Promise((r) => setTimeout(r, 1000))
  )
    if (!(await journeyOf(journeyId)).concepts.some((c) => c.writing)) return;
  throw new Error("Still writing after two minutes");
}

/** Selects the first of these words found in the Concept's first Section, as a reader's drag would. */
async function highlight(page, journeyId, words) {
  await page.goto(`${web}/journeys/${journeyId}`);
  const card = page.locator('article.card[aria-hidden="false"]');
  await card.locator(".text > section").first().waitFor();
  const found = await card
    .locator(".text > section")
    .first()
    .evaluate((section, words) => {
      for (const word of words) {
        const walker = document.createTreeWalker(section, NodeFilter.SHOW_TEXT);
        for (let node = walker.nextNode(); node; node = walker.nextNode()) {
          const at = node.textContent.indexOf(word);
          if (at < 0) continue;
          const range = document.createRange();
          range.setStart(node, at);
          range.setEnd(node, at + word.length);
          getSelection().removeAllRanges();
          getSelection().addRange(range);
          return word;
        }
      }
      return null;
    }, words);
  if (!found)
    return log(
      `  none of ${words.join(", ")} is in the text, so nothing is highlighted`,
    );
  log(`  highlighting ${found}`);
  const before = (await journeyOf(journeyId)).concepts.length;
  await card
    .getByRole("button", { name: /^Explore “/ })
    .click({ modifiers: ["Control"] });
  for (
    const started = Date.now();
    (await journeyOf(journeyId)).concepts.length === before;
    await page.waitForTimeout(500)
  )
    if (Date.now() - started > 30_000)
      return log(`  highlighting ${found} made no new topic`);
  await untilWritten(journeyId);
}

async function buildSample(sample, browser) {
  log(`${sample.concept}: starting`);
  const journey = await (
    await call("", {
      method: "POST",
      json: {
        concept: sample.concept,
        useWikipedia: !!sample.wikipedia,
        goal: sample.goal,
      },
    })
  ).json();
  const id = journey.id;
  let here = journey.rootId;
  await ask(id, here, "explore");
  await call(`/${id}/last-read`, { method: "PUT", json: { conceptId: here } });

  const unexplored = async () =>
    (await journeyOf(id)).concepts.filter(
      (c) => c.parentId === here && c.status === "Unexplored",
    );
  for (const step of sample.steps ?? []) {
    if (step.later) {
      const topics = (await unexplored()).slice(0, step.later);
      log(
        `${sample.concept}: for later, ${topics.map((c) => c.name).join(", ")}`,
      );
      await Promise.all(topics.map((c) => ask(id, c.id, "explore")));
    } else if (step.follow) {
      const [topic] = await unexplored();
      log(`${sample.concept}: following ${topic.name}`);
      await ask(id, topic.id, "explore");
      here = topic.id;
      await call(`/${id}/last-read`, {
        method: "PUT",
        json: { conceptId: here },
      });
    } else if (step.back) {
      here = (await journeyOf(id)).concepts.find((c) => c.id === here).parentId;
      await call(`/${id}/last-read`, {
        method: "PUT",
        json: { conceptId: here },
      });
    } else if (step.ask) {
      log(`${sample.concept}: asking ${step.ask}`);
      await ask(id, here, "question", { question: step.ask });
    } else if (step.chat) {
      log(`${sample.concept}: chatting, ${step.chat}`);
      await ask(id, here, "chat", { message: step.chat });
    } else if (step.highlight) {
      const page = await browser.newPage({
        viewport: { width: 1280, height: 800 },
      });
      await highlight(page, id, step.highlight);
      await page.close();
    } else throw new Error(`Unknown step ${JSON.stringify(step)}`);
  }
  if (sample.archived)
    await call(`/${id}/archived`, { method: "PUT", json: { archived: true } });
  log(
    `${sample.concept}: done, ${(await journeyOf(id)).concepts.filter((c) => c.status === "Reading").length} explored`,
  );
  return id;
}

/** Moves every time in a journey by this many seconds. */
function shift(db, journeyId, seconds) {
  const by = `${seconds >= 0 ? "+" : ""}${seconds} seconds`;
  const move = (column) =>
    `${column} = strftime('%Y-%m-%d %H:%M:%f', ${column}, '${by}')`;
  const sections =
    "SELECT s.Id FROM Sections s JOIN Concepts c ON c.Id IN (s.ConceptId, s.EarlierConceptId) WHERE c.JourneyId = $j";
  db.prepare(
    `UPDATE Journeys SET ${move("StartedAt")}, ${move("UpdatedAt")} WHERE Id = $j`,
  ).run({ j: journeyId });
  db.prepare(
    `UPDATE Concepts SET ${move("SuggestedAt")}, ${move("ExploredAt")}, ${move("OpenedAt")} WHERE JourneyId = $j`,
  ).run({ j: journeyId });
  db.prepare(
    `UPDATE CrossLinks SET ${move("CreatedAt")} WHERE JourneyId = $j`,
  ).run({ j: journeyId });
  db.prepare(`UPDATE Visits SET ${move("At")} WHERE JourneyId = $j`).run({
    j: journeyId,
  });
  db.prepare(`UPDATE ModelCalls SET ${move("At")} WHERE JourneyId = $j`).run({
    j: journeyId,
  });
  db.prepare(
    `UPDATE Sections SET ${move("WrittenAt")} WHERE Id IN (${sections})`,
  ).run({ j: journeyId });
  db.prepare(
    `UPDATE Highlights SET ${move("CreatedAt")} WHERE SectionId IN (${sections})`,
  ).run({ j: journeyId });
  db.prepare(
    `UPDATE Passages SET ${move("RetrievedAt")} WHERE SectionId IN (${sections})`,
  ).run({ j: journeyId });
}

const dbId = (id) => id.toUpperCase();

const removeDatabase = (path) => {
  for (const file of [path, `${path}-wal`, `${path}-shm`])
    rmSync(file, { force: true });
};

async function build() {
  // Built aside, so that a build that fails never passes for a finished one.
  const building = join(server, "data/showcase-building.db");
  removeDatabase(building);
  // In development, so that the server reads the AI provider's key from user secrets. The writing limit is raised for
  // the length of the build only.
  const browser = await chromium.launch(browserOptions);
  const app = await runApp(building, {
    ASPNETCORE_ENVIRONMENT: "Development",
    WritingLimit__PerHour: "1000",
    WritingLimit__AtOnce: "6",
  });
  const built = [];
  try {
    // Two journeys at a time, each with up to three requests at once.
    const queue = [...samples];
    await Promise.all(
      [0, 1].map(async () => {
        for (let sample; (sample = queue.shift());)
          built.push({ id: await buildSample(sample, browser), sample });
      }),
    );
  } catch (error) {
    console.error(app.output().split("\n").slice(-40).join("\n"));
    throw error;
  } finally {
    await browser.close();
    await app.stop();
  }

  // Each journey as if last added to daysAgo before the newest.
  const db = new DatabaseSync(building);
  const newest = Date.parse(
    `${db.prepare("SELECT max(UpdatedAt) AS at FROM Journeys").get().at}Z`,
  );
  for (const { id, sample } of built) {
    const updated = Date.parse(
      `${db.prepare("SELECT UpdatedAt FROM Journeys WHERE Id = ?").get(dbId(id)).UpdatedAt}Z`,
    );
    shift(
      db,
      dbId(id),
      Math.round((newest - updated) / 1000 - sample.daysAgo * 86_400),
    );
  }
  removeDatabase(showcase);
  db.exec(`VACUUM INTO '${showcase.replaceAll("'", "''")}'`);
  db.close();
  removeDatabase(building);
  log(`built ${built.length} journeys into ${showcase}`);
}

// ---- Taking the screenshots

/** A copy of the showcase, with the newest journey last added to a minute ago. */
function freshCopy() {
  // In a folder of its own, as the server keeps the example journey's pictures beside it.
  const copy = join(
    mkdtempSync(join(tmpdir(), "lapillos-screenshots-")),
    "lapillos.db",
  );
  const source = new DatabaseSync(showcase, { readOnly: true });
  source.exec(`VACUUM INTO '${copy.replaceAll("'", "''")}'`);
  source.close();
  const db = new DatabaseSync(copy);
  const newest = Date.parse(
    `${db.prepare("SELECT max(UpdatedAt) AS at FROM Journeys").get().at}Z`,
  );
  const by = Math.round((Date.now() - 60_000 - newest) / 1000);
  for (const { Id } of db.prepare("SELECT Id FROM Journeys").all())
    shift(db, Id, by);
  db.close();
  return copy;
}

/** Waits for the setup link the server prints on its first start in a mode with sign-in, and gives its token. */
async function setupToken(app) {
  for (const started = Date.now(); Date.now() - started < 30_000;) {
    const found = /\/setup#([\w-]+)/.exec(app.output());
    if (found) return found[1];
    await new Promise((r) => setTimeout(r, 250));
  }
  throw new Error(`No setup link in the server's log:\n${app.output()}`);
}

/** Sends to the api as whoever the context is signed in as. */
async function send(context, method, path, data) {
  const response = await context.fetch(`${web}/api${path}`, {
    method,
    data,
    headers: { "X-Requested-With": "XMLHttpRequest" },
  });
  if (!response.ok())
    throw new Error(`${method} ${path} answered ${response.status()}`);
  return response.status() === 204 ? null : response.json();
}

async function shoot() {
  const database = freshCopy();
  // Nothing is written while the screenshots are taken, but the scripted model and Wikipedia make sure of it.
  const browser = await chromium.launch(browserOptions);
  const app = await runApp(database, {
    LanguageModel: "Scripted",
    Wikipedia__Scripted: "true",
    Mcp__Enabled: "true",
    Mcp__Write: "true",
    SignIn__Mode: "Links",
    SignIn__PublicUrl: web,
  });
  const settle = (page) => page.waitForTimeout(1700);
  const card = (page) => page.locator('article.card[aria-hidden="false"]');
  // Kept as WebP, which is about a third of the size of a PNG. Playwright takes none, so the browser makes it.
  const encoder = await browser.newPage();
  const shot = async (page, name) => {
    const png = (await page.screenshot()).toString("base64");
    const webp = await encoder.evaluate(async (png) => {
      const image = new Image();
      image.src = `data:image/png;base64,${png}`;
      await image.decode();
      const canvas = new OffscreenCanvas(image.width, image.height);
      canvas.getContext("2d").drawImage(image, 0, 0);
      const file = await canvas.convertToBlob({
        type: "image/webp",
        quality: 0.9,
      });
      return new Uint8Array(await file.arrayBuffer()).toBase64();
    }, png);
    writeFileSync(join(out, `${name}.webp`), Buffer.from(webp, "base64"));
    log(`took ${name}.webp`);
  };

  // Replay waits to be played when motion is reduced, and nothing else moves while the screenshot is taken.
  const desktop = {
    viewport: { width: 1280, height: 800 },
    deviceScaleFactor: 1.5,
    reducedMotion: "reduce",
  };
  const phone = {
    viewport: { width: 390, height: 780 },
    deviceScaleFactor: 2,
    hasTouch: true,
    isMobile: true,
    reducedMotion: "reduce",
  };

  const others = [];
  try {
    // The owner of the samples takes the setup link, and so keeps them. Two more People join, and one invite waits.
    const owner = await browser.newContext(desktop);
    await send(owner.request, "POST", "/invites/accept", {
      token: await setupToken(app),
      name: "Robin",
      email: "robin@example.com",
    });
    for (const [name, role, note] of [
      ["Bea", "reader", "From the book club"],
      ["Kai", "admin", "Helps run the server"],
    ]) {
      const made = await send(owner.request, "POST", "/admin/invites", {
        role,
        note,
      });
      const other = await request.newContext();
      others.push(other);
      await other.fetch(`${web}/api/invites/accept`, {
        method: "POST",
        data: {
          token: made.link.split("#")[1],
          name,
          email: `${name.toLowerCase()}@example.com`,
        },
        headers: { "X-Requested-With": "XMLHttpRequest" },
      });
    }
    await send(owner.request, "POST", "/admin/invites", {
      role: "reader",
      days: 7,
      note: "For Sam, who asked about the map",
    });

    const journeys = (await send(owner.request, "GET", "/journeys")).journeys;
    const journeyId = (name) => {
      const found = journeys.find((j) => j.name === name);
      if (!found) throw new Error(`No sample journey ${name}`);
      return found.id;
    };
    // Coffee is shared with everyone to add to, and has a public link.
    await send(
      owner.request,
      "PUT",
      `/journeys/${journeyId("Coffee")}/sharing`,
      {
        sharing: "edit",
      },
    );
    const publicLink = (
      await send(
        owner.request,
        "PUT",
        `/journeys/${journeyId("Coffee")}/public`,
      )
    ).link;
    const phoneOwner = await browser.newContext({
      ...phone,
      storageState: await owner.storageState(),
    });

    const open = async (context, path) => {
      const page = await context.newPage();
      page.on("pageerror", (e) => log("page error:", e.message));
      await page.goto(path.startsWith("http") ? path : web + path);
      await settle(page);
      // Offered once after signing in by a link in the page, which these didn't, but never in the way.
      const offer = page.getByRole("dialog", {
        name: "Sign in faster next time?",
      });
      if (await offer.isVisible()) await page.keyboard.press("Escape");
      return page;
    };
    /** Opens the journey at its starting Concept. */
    const openJourney = async (context, name) => {
      const id = journeyId(name);
      const { rootId } = await send(context.request, "GET", `/journeys/${id}`);
      const page = await open(context, `/journeys/${id}?concept=${rootId}`);
      await card(page).locator(".text p").first().waitFor();
      // Away from anything that reacts to the pointer.
      await page.mouse.move(5, 400);
      await settle(page);
      return page;
    };
    /** Opens one of the masthead's menus and chooses this. */
    const choose = async (page, menu, item) => {
      await page.getByRole("button", { name: menu, exact: true }).click();
      await page
        .locator(`ul[aria-label="${menu}"]`)
        .getByText(item, { exact: true })
        .click();
      await settle(page);
    };
    /** Scrolls the card's text until this is near its top. */
    const scrollTo = (locator, gap) =>
      locator.evaluate((e, gap) => {
        const text = e.closest(".text:not([hidden])");
        text.scrollTop +=
          e.getBoundingClientRect().top -
          text.getBoundingClientRect().top -
          gap;
      }, gap);

    let page = await openJourney(owner, "Coffee");
    await shot(page, "reading");

    await scrollTo(
      card(page).locator(".text:not([hidden]) > section").last(),
      40,
    );
    await settle(page);
    await shot(page, "question");

    await page.getByRole("button", { name: "Whole map", exact: true }).click();
    await settle(page);
    // Lets go of the Concept the map opened at, so that no stone is dimmed.
    await page.keyboard.press("Escape");
    await page.mouse.move(5, 400);
    await settle(page);
    await shot(page, "map");

    await page.getByRole("button", { name: "Replay" }).click();
    const replay = page.getByRole("region", { name: "Replay" });
    const slider = replay.getByRole("slider", { name: "Step" });
    await slider.fill(
      String(Math.ceil(Number(await slider.getAttribute("max")) * 0.6)),
    );
    await settle(page);
    await shot(page, "replay");

    page = await openJourney(owner, "Coffee");
    await card(page).getByRole("button", { name: "Chat", exact: true }).click();
    await page.getByRole("log").locator(".said.model").first().waitFor();
    await page.mouse.move(5, 400);
    await settle(page);
    await shot(page, "chat");

    page = await openJourney(owner, "Coffee");
    await choose(page, "Journey", "Share…");
    // The public link's address, selected as the dialog opens, would show as a block of blue.
    await page.locator("#share-title").click();
    await settle(page);
    await shot(page, "share");
    await page.keyboard.press("Escape");
    await settle(page);

    await choose(page, "Journey", "Costs of this journey");
    await shot(page, "costs");
    await page.keyboard.press("Escape");
    await settle(page);

    await choose(page, "Menu", "People");
    await shot(page, "people");

    page = await openJourney(owner, "Magna Carta");
    // The second, as the first is often at the very start of the text.
    const cited = card(page).getByRole("button", {
      name: /^Wikipedia passage/,
    });
    await cited.nth((await cited.count()) > 1 ? 1 : 0).click();
    await settle(page);
    await shot(page, "citation");

    await page.keyboard.press("Escape");
    await card(page)
      .getByRole("tab", { name: /^Sources/ })
      .click();
    await page.mouse.move(5, 400);
    await settle(page);
    await shot(page, "sources");

    page = await openJourney(owner, "Coffee");
    await card(page)
      .getByRole("button", { name: "More for this Concept" })
      .click();
    await page.getByText("Merge with another Concept…").click();
    await settle(page);
    await shot(page, "merge");

    page = await open(owner, `/journeys/${journeyId("Coffee")}/overview`);
    await shot(page, "overview");

    // The rest are of the example journey, which has Diagrams, Assets and a Loose topic waiting.
    const example = await send(owner.request, "POST", "/journeys/example");
    const topic = (name) =>
      `/journeys/${example.id}?concept=${example.concepts.find((c) => c.name === name).id}`;
    page = await open(owner, topic("Reading on a phone"));
    await card(page)
      .getByRole("tab", { name: /^Assets/ })
      .click();
    await page.mouse.move(5, 400);
    await settle(page);
    await shot(page, "assets");

    page = await open(owner, topic("Diagrams"));
    await card(page).getByRole("button", { name: "Expand diagram" }).waitFor();
    await page.mouse.move(5, 400);
    await settle(page);
    await shot(page, "diagram");

    page = await open(owner, topic("Lapillos"));
    await page.getByRole("button", { name: "Whole map", exact: true }).click();
    await settle(page);
    await page.keyboard.press("Escape");
    await page.getByRole("button", { name: /^Build a bridge/ }).click();
    await page.mouse.move(5, 400);
    await settle(page);
    await shot(page, "bridge");

    await send(owner.request, "POST", "/me/agent-tokens", {
      name: "Claude Code",
      access: "write",
      days: 90,
      includesPersonal: false,
    });
    page = await open(owner, "/you");
    await page
      .getByRole("heading", { name: "Agent tokens" })
      .scrollIntoViewIfNeeded();
    await settle(page);
    await shot(page, "agents");

    page = await open(owner, "/backup");
    await shot(page, "backup");

    page = await openJourney(owner, "Plate tectonics");
    await shot(page, "goal");

    page = await open(owner, "/journeys");
    await shot(page, "library");
    await page.getByRole("button", { name: /^Archived/ }).click();
    await settle(page);
    await shot(page, "archived");

    page = await open(owner, "/");
    await page.getByLabel("What are you curious about?").fill("Volcanoes");
    await page
      .locator(".start-goal")
      .getByRole("textbox")
      .fill("Plan a trip to see one erupting safely");
    await page.mouse.move(5, 400);
    await settle(page);
    await shot(page, "start");

    // Read by anyone with the link, signed in or not.
    page = await open(await browser.newContext(desktop), publicLink);
    await card(page).locator(".text p").first().waitFor();
    await page.mouse.move(5, 400);
    await settle(page);
    await shot(page, "public");

    page = await openJourney(phoneOwner, "Black holes");
    await shot(page, "phone-reading");
    await scrollTo(
      card(page).getByRole("navigation", { name: "Related topics" }),
      90,
    );
    await settle(page);
    await shot(page, "phone-topics");

    page = await open(phoneOwner, "/journeys");
    await shot(page, "phone-library");

    // Last, as it is a second copy of the journey, given dates by way of its file.
    const file = await send(
      owner.request,
      "GET",
      `/journeys/${journeyId(dates.journey)}/export`,
    );
    const writtenAt = new Date().toISOString();
    const dated = ([name, date]) => ({ name, date, writtenAt });
    for (const [name, events] of Object.entries(dates.events)) {
      const concept = file.concepts.find((c) => c.name === name);
      if (!concept) throw new Error(`No Concept ${name} to date`);
      concept.events = events.map((e) => ({
        ...dated(e),
        visibility: "public",
      }));
    }
    file.eras = dates.eras.map(dated);
    const copy = await send(owner.request, "POST", "/journeys/import", file);
    page = await open(owner, `/journeys/${copy.id}`);
    await page.getByRole("button", { name: "Timeline", exact: true }).click();
    await page.mouse.move(5, 400);
    await settle(page);
    await shot(page, "timeline");
  } finally {
    for (const other of others) await other.dispose();
    await browser.close();
    await app.stop();
    rmSync(dirname(database), { recursive: true, force: true });
  }
}

if (process.argv.includes("--build")) {
  log("building the sample journeys with the AI");
  await build();
} else {
  // Never by itself, as it is paid for.
  const reason = needsBuilding();
  if (reason) {
    console.error(
      `The sample journeys need writing again: ${reason}. Run this with -- --build, which the AI provider charges for: see Screenshots in docs/development.md.`,
    );
    process.exit(1);
  }
}
await shoot();
process.exit(0);
