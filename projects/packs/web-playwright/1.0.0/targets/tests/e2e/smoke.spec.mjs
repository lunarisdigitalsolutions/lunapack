import { expect, test } from '@playwright/test'

test(
  'the start page loads without an error',
  { tag: ['@core', '@smoke'] },
  async ({ page }) => {
    const problems = []
    page.on('pageerror', (error) => problems.push(error.message))
    // For example a script that the page names and the build did not write.
    page.on('response', (response) => {
      if (response.status() >= 400) {
        problems.push(`${response.status()} ${response.url()}`)
      }
    })

    await page.goto('./')

    await expect(page).toHaveTitle(/\S/)
    expect(problems).toEqual([])
  }
)
