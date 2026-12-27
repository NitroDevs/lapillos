// Runs the end-to-end tests in four parts side by side, each with its own servers, ports and databases:
//   npm run e2e:parts
// What follows "--" goes to Playwright in each part. A part's own tests still run one at a time.
import { spawn, spawnSync } from "node:child_process";
import { mkdirSync, rmSync } from "node:fs";
import { dirname, join } from "node:path";
import { fileURLToPath } from "node:url";

const PARTS = 4;
const web = dirname(dirname(fileURLToPath(import.meta.url)));
const playwright = join(web, "node_modules/@playwright/test/cli.js");

// Built once here, as builds side by side would write the same files.
const built = spawnSync("dotnet", ["build", "../Lapillos"], {
  cwd: web,
  stdio: "inherit",
});
if (built.status !== 0) process.exit(built.status ?? 1);

// The databases go on the checkout's disk. Every save waits for the disk, and eight servers saving to a busy system disk
// stood still for long enough to fail tests. Each part has its own folder, as Playwright keeps a cache there too, and two
// writing the same file in it stops one of them.
const temp = join(web, "node_modules/.e2e-parts");
rmSync(temp, { recursive: true, force: true });

const run = (part) =>
  new Promise((done) => {
    const started = Date.now();
    const own = join(temp, String(part));
    mkdirSync(own, { recursive: true });
    const test = spawn(
      process.execPath,
      [
        playwright,
        "test",
        `--shard=${part}/${PARTS}`,
        `--output=test-results/part-${part}`,
        ...process.argv.slice(2),
      ],
      {
        cwd: web,
        env: {
          ...process.env,
          LAPILLOS_E2E_PORTS: String(part * 10),
          LAPILLOS_E2E_BUILT: "true",
          TEMP: own,
          TMP: own,
          TMPDIR: own,
          PLAYWRIGHT_HTML_OUTPUT_DIR: `playwright-report/part-${part}`,
        },
      },
    );
    let said = "";
    for (const stream of [test.stdout, test.stderr])
      stream.on("data", (words) => (said += words));
    test.on("close", (code) => {
      const seconds = Math.round((Date.now() - started) / 1000);
      console.log(`\n==== Part ${part} of ${PARTS}, ${seconds} s\n${said}`);
      done(code ?? 1);
    });
  });

const codes = await Promise.all(
  Array.from({ length: PARTS }, (_, i) => run(i + 1)),
);
const failed = codes.flatMap((code, i) => (code ? [i + 1] : []));
console.log(
  failed.length
    ? `\nFailed: part ${failed.join(", ")}.`
    : "\nEvery part passed.",
);
process.exitCode = failed.length ? 1 : 0;
