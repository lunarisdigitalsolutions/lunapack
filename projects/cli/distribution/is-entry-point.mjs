import { realpathSync } from 'node:fs'
import { fileURLToPath } from 'node:url'

// Tells whether Node.js started the module with the given `import.meta.url`.
// Compares resolved paths, because the script path Node.js reports keeps
// symbolic links that the module URL does not.
export function isEntryPoint(moduleUrl, scriptPath = process.argv[1]) {
  if (!scriptPath) {
    return false
  }

  try {
    return realpathSync(scriptPath) === realpathSync(fileURLToPath(moduleUrl))
  } catch {
    return false
  }
}
