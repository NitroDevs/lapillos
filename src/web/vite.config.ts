import react from '@vitejs/plugin-react';
import { defineConfig } from 'vite';

export default defineConfig({
  plugins: [react()],
  server: {
    // Hot reloading restarts an open journey, which repeats its paid AI call. Reload the page instead.
    hmr: false,
    proxy: { '/api': 'http://localhost:5180' },
  },
});
