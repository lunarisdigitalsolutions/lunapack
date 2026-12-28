// The shared test tiers. Change settings for this project in vitest.config.mjs.
import { existsSync } from 'node:fs'
import { join } from 'node:path'
import { configDefaults, defineConfig } from 'vitest/config'

const { argv, env } = process
const endings = '{test,spec}.{js,mjs,cjs,jsx,ts,mts,cts,tsx}'
const databaseTests = `**/*.database.${endings}`
const liveTests = `**/*.live.${endings}`
const componentTests = `**/*.component.${endings}`

// The end-to-end tests belong to another tool.
const exclude = [...configDefaults.exclude, '**/dist/**', 'tests/e2e/**']

const componentConfig = 'vitest.component.config.mjs'
const hasComponentTier = existsSync(join(import.meta.dirname, componentConfig))

const isPullRequest =
  env.GITHUB_EVENT_NAME?.startsWith('pull_request') ||
  env.BUILD_REASON === 'PullRequest'
const runsLiveTests = env.TEST_LIVE === 'true'
if (runsLiveTests && isPullRequest) {
  throw new Error('Live tests do not run on a pull request. Unset TEST_LIVE.')
}

// Names the setting when somebody asks for a tier that is not selected.
const asksFor = (tier) =>
  argv.includes(`--project=${tier}`) ||
  argv[argv.indexOf('--project') + 1] === tier
if (asksFor('database') && !env.TEST_DATABASE_URL) {
  throw new Error('Set TEST_DATABASE_URL to the address of a test database.')
}
if (asksFor('live') && !runsLiveTests) {
  throw new Error('Set TEST_LIVE to "true" to call external services.')
}

const unit = {
  test: {
    name: 'unit',
    include: [`**/*.${endings}`],
    // Without a component tier, its files run here and are not lost.
    exclude: [
      ...exclude,
      databaseTests,
      liveTests,
      ...(hasComponentTier ? [componentTests] : [])
    ],
    // A unit test that takes longer is marked in the report.
    slowTestThreshold: 100
  }
}
const database = {
  test: { name: 'database', include: [databaseTests], exclude }
}
const live = {
  test: { name: 'live', include: [liveTests], exclude, testTimeout: 30_000 }
}

export default defineConfig({
  test: {
    projects: [
      unit,
      ...(hasComponentTier ? [`./${componentConfig}`] : []),
      // The tests in these tiers need something outside of the repository.
      ...(env.TEST_DATABASE_URL ? [database] : []),
      ...(runsLiveTests ? [live] : [])
    ],
    // A report without a limit. The text report shows branches next to lines.
    coverage: {
      provider: 'v8',
      reporter: ['text', 'html', 'lcov', 'json-summary']
    }
  }
})
