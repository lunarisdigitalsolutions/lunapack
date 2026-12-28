// Warns when a second Playwright configuration makes Playwright ignore one.
import { existsSync } from 'node:fs'

// The order in which Playwright looks for its configuration.
const [used, ...ignored] = ['ts', 'js', 'mts', 'mjs', 'cts', 'cjs']
  .map((extension) => `playwright.config.${extension}`)
  .filter((file) => existsSync(file))

if (ignored.length > 0) {
  console.warn(
    `Warning: Playwright reads ${used} and ignores ${ignored.join(', ')}. ` +
      'Keep one file: move your settings into it, and delete the others.'
  )
}
