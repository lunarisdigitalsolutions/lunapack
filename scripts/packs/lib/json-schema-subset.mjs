// Checks a value against a JSON Schema, for the keywords that the schemas of
// Dependabot and Renovate use. It fails on any other keyword, so that an
// unsupported schema never lets a wrong file pass. It has no dependencies,
// because the pack tests run without a package.json.

export class JsonSchemaSubsetError extends Error {}

// Keywords that describe a schema and decide nothing.
const annotations = new Set([
  '$schema',
  '$id',
  '$comment',
  'title',
  'description',
  'markdownDescription',
  'default',
  'examples',
  'deprecated',
  'definitions',
  '$defs',
  // "format" is an annotation unless a validator is told to assert it.
  'format',
  // Editor hints of the Renovate schema.
  'allowComments',
  'allowTrailingCommas'
])

const keywords = new Set([
  '$ref',
  'type',
  'enum',
  'const',
  'minLength',
  'maxLength',
  'pattern',
  'minimum',
  'maximum',
  'items',
  'minItems',
  'maxItems',
  'uniqueItems',
  'properties',
  'patternProperties',
  'additionalProperties',
  'required',
  'minProperties',
  'maxProperties',
  'allOf',
  'anyOf',
  'oneOf',
  'not',
  'if',
  'then',
  'else'
])

const isObject = (value) =>
  value !== null && typeof value === 'object' && !Array.isArray(value)

function typeOf(value) {
  if (value === null) return 'null'
  if (Array.isArray(value)) return 'array'
  return typeof value
}

function matchesType(value, type) {
  if (type === 'integer') return Number.isInteger(value)
  return typeOf(value) === type
}

function deepEqual(left, right) {
  if (left === right) return true
  if (typeOf(left) !== typeOf(right)) return false
  if (Array.isArray(left)) {
    return (
      left.length === right.length &&
      left.every((item, index) => deepEqual(item, right[index]))
    )
  }
  if (isObject(left)) {
    const keys = Object.keys(left)
    return (
      keys.length === Object.keys(right).length &&
      keys.every((key) => key in right && deepEqual(left[key], right[key]))
    )
  }
  return false
}

function resolveReference(root, reference) {
  if (!reference.startsWith('#')) {
    throw new JsonSchemaSubsetError(
      `The reference "${reference}" leaves the schema, which is not supported.`
    )
  }
  let node = root
  for (const part of reference.slice(1).split('/').filter(Boolean)) {
    const key = decodeURIComponent(part).replace(/~1/g, '/').replace(/~0/g, '~')
    if (!isObject(node) && !Array.isArray(node)) {
      node = undefined
      break
    }
    node = node[key]
  }
  if (node === undefined) {
    throw new JsonSchemaSubsetError(
      `The reference "${reference}" has no target.`
    )
  }
  return node
}

