// A sample. Replace it with one small test for each external service.
// This tier runs only when TEST_LIVE is "true", and never on a pull request.
import { expect, test } from 'vitest'

// The address of the sandbox of the service.
const service = process.env.SAMPLE_SERVICE_URL

test.skipIf(!service)(
  'the service answers (needs SAMPLE_SERVICE_URL)',
  async () => {
    const response = await fetch(service)

    expect(response.ok).toBe(true)
  }
)
