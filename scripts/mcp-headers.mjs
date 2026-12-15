// The headers for .mcp.json's lapillos server: Claude Code runs this as its headersHelper and sends what it prints. The
// agent token comes from LAPILLOS_MCP_TOKEN in the repository's .env, which git ignores, so the token stays out of the
// repo. See docs/mcp-server.md, "From this repository".
import { readFileSync } from "node:fs";

const envFile = new URL("../.env", import.meta.url);
let text;
try {
  text = readFileSync(envFile, "utf8");
} catch {
  console.error(
    "No .env in the repository: copy .env.example to .env and set LAPILLOS_MCP_TOKEN.",
  );
  process.exit(1);
}

const line = text
  .split(/\r?\n/)
  .find((l) => /^\s*LAPILLOS_MCP_TOKEN\s*=/.test(l));
const token = line
  ?.slice(line.indexOf("=") + 1)
  .trim()
  .replace(/^(["'])(.*)\1$/, "$2");
if (!token) {
  console.error(
    "Set LAPILLOS_MCP_TOKEN in .env to an agent token made in the app's Menu.",
  );
  process.exit(1);
}

console.log(JSON.stringify({ Authorization: `Bearer ${token}` }));
