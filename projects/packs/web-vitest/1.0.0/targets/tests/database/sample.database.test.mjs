// A sample. Replace it with tests that use your own data access code.
// This tier runs only when TEST_DATABASE_URL is set.
import { once } from 'node:events'
import { connect } from 'node:net'
import { expect, test } from 'vitest'

// The ports of an address that names none.
const defaultPorts = {
  'mariadb:': 3306,
  'mongodb:': 27017,
  'mysql:': 3306,
  'postgres:': 5432,
  'postgresql:': 5432,
  'redis:': 6379,
  'sqlserver:': 1433
}

// The messages never have the address, because it can have a password.
function databaseAddress() {
  const url = URL.parse(process.env.TEST_DATABASE_URL)
  const port = Number(url?.port) || defaultPorts[url?.protocol]
  if (!url?.hostname || !port) {
    throw new Error('Give TEST_DATABASE_URL a host and a port.')
  }
  return { host: url.hostname.replace(/^\[|\]$/g, ''), port }
}

test('the test database accepts connections', async () => {
  const { host, port } = databaseAddress()

  const socket = connect(port, host)
  await once(socket, 'connect')

  expect(socket.remotePort).toBe(port)
  socket.destroy()
})
