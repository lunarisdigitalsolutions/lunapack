// Reads the YAML subset that pack manifests use: block mappings, block
// sequences, flow sequences of scalars, quoted and plain scalars, and comments.
// It fails on anything else, so that an unsupported manifest never produces a
// wrong catalog. It has no dependencies, because the same script runs in
// repositories without a package.json.

export class YamlSubsetError extends Error {}

export function parseYaml(text, source = 'document') {
  const lines = []
  text
    .replace(/^\uFEFF/, '')
    .split(/\r?\n/)
    .forEach((raw, index) => {
      if (raw.includes('\t') && /^\s*\t/.test(raw)) {
        throw new YamlSubsetError(
          `${source}:${index + 1}: tabs are not allowed for indentation.`
        )
      }
      const content = stripComment(raw).trimEnd()
      if (content.trim() === '') {
        return
      }
      if (content.trim() === '---') {
        if (lines.length > 0) {
          throw new YamlSubsetError(
            `${source}:${index + 1}: multiple documents are not supported.`
          )
        }
        return
      }
      lines.push({
        indent: content.length - content.trimStart().length,
        content: content.trimStart(),
        number: index + 1
      })
    })

  const state = { lines, position: 0, source }
  if (lines.length === 0) {
    return null
  }
  const value = parseBlock(state, lines[0].indent)
  if (state.position < lines.length) {
    fail(state, lines[state.position], 'unexpected indentation')
  }
  return value
}

function fail(state, line, message) {
  throw new YamlSubsetError(`${state.source}:${line.number}: ${message}.`)
}

function stripComment(raw) {
  let quote = null
  for (let i = 0; i < raw.length; i++) {
    const char = raw[i]
    if (quote) {
      if (char === '\\' && quote === '"') {
        i++
      } else if (char === "'" && quote === "'" && raw[i + 1] === "'") {
        i++
      } else if (char === quote) {
        quote = null
      }
    } else if (char === '"' || char === "'") {
      // A quote only opens a quoted scalar at the start of a value.
      const before = raw.slice(0, i).trimEnd()
      if (before === '' || /[:\-[,]$/.test(before)) {
        quote = char
      }
    } else if (char === '#' && (i === 0 || /\s/.test(raw[i - 1]))) {
      return raw.slice(0, i)
    }
  }
  return raw
}

function parseBlock(state, indent) {
  const line = state.lines[state.position]
  if (line.indent !== indent) {
    fail(state, line, 'unexpected indentation')
  }
  return isSequenceItem(line.content)
    ? parseSequence(state, indent)
    : parseMapping(state, indent)
}

function isSequenceItem(content) {
  return content === '-' || content.startsWith('- ')
}

function parseSequence(state, indent) {
  const items = []
  while (state.position < state.lines.length) {
    const line = state.lines[state.position]
    if (line.indent !== indent || !isSequenceItem(line.content)) {
      break
    }
    const rest = line.content.slice(1).trimStart()
    if (rest === '') {
      state.position++
      const next = state.lines[state.position]
      items.push(
        next && next.indent > indent ? parseBlock(state, next.indent) : null
      )
    } else if (splitKey(rest)) {
      // "- key: value" starts a mapping whose keys align with "key".
      const itemIndent = indent + (line.content.length - rest.length)
      state.lines[state.position] = {
        indent: itemIndent,
        content: rest,
        number: line.number
      }
      items.push(parseMapping(state, itemIndent))
    } else {
      state.position++
      items.push(parseScalar(state, line, rest))
    }
  }
  return items
}

function parseMapping(state, indent) {
  const result = {}
  while (state.position < state.lines.length) {
    const line = state.lines[state.position]
    if (line.indent !== indent || isSequenceItem(line.content)) {
      break
    }
    const entry = splitKey(line.content)
    if (!entry) {
      fail(state, line, 'expected "key: value"')
    }
    if (Object.hasOwn(result, entry.key)) {
      fail(state, line, `duplicate key "${entry.key}"`)
    }
    state.position++
    if (entry.value !== '') {
      result[entry.key] = parseScalar(state, line, entry.value)
      continue
    }
    const next = state.lines[state.position]
    if (next && next.indent > indent) {
      result[entry.key] = parseBlock(state, next.indent)
    } else if (next && next.indent === indent && isSequenceItem(next.content)) {
      result[entry.key] = parseSequence(state, indent)
    } else {
      result[entry.key] = null
    }
  }
  const next = state.lines[state.position]
  if (next && next.indent > indent) {
    fail(state, next, 'unexpected indentation')
  }
  return result
}

function splitKey(content) {
  let match = /^"((?:[^"\\]|\\.)*)"\s*:(?:\s+(.*))?$/.exec(content)
  if (!match) {
    match = /^'((?:[^']|'')*)'\s*:(?:\s+(.*))?$/.exec(content)
  }
  if (!match) {
    match = /^([^\s"'[\]{}&*!|>%@`#,-][^:#]*?)\s*:(?:\s+(.*))?$/.exec(content)
  }
  return match ? { key: match[1], value: (match[2] ?? '').trim() } : null
}

function parseScalar(state, line, text) {
  if (text.startsWith('[')) {
    if (!text.endsWith(']')) {
      fail(state, line, 'flow sequences must end on the same line')
    }
    const inner = text.slice(1, -1).trim()
    return inner === ''
      ? []
      : splitFlow(state, line, inner).map((item) =>
          parseScalar(state, line, item)
        )
  }
  if (text === '{}') {
    return {}
  }
  if (/^[{&*!|>%@`]/.test(text)) {
    fail(state, line, `unsupported YAML syntax "${text.slice(0, 20)}"`)
  }
  if (text.startsWith('"')) {
    if (text.length < 2 || !text.endsWith('"')) {
      fail(state, line, 'unterminated double-quoted scalar')
    }
    try {
      return JSON.parse(text)
    } catch {
      fail(state, line, 'unsupported escape in double-quoted scalar')
    }
  }
  if (text.startsWith("'")) {
    if (text.length < 2 || !text.endsWith("'")) {
      fail(state, line, 'unterminated single-quoted scalar')
    }
    return text.slice(1, -1).replaceAll("''", "'")
  }
  if (text === 'true' || text === 'false') {
    return text === 'true'
  }
  if (text === 'null' || text === '~') {
    return null
  }
  if (/^-?(0|[1-9]\d*)(\.\d+)?$/.test(text)) {
    return Number(text)
  }
  return text
}

function splitFlow(state, line, inner) {
  const items = []
  let quote = null
  let current = ''
  for (let i = 0; i < inner.length; i++) {
    const char = inner[i]
    if (quote) {
      current += char
      if (char === '\\' && quote === '"') {
        current += inner[++i] ?? ''
      } else if (char === quote) {
        quote = null
      }
    } else if (char === '"' || char === "'") {
      quote = char
      current += char
    } else if (char === '[' || char === '{') {
      fail(state, line, 'nested flow collections are not supported')
    } else if (char === ',') {
      items.push(current.trim())
      current = ''
    } else {
      current += char
    }
  }
  items.push(current.trim())
  return items
}
