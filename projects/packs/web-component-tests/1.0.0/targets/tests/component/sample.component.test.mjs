// A sample without a framework. Replace it with tests of your own components,
// and render them with the Testing Library package of your framework.
import { screen } from '@testing-library/dom'
import { userEvent } from '@testing-library/user-event'
import { afterEach, expect, test } from 'vitest'

function renderCounter() {
  document.body.innerHTML =
    '<button type="button">Add</button><output>0</output>'
  const total = screen.getByRole('status')
  screen.getByRole('button', { name: 'Add' }).addEventListener('click', () => {
    total.textContent = String(Number(total.textContent) + 1)
  })
}

afterEach(() => {
  document.body.replaceChildren()
})

test('a click on the button raises the total', async () => {
  renderCounter()

  await userEvent.click(screen.getByRole('button', { name: 'Add' }))

  expect(screen.getByRole('status').textContent).toBe('1')
})
