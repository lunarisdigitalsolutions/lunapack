// Validates the JSON Schema keywords used by results.schema.json. The repository
// has no schema library at its root, and the benchmark files need only these.

/**
 * Every keyword `validate` enforces. A schema that uses another one would be
 * accepted without being checked, so the tests compare the schema against this.
 */
export const supportedKeywords = Object.freeze([
  '$ref',
  'additionalProperties',
  'anyOf',
  'const',
  'enum',
  'items',
  'minItems',
  'minLength',
  'minimum',
  'pattern',
  'properties',
  'required',
  'type'
])

function typeOf(value) {
  if (value === null) return 'null'
  if (Array.isArray(value)) return 'array'
  if (typeof value === 'number') {
    return Number.isInteger(value) ? 'integer' : 'number'
  }
  return typeof value
}

function matchesType(value, expected) {
  const actual = typeOf(value)
  return actual === expected || (expected === 'number' && actual === 'integer')
}

function resolve(schema, root) {
  if (!schema.$ref) return schema
  if (!schema.$ref.startsWith('#/')) {
    throw new Error(`Unsupported schema reference: ${schema.$ref}`)
  }
  return schema.$ref
    .slice(2)
    .split('/')
    .reduce((node, key) => {
      if (node?.[key] === undefined) {
        throw new Error(`Unresolved schema reference: ${schema.$ref}`)
      }
      return node[key]
    }, root)
}

function check(value, unresolved, root, path, errors) {
  const schema = resolve(unresolved, root)

  if (schema.anyOf) {
    const attempts = schema.anyOf.map((option) =>
      validate(value, option, root, path)
    )
    if (attempts.some((attempt) => attempt.length === 0)) return
    // Report the option the value was meant to be: the one that fails further
    // down, not the one that rejects the value outright.
    const closest = attempts.find((attempt) =>
      attempt.every((message) => !message.startsWith(`${path}: `))
    )
    errors.push(...(closest ?? [`${path}: matches no allowed shape`]))
    return
  }
  if ('const' in schema && value !== schema.const) {
    errors.push(`${path}: must be ${JSON.stringify(schema.const)}`)
    return
  }
  if (schema.enum && !schema.enum.includes(value)) {
    errors.push(`${path}: must be one of ${JSON.stringify(schema.enum)}`)
    return
  }
  if (schema.type) {
    const allowed = [].concat(schema.type)
    if (!allowed.some((expected) => matchesType(value, expected))) {
      errors.push(`${path}: must be ${allowed.join(' or ')}`)
      return
    }
  }

  if (typeof value === 'number' && schema.minimum !== undefined) {
    if (value < schema.minimum) {
      errors.push(`${path}: must be at least ${schema.minimum}`)
    }
  }
  if (typeof value === 'string') {
    if (schema.minLength !== undefined && value.length < schema.minLength) {
      errors.push(`${path}: must have at least ${schema.minLength} characters`)
    }
    if (schema.pattern && !new RegExp(schema.pattern).test(value)) {
      errors.push(`${path}: must match ${schema.pattern}`)
    }
  }
  if (Array.isArray(value)) {
    if (schema.minItems !== undefined && value.length < schema.minItems) {
      errors.push(`${path}: must have at least ${schema.minItems} items`)
    }
    if (schema.items) {
      value.forEach((item, index) =>
        check(item, schema.items, root, `${path}[${index}]`, errors)
      )
    }
  }
  if (typeOf(value) === 'object') {
    for (const name of schema.required ?? []) {
      if (!(name in value)) errors.push(`${path}: is missing "${name}"`)
    }
    for (const [name, item] of Object.entries(value)) {
      const property = schema.properties?.[name]
      if (property) {
        check(item, property, root, `${path}.${name}`, errors)
      } else if (schema.additionalProperties === false) {
        errors.push(`${path}: has unexpected "${name}"`)
      } else if (typeOf(schema.additionalProperties) === 'object') {
        check(
          item,
          schema.additionalProperties,
          root,
          `${path}.${name}`,
          errors
        )
      }
    }
  }
}

/** Returns one message per violation; an empty list means the value is valid. */
export function validate(value, schema, root = schema, path = '$') {
  const errors = []
  check(value, schema, root, path, errors)
  return errors
}
