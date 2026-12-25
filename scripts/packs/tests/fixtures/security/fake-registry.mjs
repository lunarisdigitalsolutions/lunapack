// A package registry for the security pack tests. It answers on a free local
// port, so the tests need neither the npm registry nor nuget.org:
//
// - npm: the advisory request of "npm audit".
// - NuGet: a version 3 feed with four small packages and the vulnerability
//   information that the NuGet audit reads.
//
// Start it as a program. It prints one JSON line with its port and runs until
// it is stopped.

import { createServer } from 'node:http'
import { crc32, gunzipSync } from 'node:zlib'

// Advisories by npm package name. The identifiers are made up.
const npmAdvisories = {
  'fixture-high': [
    {
      id: 900001,
      url: 'https://github.com/advisories/GHSA-aaaa-bbbb-cccc',
      title: 'Fixture advisory of high severity',
      severity: 'high',
      vulnerable_versions: '<2.0.0',
      cwe: [],
      cvss: { score: 0, vectorString: null }
    }
  ],
  'fixture-moderate': [
    {
      id: 900002,
      url: 'https://github.com/advisories/GHSA-dddd-eeee-ffff',
      title: 'Fixture advisory of moderate severity',
      severity: 'moderate',
      vulnerable_versions: '<2.0.0',
      cwe: [],
      cvss: { score: 0, vectorString: null }
    }
  ]
}

// NuGet packages by lower-case ID, all in version 1.0.0. Severity 1 is
// moderate and 2 is high.
const nugetPackages = {
  'fixture.high': {
    id: 'Fixture.High',
    license: 'MIT',
    advisory: {
      url: 'https://github.com/advisories/GHSA-gggg-hhhh-jjjj',
      severity: 2
    }
  },
  'fixture.moderate': {
    id: 'Fixture.Moderate',
    license: 'MIT',
    advisory: {
      url: 'https://github.com/advisories/GHSA-kkkk-mmmm-pppp',
      severity: 1
    }
  },
  'fixture.permissive': { id: 'Fixture.Permissive', license: 'Apache-2.0' },
  'fixture.copyleft': { id: 'Fixture.Copyleft', license: 'GPL-3.0-only' }
}
const version = '1.0.0'

function nuspec(entry) {
  return `<?xml version="1.0" encoding="utf-8"?>
<package xmlns="http://schemas.microsoft.com/packaging/2013/05/nuspec.xsd">
  <metadata>
    <id>${entry.id}</id>
    <version>${version}</version>
    <authors>Fixture</authors>
    <description>A package for tests. It has no content.</description>
    <license type="expression">${entry.license}</license>
  </metadata>
</package>
`
}

// Writes a ZIP archive without compression, which is all a package needs.
function zip(files) {
  const parts = []
  const directory = []
  let offset = 0
  for (const [name, text] of files) {
    const nameBytes = Buffer.from(name, 'utf8')
    const data = Buffer.from(text, 'utf8')
    const header = Buffer.alloc(30)
    header.writeUInt32LE(0x04034b50, 0)
    header.writeUInt16LE(20, 4)
    header.writeUInt32LE(crc32(data), 14)
    header.writeUInt32LE(data.length, 18)
    header.writeUInt32LE(data.length, 22)
    header.writeUInt16LE(nameBytes.length, 26)
    parts.push(header, nameBytes, data)

    const entry = Buffer.alloc(46)
    entry.writeUInt32LE(0x02014b50, 0)
    entry.writeUInt16LE(20, 4)
    entry.writeUInt16LE(20, 6)
    entry.writeUInt32LE(crc32(data), 16)
    entry.writeUInt32LE(data.length, 20)
    entry.writeUInt32LE(data.length, 24)
    entry.writeUInt16LE(nameBytes.length, 28)
    entry.writeUInt32LE(offset, 42)
    directory.push(entry, nameBytes)
    offset += header.length + nameBytes.length + data.length
  }
  const directoryBytes = Buffer.concat(directory)
  const end = Buffer.alloc(22)
  end.writeUInt32LE(0x06054b50, 0)
  end.writeUInt16LE(files.length, 8)
  end.writeUInt16LE(files.length, 10)
  end.writeUInt32LE(directoryBytes.length, 12)
  end.writeUInt32LE(offset, 16)
  return Buffer.concat([...parts, directoryBytes, end])
}

function nupkg(entry) {
  return zip([
    [`${entry.id}.nuspec`, nuspec(entry)],
    ['lib/netstandard2.0/_._', '']
  ])
}

