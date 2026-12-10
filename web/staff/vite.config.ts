import { readFileSync } from 'node:fs'
import react from '@vitejs/plugin-react'
import { defineConfig } from 'vitest/config'

// The version of the release (package.json, CHANGELOG.md): the workplace shows it, so that a report of an error
// says which release it is about.
const { version } = JSON.parse(readFileSync(new URL('./package.json', import.meta.url), 'utf-8')) as { version: string }

// In development the API runs on http://localhost:5084 (README); in production nginx serves the built SPA and
// passes /api to the API, so the SPA always calls its own origin and needs no CORS.
const apiUrl = process.env.ZATYSHOK_API_URL ?? 'http://localhost:5084'

export default defineConfig({
  plugins: [react()],
  define: { __APP_VERSION__: JSON.stringify(version) },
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
