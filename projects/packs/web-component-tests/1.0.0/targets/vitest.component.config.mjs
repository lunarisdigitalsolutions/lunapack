import { defineProject } from 'vitest/config'

// Vitest does not pass the settings of vitest.config.mjs on to this file.
export default defineProject({
  // Add the Vite plugin of your framework here, so that Vitest can read its
  // components.
  plugins: [],
  test: {
    name: 'component',
    environment: 'jsdom',
    include: ['**/*.component.{test,spec}.{js,mjs,cjs,jsx,ts,mts,cts,tsx}'],
    exclude: ['**/node_modules/**', '**/dist/**', 'tests/e2e/**']
  }
})
