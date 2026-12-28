// Checks a page with axe. A tool finds only some accessibility problems, so a
// check that passes does not mean that the page is accessible.
//
// This is a CommonJS file, because Playwright can load it from every test: one
// in TypeScript cannot import an .mjs file when package.json has no
// "type": "module".
const { AxeBuilder } = require('@axe-core/playwright')
const { expect, test } = require('@playwright/test')

const ruleSets = ['wcag2a', 'wcag2aa', 'wcag21a', 'wcag21aa', 'wcag22aa']

// Checks the page in its current state. "include" limits the check to a part
// of the page, and "disableRules" names rules that do not run. Give a reason
// in the test for each rule that you turn off.
exports.expectNoAxeViolations = async function expectNoAxeViolations(
  page,
  { include, disableRules = [] } = {}
) {
  const builder = new AxeBuilder({ page })
    .withTags(ruleSets)
    .disableRules(disableRules)
  if (include) {
    builder.include(include)
  }
  const { violations, incomplete } = await builder.analyze()

  // "incomplete" has the elements that a person must look at.
  await test.info().attach('axe-results', {
    body: JSON.stringify({ violations, incomplete }, null, 2),
    contentType: 'application/json'
  })
  const findings = violations.map(
    ({ id, help, nodes }) =>
      `${id}: ${help} (${nodes.map(({ target }) => target.join(' ')).join(', ')})`
  )
  expect(findings, 'accessibility problems that axe found').toEqual([])
}
