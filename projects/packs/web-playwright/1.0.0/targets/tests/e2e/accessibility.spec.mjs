import { test } from '@playwright/test'

import { expectNoAxeViolations } from '../../eng/testing/axe.cjs'

test(
  'axe finds no accessibility problem on the start page',
  { tag: '@core' },
  async ({ page }) => {
    await page.goto('./')

    await expectNoAxeViolations(page)
  }
)
