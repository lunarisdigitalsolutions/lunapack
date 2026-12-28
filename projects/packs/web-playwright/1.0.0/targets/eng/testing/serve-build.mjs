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
  '.avif': 'image/avif',
  '.css': 'text/css; charset=utf-8',
  '.gif': 'image/gif',
  '.html': 'text/html; charset=utf-8',
  '.ico': 'image/x-icon',
  '.jpeg': 'image/jpeg',
  '.jpg': 'image/jpeg',
  '.js': 'text/javascript; charset=utf-8',
  '.json': 'application/json',
  '.map': 'application/json',
  '.mjs': 'text/javascript; charset=utf-8',
  '.mp4': 'video/mp4',
  '.pdf': 'application/pdf',
  '.png': 'image/png',
  '.svg': 'image/svg+xml',
  '.ttf': 'font/ttf',
  '.txt': 'text/plain; charset=utf-8',
  '.wasm': 'application/wasm',
  '.webmanifest': 'application/manifest+json',
  '.webp': 'image/webp',
  '.woff': 'font/woff',
  '.woff2': 'font/woff2',
  '.xml': 'application/xml'
}

const [folder, port, option] = process.argv.slice(2)
const root = resolve(folder)
const startPage = join(root, 'index.html')
// A path that the system rejects, such as a name that is too long, is no file.
function stat(path) {
  try {
    return statSync(path, { throwIfNoEntry: false })
  } catch {
    return undefined
  }
}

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
    // Two slashes at the start would make a redirect leave this server.
    const path = decodeURIComponent(pathname).replace(/^[/\\]+/, '/')
    return path.includes('\0') ? undefined : path
  } catch {
    return undefined
  }
}

function send(file, response) {
  const type = contentTypes[extname(file).toLowerCase()]
  const stream = createReadStream(file)
  stream.on('open', () => {
    response.writeHead(200, {
      'content-type': type ?? 'application/octet-stream'
    })
    stream.pipe(response)
  })
  stream.on('error', (error) => {
    console.error(`Cannot read ${file}: ${error.code}`)
    if (response.headersSent) {
      response.destroy()
      return
    }
    response.writeHead(500, { 'content-type': 'text/plain' }).end('Error')
  })
  response.on('close', () => stream.destroy())
}

function answer(request, response) {
  const path = readPath(request)
  const file = path && findFile(path)
  if (file) {
    send(file, response)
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
