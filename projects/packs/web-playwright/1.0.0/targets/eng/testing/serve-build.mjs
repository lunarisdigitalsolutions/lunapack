// Serves a folder of static files for the end-to-end tests. It listens on
// this computer only and is not a server for production.
//
//   node eng/testing/serve-build.mjs <folder> <port> [--single-page]
//
// With --single-page, a path without a file and without a file extension gets
// the start page, as the client handles the routes.
import { createReadStream, statSync } from 'node:fs'
import { createServer } from 'node:http'
import { extname, join, resolve, sep } from 'node:path'

const contentTypes = {
  '.css': 'text/css; charset=utf-8',
  '.gif': 'image/gif',
  '.html': 'text/html; charset=utf-8',
  '.ico': 'image/x-icon',
  '.jpg': 'image/jpeg',
  '.js': 'text/javascript; charset=utf-8',
  '.json': 'application/json',
  '.mjs': 'text/javascript; charset=utf-8',
  '.png': 'image/png',
  '.svg': 'image/svg+xml',
  '.txt': 'text/plain; charset=utf-8',
  '.wasm': 'application/wasm',
  '.webmanifest': 'application/manifest+json',
  '.webp': 'image/webp',
  '.woff2': 'font/woff2'
}

const [folder, port, option] = process.argv.slice(2)
const root = resolve(folder)
const startPage = join(root, 'index.html')
const stat = (path) => statSync(path, { throwIfNoEntry: false })

// Returns the file for a path of a request, or nothing.
function findFile(path) {
  const target = resolve(root, `.${path}`)
  if (target !== root && !target.startsWith(root + sep)) {
    return undefined
  }
  const candidates = path.endsWith('/')
    ? [join(target, 'index.html')]
    : [target, `${target}.html`]
  if (option === '--single-page' && !extname(path)) {
    candidates.push(startPage)
  }
  return candidates.find((file) => stat(file)?.isFile())
}

function readPath(request) {
  try {
    const { pathname } = new URL(request.url, 'http://localhost')
    const path = decodeURIComponent(pathname)
    return path.includes('\0') ? undefined : path
  } catch {
    return undefined
  }
}

function answer(request, response) {
  const path = readPath(request)
  const file = path && findFile(path)
  if (file) {
    const type = contentTypes[extname(file).toLowerCase()]
    response.writeHead(200, {
      'content-type': type ?? 'application/octet-stream'
    })
    createReadStream(file).pipe(response)
    return
  }
  // The links of a page in a folder need the slash at the end.
  if (path && findFile(`${path}/`)) {
    response.writeHead(302, { location: `${encodeURI(path)}/` }).end()
    return
  }
  response.writeHead(404, { 'content-type': 'text/plain' }).end('Not found')
}

if (!stat(startPage)?.isFile()) {
  console.error(
    `There is no ${join(folder, 'index.html')}. Run the build first.`
  )
  process.exit(1)
}
createServer(answer).listen(Number(port), '127.0.0.1')