function check(schema, value, path, root) {
  if (schema === true) return []
  if (schema === false) return [`${path}: no value is allowed here.`]
  if (!isObject(schema)) {
    throw new JsonSchemaSubsetError(`The schema for ${path} is not an object.`)
  }
  for (const key of Object.keys(schema)) {
    if (!keywords.has(key) && !annotations.has(key) && !key.startsWith('x-')) {
      throw new JsonSchemaSubsetError(
        `The schema keyword "${key}" is not supported.`
      )
    }
  }

  const errors = []
  const passes = (subschema) => check(subschema, value, path, root).length === 0

  if ('$ref' in schema) {
    errors.push(
      ...check(resolveReference(root, schema.$ref), value, path, root)
    )
  }
  if ('type' in schema) {
    const types = Array.isArray(schema.type) ? schema.type : [schema.type]
    if (!types.some((type) => matchesType(value, type))) {
      errors.push(
        `${path}: is ${typeOf(value)}, expected ${types.join(' or ')}.`
      )
    }
  }
  if ('enum' in schema && !schema.enum.some((item) => deepEqual(item, value))) {
    errors.push(
      `${path}: ${JSON.stringify(value)} is not one of the allowed values.`
    )
  }
  if ('const' in schema && !deepEqual(schema.const, value)) {
    errors.push(`${path}: must be ${JSON.stringify(schema.const)}.`)
  }

  if (typeof value === 'string') {
    const length = [...value].length
    if ('minLength' in schema && length < schema.minLength) {
      errors.push(`${path}: is shorter than ${schema.minLength}.`)
    }
    if ('maxLength' in schema && length > schema.maxLength) {
      errors.push(`${path}: is longer than ${schema.maxLength}.`)
    }
    if ('pattern' in schema && !new RegExp(schema.pattern, 'u').test(value)) {
      errors.push(`${path}: does not match ${schema.pattern}.`)
    }
  }

  if (typeof value === 'number') {
    if ('minimum' in schema && value < schema.minimum) {
      errors.push(`${path}: is less than ${schema.minimum}.`)
    }
    if ('maximum' in schema && value > schema.maximum) {
      errors.push(`${path}: is greater than ${schema.maximum}.`)
    }
  }

  if (Array.isArray(value)) {
    if ('items' in schema) {
      if (Array.isArray(schema.items)) {
        throw new JsonSchemaSubsetError('"items" as a list is not supported.')
      }
      value.forEach((item, index) => {
        errors.push(...check(schema.items, item, `${path}[${index}]`, root))
      })
    }
    if ('minItems' in schema && value.length < schema.minItems) {
      errors.push(`${path}: has fewer than ${schema.minItems} entries.`)
    }
    if ('maxItems' in schema && value.length > schema.maxItems) {
      errors.push(`${path}: has more than ${schema.maxItems} entries.`)
    }
    if (
      schema.uniqueItems === true &&
      value.some((item, index) =>
        value.slice(0, index).some((earlier) => deepEqual(earlier, item))
      )
    ) {
      errors.push(`${path}: has the same entry twice.`)
    }
  }

  if (isObject(value)) {
    const properties = schema.properties ?? {}
    const patterns = Object.entries(schema.patternProperties ?? {}).map(
      ([pattern, subschema]) => [new RegExp(pattern, 'u'), subschema]
    )
    for (const [key, item] of Object.entries(value)) {
      let known = false
      if (Object.hasOwn(properties, key)) {
        known = true
        errors.push(...check(properties[key], item, `${path}.${key}`, root))
      }
      for (const [pattern, subschema] of patterns) {
        if (pattern.test(key)) {
          known = true
          errors.push(...check(subschema, item, `${path}.${key}`, root))
        }
      }
      if (!known && 'additionalProperties' in schema) {
        if (schema.additionalProperties === false) {
          errors.push(`${path}.${key}: is not a known property.`)
        } else {
          errors.push(
            ...check(schema.additionalProperties, item, `${path}.${key}`, root)
          )
        }
      }
    }
    for (const key of schema.required ?? []) {
      if (!Object.hasOwn(value, key)) {
        errors.push(`${path}: the property "${key}" is missing.`)
      }
    }
    const count = Object.keys(value).length
    if ('minProperties' in schema && count < schema.minProperties) {
      errors.push(`${path}: has fewer than ${schema.minProperties} properties.`)
    }
    if ('maxProperties' in schema && count > schema.maxProperties) {
      errors.push(`${path}: has more than ${schema.maxProperties} properties.`)
    }
  }

  for (const subschema of schema.allOf ?? []) {
    errors.push(...check(subschema, value, path, root))
  }
  if ('anyOf' in schema && !schema.anyOf.some(passes)) {
    errors.push(`${path}: matches none of the allowed forms.`)
  }
  if ('oneOf' in schema) {
    const count = schema.oneOf.filter(passes).length
    if (count !== 1) {
      errors.push(
        `${path}: matches ${count} of the forms, expected exactly one.`
      )
    }
  }
  if ('not' in schema && passes(schema.not)) {
    errors.push(`${path}: matches a form that is not allowed.`)
  }
  if ('if' in schema) {
    const branch = passes(schema.if) ? schema.then : schema.else
    if (branch !== undefined) {
      errors.push(...check(branch, value, path, root))
    }
  }
  return errors
}

// Returns one message for each place where the value breaks the schema.
export function validate(schema, value) {
  return check(schema, value, '$', schema)
}
