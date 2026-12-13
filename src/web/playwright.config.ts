import { tmpdir } from "node:os";
import { join } from "node:path";
import { fileURLToPath } from "node:url";
import { defineConfig, devices } from "@playwright/test";

// A new database for each run, so that runs never see each other's journeys. Set once here and inherited by the
// test workers, which read this file again.
process.env.LAPILLOS_E2E_DB ??= join(tmpdir(), `lapillos-e2e-${Date.now()}.db`);

export default defineConfig({
  testDir: "e2e",
  // The tests share one server and one database.
  workers: 1,
  forbidOnly: !!process.env.CI,
  retries: process.env.CI ? 1 : 0,
  reporter: process.env.CI ? [["list"], ["html", { open: "never" }]] : "list",
  use: {
    baseURL: "http://localhost:5183",
    trace: "retain-on-failure",
    screenshot: "only-on-failure",
    ...devices["Desktop Chrome"],
  },
  webServer: [
    {
      // The scripted model writes every Concept, so no OpenAI key is needed and nothing is paid for.
      // It also serves the built web app, where there is one, for the test of the content security policy.
      command: `dotnet run --project ../Lapillos --no-launch-profile -- --webroot "${fileURLToPath(new URL("dist", import.meta.url))}"`,
      url: "http://localhost:5180/api/journeys",
      env: {
        ASPNETCORE_URLS: "http://localhost:5180",
        LanguageModel: "Scripted",
        // A second scripted provider, to switch to when the first runs out of credit.
        Scripted__Spare: "true",
        // Fixed passages, so that journeys using Wikipedia never go online.
        Wikipedia__Scripted: "true",
        // A made-up Zotero library, so that the choice is offered and nothing goes online.
        Zotero__Scripted: "true",
        Database__Path: process.env.LAPILLOS_E2E_DB,
      },
      reuseExistingServer: false,
      timeout: 180_000,
    },
    {
      command: "npm run dev",
      url: "http://localhost:5183",
      reuseExistingServer: false,
    },
  ],
});
