// A sample. Replace it with tests of your own code.
import { afterEach, beforeEach, expect, test, vi } from 'vitest'

beforeEach(() => {
  vi.useFakeTimers()
})

afterEach(() => {
  vi.useRealTimers()
})

test.each([
  { now: '2028-02-29T12:00:00Z', day: '2028-02-29' },
  { now: '2030-12-31T23:59:59Z', day: '2030-12-31' }
])('a fixed clock gives the day $day', ({ now, day }) => {
  vi.setSystemTime(now)

  const today = new Date().toISOString().slice(0, 10)

  expect(today).toBe(day)
})
