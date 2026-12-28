import type { Page } from '@playwright/test'

export interface AxeOptions {
  /** A CSS selector. Only this part of the page is checked. */
  include?: string
  /** The IDs of axe rules that do not run. */
  disableRules?: string[]
}

/** Fails the test when axe finds a problem on the page in its current state. */
export function expectNoAxeViolations(
  page: Page,
  options?: AxeOptions
): Promise<void>
