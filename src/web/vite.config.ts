import { execFileSync } from "node:child_process";
import react from "@vitejs/plugin-react";
import { defineConfig } from "vite";

/**
 * The release this is built from, as "git describe" gives it: a tag, or the last tag and how many commits came since. The
 * image is built without git, so a deploy passes it in as RELEASE. Empty when neither says.
 */
function release() {
  if (process.env.RELEASE !== undefined) return process.env.RELEASE;
  try {
    return execFileSync("git", ["describe", "--tags", "--match", "v*"], {
      encoding: "utf8",
      stdio: ["ignore", "pipe", "ignore"],
    }).trim();
  } catch {
    return "";
  }
}

export default defineConfig({
  define: { "import.meta.env.RELEASE": JSON.stringify(release()) },
  plugins: [react()],
  server: {
    // Hot reloading restarts an open journey, which repeats its paid AI call. Reload the page instead.
    hmr: false,
    // /mcp too, so the command an agent token gives works against the dev server.
    proxy: { "/api": "http://localhost:5180", "/mcp": "http://localhost:5180" },
  },
});
