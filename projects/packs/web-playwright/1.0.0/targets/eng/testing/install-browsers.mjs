// Downloads the browsers of playwright.config.mjs, or Chromium when there is
// no such file. Arguments are passed on to "playwright install".
import { spawnSync } from 'node:child_process'
import { existsSync } from 'node:fs'
import { createRequire } from 'node:module'
import { dirname, join, resolve } from 'node:path'
import { pathToFileURL } from 'node:url'

const configFile = resolve('playwright.config.mjs')
const { projects = [] } = existsSync(configFile)
  ? (await import(pathToFileURL(configFile).href)).default
  : {}
const names = projects.map(
  ({ use }) => use?.browserName ?? use?.defaultBrowserType ?? 'chromium'
)
const browsers = names.length > 0 ? [...new Set(names)] : ['chromium']

const { resolve: find } = createRequire(import.meta.url)
const command = join(dirname(find('@playwright/test/package.json')), 'cli.js')
const { status } = spawnSync(
  process.execPath,
  [command, 'install', ...process.argv.slice(2), ...browsers],
  { stdio: 'inherit' }
)
process.exit(status ?? 1)
