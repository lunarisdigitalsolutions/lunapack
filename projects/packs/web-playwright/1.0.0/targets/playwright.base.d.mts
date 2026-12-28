import type { PlaywrightTestConfig } from '@playwright/test'

export interface ConfigOptions {
  /** The built output, or the command and address of a server of your own. */
  build:
    | { directory: string; singlePage?: boolean }
    | { command: string; url: string }
  /** The development server, used with E2E_SERVER=dev. */
  dev: { command: string; url: string }
  browsers?: ('chromium' | 'firefox' | 'webkit')[]
}

/** The shared Playwright settings. */
export function createConfig(options: ConfigOptions): PlaywrightTestConfig
