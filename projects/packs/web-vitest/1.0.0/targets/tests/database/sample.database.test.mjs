// A sample. Replace it with tests that use your own data access code.
// This tier runs only when TEST_DATABASE_URL is set.
import { once } from 'node:events'
import { connect } from 'node:net'
import { expect, test } from 'vitest'

test('the test database accepts connections', async () => {
  const { hostname, port } = new URL(process.env.TEST_DATABASE_URL)

  const socket = connect(Number(port), hostname)
  await once(socket, 'connect')

  expect(socket.remotePort).toBe(Number(port))
  socket.destroy()
})
