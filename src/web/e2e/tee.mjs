// Passes what it reads on, and writes it to the file named too, as Unix's tee does: Windows has no tee. The Links
// server's log goes through it in playwright.config.ts, so that e2e/email.spec.ts can read its setup link.
import { createWriteStream } from "node:fs";

const file = createWriteStream(process.argv[2]);
process.stdin.on("data", (chunk) => {
  process.stdout.write(chunk);
  file.write(chunk);
});
process.stdin.on("end", () => file.end());
