import { defineConfig } from 'eslint/config'

import base from './eslint.base.mjs'

// Add the plugin of your framework and the rules of this project after "base".
export default defineConfig(base)
