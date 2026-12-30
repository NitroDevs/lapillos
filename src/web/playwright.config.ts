import { tmpdir } from "node:os";
import { join } from "node:path";
import { fileURLToPath } from "node:url";
import { defineConfig, devices } from "@playwright/test";
import { linksUrl, serverUrl, webUrl } from "./e2e/ports";

const webPort = new URL(webUrl).port;
// Part of the databases' names, as parts of the tests may start in the same moment.
const run = `${webPort}${Date.now()}`;
// Parts side by side share a server built before them.
const built = process.env.LAPILLOS_E2E_BUILT ? "--no-build " : "";

// A new database for each run, so that runs never see each other's journeys. Set once here and inherited by the
// test workers, which read this file again.
process.env.LAPILLOS_E2E_DB ??= join(tmpdir(), `lapillos-e2e-${run}.db`);
// The second server, with sign-in by links and email, has its own database, and its log goes to a file too, where the
// tests read the setup link that makes the first admin.
process.env.LAPILLOS_E2E_LINKS_DB ??= join(
  tmpdir(),
  `lapillos-e2e-links-${run}.db`,
);
process.env.LAPILLOS_E2E_LINKS_LOG ??= join(
  tmpdir(),
  `lapillos-e2e-links-${run}.log`,
);

export default defineConfig({
  testDir: "e2e",
  // The tests share one server and one database.
  workers: 1,
  forbidOnly: !!process.env.CI,
  retries: process.env.CI ? 1 : 0,
  reporter: process.env.CI ? [["list"], ["html", { open: "never" }]] : "list",
  use: {
    baseURL: webUrl,
    trace: "retain-on-failure",
    screenshot: "only-on-failure",
    ...devices["Desktop Chrome"],
  },
  webServer: [
    {
      // The scripted model writes every Concept, so no OpenAI key is needed and nothing is paid for.
      // It also serves the built web app, where there is one, for the test of the content security policy.
      command: `dotnet run --project ../Lapillos --no-launch-profile ${built}-- --webroot "${fileURLToPath(new URL("dist", import.meta.url))}"`,
      url: `${serverUrl}/api/journeys`,
      env: {
        ASPNETCORE_URLS: serverUrl,
        LanguageModel: "Scripted",
        // A second scripted provider, to switch to when the first runs out of credit.
        Scripted__Spare: "true",
        // Fixed passages, so that journeys using Wikipedia never go online.
        Wikipedia__Scripted: "true",
        // Made-up pages for any address a reader gives.
        Sources__Pages__Scripted: "true",
        // A made-up Zotero library, so that the choice is offered and nothing goes online.
        Zotero__Scripted: "true",
        // A small made-up Plex server: films, music and home videos.
        Sources__Plex__Scripted: "true",
        // Made-up films, shows and people, with nothing asked of Wikidata or TVmaze.
        Sources__FilmsTv__Scripted: "true",
        // Agents over MCP, which may write.
        Mcp__Enabled: "true",
        Mcp__Write: "true",
        // Explore may be left to the reader's own agent.
        Mcp__Asks: "true",
        Database__Path: process.env.LAPILLOS_E2E_DB,
      },
      reuseExistingServer: false,
      timeout: 180_000,
    },
    {
      // Sign-in by links, with email sent to Mailpit, a mail server for tests, on this computer: e2e/email.spec.ts.
      // Started after the first server has built the project, so it only runs it. It serves the built web app, as the
      // links in its emails lead to its own address.
      command: `dotnet run --project ../Lapillos --no-launch-profile --no-build -- --webroot "${fileURLToPath(new URL("dist", import.meta.url))}" 2>&1 | node e2e/tee.mjs "${process.env.LAPILLOS_E2E_LINKS_LOG}"`,
      url: `${linksUrl}/api/sign-in`,
      env: {
        ASPNETCORE_URLS: linksUrl,
        LanguageModel: "Scripted",
        Wikipedia__Scripted: "true",
        Database__Path: process.env.LAPILLOS_E2E_LINKS_DB,
        SignIn__Mode: "Links",
        SignIn__PublicUrl: linksUrl,
        Email__Smtp__Host: "localhost",
        Email__Smtp__Port: "1025",
        Email__Smtp__Tls: "None",
        Email__Smtp__From: "Lapillos <lapillos@example.test>",
      },
      reuseExistingServer: false,
      timeout: 120_000,
    },
    {
      command: `node node_modules/vite/bin/vite.js --port ${webPort} --strictPort`,
      url: webUrl,
      env: {
        LAPILLOS_SERVER: serverUrl,
        LAPILLOS_VITE_CACHE: `node_modules/.vite-e2e-${webPort}`,
      },
      reuseExistingServer: false,
    },
  ],
});
