const { writeFileSync } = require('node:fs')
const { relative, resolve } = require('node:path')

// Inspect client chunks only. Module identifiers also contain loader paths;
// resource paths identify the files that actually reached the bundle.
module.exports = function evidence() {
  return {
    name: 'lunapack-webpack-evidence',
    configureWebpack(_config, isServer) {
      if (isServer) return {}
      return {
        plugins: [
          {
            apply(compiler) {
              compiler.hooks.done.tap('LunaPack', ({ compilation }) => {
                const packages = new Map()
                function record(resource, files) {
                  if (!resource) return
                  const path = relative(process.cwd(), resource).replaceAll(
                    '\\',
                    '/'
                  )
                  const match = path.match(
                    /^(.*node_modules\/(?:@[^/]+\/)?[^/]+)/
                  )
                  if (!match) return
                  const key = match[1]
                  if (!packages.has(key)) packages.set(key, new Set())
                  for (const file of files) packages.get(key).add(file)
                }
                function visit(module, files) {
                  record(module.resource, files)
                  for (const child of module.modules ?? []) visit(child, files)
                }
                for (const chunk of compilation.chunks) {
                  if (!chunk.files.size) continue
                  for (const module of compilation.chunkGraph.getChunkModulesIterable(
                    chunk
                  )) {
                    visit(module, chunk.files)
                  }
                }
                for (const { name, info } of compilation.getAssets()) {
                  if (info.sourceFilename) {
                    record(resolve(compiler.context, info.sourceFilename), [
                      name
                    ])
                  }
                }
                writeFileSync(
                  process.env.LUNA_WEBPACK_EVIDENCE,
                  JSON.stringify(Object.fromEntries(packages), (_key, value) =>
                    value instanceof Set ? [...value].sort() : value
                  )
                )
              })
            }
          }
        ]
      }
    }
  }
}
