import { defineConfig, mergeConfig } from 'vitest/config'

import base from './vitest.base.mjs'

// Add the plugins, aliases, and settings of this project here.
export default mergeConfig(
  base,
  defineConfig({
    test: {
      coverage: {
        // Lists files without any test in the report as well.
        include: ['src/**/*.{js,mjs,cjs,jsx,ts,mts,cts,tsx}']
      }
    }
  })
)