// The package metadata of one package, with its advisory.
function registrationIndex(base, id) {
  const entry = nugetPackages[id]
  const address = `${base}/nuget/registration/${id}`
  return {
    count: 1,
    items: [
      {
        '@id': `${address}/index.json#page/${version}/${version}`,
        count: 1,
        lower: version,
        upper: version,
        items: [
          {
            '@id': `${address}/${version}.json`,
            catalogEntry: {
              '@id': `${address}/${version}.json#entry`,
              id: entry.id,
              version,
              listed: true,
              licenseExpression: entry.license,
              vulnerabilities: entry.advisory
                ? [
                    {
                      advisoryUrl: entry.advisory.url,
                      severity: String(entry.advisory.severity)
                    }
                  ]
                : []
            },
            packageContent: `${base}/nuget/flat/${id}/${version}/${id}.${version}.nupkg`
          }
        ]
      }
    ]
  }
}

function send(response, status, body, type = 'application/json') {
  const data = Buffer.isBuffer(body)
    ? body
    : Buffer.from(typeof body === 'string' ? body : JSON.stringify(body))
  response.writeHead(status, {
    'content-type': type,
    'content-length': data.length
  })
  response.end(data)
}

function readBody(request) {
  return new Promise((resolve) => {
    const chunks = []
    request.on('data', (chunk) => chunks.push(chunk))
    request.on('end', () => {
      const body = Buffer.concat(chunks)
      const zipped = body[0] === 0x1f && body[1] === 0x8b
      resolve(JSON.parse((zipped ? gunzipSync(body) : body).toString('utf8')))
    })
  })
}

const server = createServer(async (request, response) => {
  const base = `http://${request.headers.host}`
  const path = new URL(request.url, base).pathname

  if (path === '/-/npm/v1/security/advisories/bulk') {
    const requested = await readBody(request)
    const found = {}
    for (const name of Object.keys(requested)) {
      if (npmAdvisories[name]) {
        found[name] = npmAdvisories[name]
      }
    }
    return send(response, 200, found)
  }

  if (path === '/nuget/v3/index.json') {
    return send(response, 200, {
      version: '3.0.0',
      resources: [
        { '@id': `${base}/nuget/flat/`, '@type': 'PackageBaseAddress/3.0.0' },
        {
          '@id': `${base}/nuget/registration/`,
          '@type': 'RegistrationsBaseUrl/3.6.0'
        },
        {
          '@id': `${base}/nuget/vulnerabilities/index.json`,
          '@type': 'VulnerabilityInfo/6.7.0'
        }
      ]
    })
  }
  if (path === '/nuget/vulnerabilities/index.json') {
    return send(response, 200, [
      {
        '@name': 'base',
        '@id': `${base}/nuget/vulnerabilities/base.json`,
        '@updated': '2026-01-01T00:00:00Z',
        comment: 'Fixture advisories'
      }
    ])
  }
  if (path === '/nuget/vulnerabilities/base.json') {
    const advisories = {}
    for (const [id, entry] of Object.entries(nugetPackages)) {
      if (entry.advisory) {
        advisories[id] = [{ ...entry.advisory, versions: '(, 2.0.0)' }]
      }
    }
    return send(response, 200, advisories)
  }
  // "dotnet list package --vulnerable" reads the advisories from the package
  // metadata, not from the vulnerability resource above.
  const registration = path.match(
    /^\/nuget\/registration\/([^/]+)\/index\.json$/
  )
  if (registration && nugetPackages[registration[1]]) {
    return send(response, 200, registrationIndex(base, registration[1]))
  }
  const flat = path.match(/^\/nuget\/flat\/([^/]+)\/(.+)$/)
  const entry = flat ? nugetPackages[flat[1]] : undefined
  if (entry && flat[2] === 'index.json') {
    return send(response, 200, { versions: [version] })
  }
  if (entry && flat[2] === `${version}/${flat[1]}.${version}.nupkg`) {
    return send(response, 200, nupkg(entry), 'application/octet-stream')
  }
  if (entry && flat[2] === `${version}/${flat[1]}.nuspec`) {
    return send(response, 200, nuspec(entry), 'application/xml')
  }
  return send(response, 404, { error: 'not found' })
})

server.listen(0, '127.0.0.1', () => {
  process.stdout.write(`${JSON.stringify({ port: server.address().port })}\n`)
})
