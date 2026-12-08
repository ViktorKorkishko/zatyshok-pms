import react from '@vitejs/plugin-react'
import { defineConfig } from 'vitest/config'

// In development the API runs on http://localhost:5084 (README); in production nginx serves the built SPA and
// passes /api to the API, so the SPA always calls its own origin and needs no CORS.
const apiUrl = process.env.ZATYSHOK_API_URL ?? 'http://localhost:5084'

export default defineConfig({
  plugins: [react()],
  server: { port: 5174, strictPort: true, proxy: { '/api': apiUrl } },
  preview: { port: 4173, proxy: { '/api': apiUrl } },
  test: {
    environment: 'jsdom',
    setupFiles: ['./src/test/setup.ts'],
    include: ['src/**/*.test.{ts,tsx}'],
    restoreMocks: true,
    unstubGlobals: true,
  },
})
