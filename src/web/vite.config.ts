import react from "@vitejs/plugin-react";
import { defineConfig } from "vite";

export default defineConfig({
  plugins: [react()],
  server: {
    // Hot reloading restarts an open journey, which repeats its paid AI call. Reload the page instead.
    hmr: false,
    // /mcp too, so the command an agent token gives works against the dev server.
    proxy: { "/api": "http://localhost:5180", "/mcp": "http://localhost:5180" },
  },
});
