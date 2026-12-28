// The shared Playwright settings. Change settings for this project in
// playwright.config.mjs.
import { defineConfig, devices } from '@playwright/test'

const { env } = process
const inPipeline = Boolean(env.CI)

const browserSettings = {
  chromium: devices['Desktop Chrome'],
  firefox: devices['Desktop Firefox'],
  webkit: devices['Desktop Safari']
}

// Serves the built output with the server of this repository, or with the
// command of the project.
function buildServer({ directory, singlePage = false, command, url }) {
  if (command) {
    return { command, url, reuseExistingServer: false }
  }
  const port = Number(env.E2E_PORT || 4173)
  const options = singlePage ? ' --single-page' : ''
  return {
    command: `node eng/testing/serve-build.mjs "${directory}" ${port}${options}`,
    url: `http://127.0.0.1:${port}/`,
    // Another server on this port could serve another project.
    reuseExistingServer: false
  }
}

// E2E_BASE_URL names a system that already runs. E2E_SERVER=dev selects the
// development server. Otherwise the tests run against the built output.
function selectTarget({ build, dev }) {
  if (env.E2E_BASE_URL) {
    return { baseURL: env.E2E_BASE_URL }
  }
  if (env.E2E_SERVER && !['build', 'dev'].includes(env.E2E_SERVER)) {
    throw new Error('E2E_SERVER must be "build" or "dev".')
  }
  if (env.E2E_SERVER === 'dev') {
    return {
      baseURL: dev.url,
      webServer: { ...dev, reuseExistingServer: !inPipeline },
      // The smoke tests are about the built output.
      grepInvert: /@smoke/
    }
  }
  const webServer = buildServer(build)
  return { baseURL: webServer.url, webServer }
}

export function createConfig({ build, dev, browsers = ['chromium'] }) {
  const { baseURL, ...target } = selectTarget({ build, dev })
  return defineConfig({
    ...target,
    testDir: './tests/e2e',
    outputDir: './test-results',
    fullyParallel: true,
    forbidOnly: inPipeline,
    // A test that passes only sometimes is a defect to correct.
    retries: 0,
    reporter: [
      ['list'],
      ['html', { open: 'never', outputFolder: 'playwright-report' }]
    ],
    use: {
      baseURL,
      trace: 'retain-on-failure',
      screenshot: 'only-on-failure'
    },
    projects: browsers.map((name) => ({ name, use: browserSettings[name] }))
  })
}
