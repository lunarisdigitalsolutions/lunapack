import {
  dependencyLookup,
  resolveGraph
} from '../../../../scripts/packs/lib/catalog.mjs'

// Luna selects reference conditions before applying composite bindings.
// This covers the condition forms used by the public reference and parameter
// declarations. Fail rather than advertise an unverified example for a new form.
function conditionMatches(condition, values) {
  if (!condition) return true
  const tokens = condition.match(/"(?:\\.|[^"\\])*"|&&|\|\||==|!=|\w+|[^\s]/g)
  let index = 0
  function term() {
    const first = tokens?.[index++]
    const operator = tokens?.[index]
    if (/^\w+$/.test(first ?? '') && !['==', '!='].includes(operator)) {
      return values.get(first) === true
    }

    index++
    const last = tokens?.[index++]
    if (
      operator === 'in' &&
      first?.startsWith('"') &&
      /^\w+$/.test(last ?? '')
    ) {
      return (values.get(last) ?? []).includes(JSON.parse(first))
    }
    if (
      ['==', '!='].includes(operator) &&
      /^\w+$/.test(first ?? '') &&
      last?.startsWith('"')
    ) {
      const equal = (values.get(first) ?? '') === JSON.parse(last)
      return operator === '==' ? equal : !equal
    }
    throw new Error(`Unsupported catalog condition: ${condition}`)
  }
  const alternatives = []
  for (;;) {
    const terms = [term()]
    while (tokens?.[index] === '&&') {
      index++
      terms.push(term())
    }
    alternatives.push(terms.every(Boolean))
    if (tokens?.[index] !== '||') break
    index++
  }
  if (index !== tokens?.length) {
    throw new Error(`Unsupported catalog condition: ${condition}`)
  }
  return alternatives.some(Boolean)
}

function exampleValue(name, declaration) {
  if (declaration.default != null && declaration.default !== '')
    return declaration.default
  if (declaration.type === 'bool') return false
  if (declaration.type === 'enum') return declaration.values[0]
  if (name === 'securityContact') return 'mailto:security@example.com'
  if (name === 'defaultOwner') return '@example-org/maintainers'
  if (name === 'companyName') return 'Example organization'
  if (/url$/i.test(name)) return 'https://example.com'
  if (/email$/i.test(name)) return 'team@example.com'
  return 'My project'
}

export function catalogParameters(releases, root, selection = {}) {
  const graphOptions = { dependenciesFirst: true }
  const graph = resolveGraph(releases, root, undefined, graphOptions).reverse()
  const declarations = new Map()
  for (const pack of graph) {
    for (const [name, declaration] of Object.entries(pack.parameters)) {
      if (!declarations.has(name)) declarations.set(name, declaration)
    }
  }

  const values = new Map(
    [...declarations].map(([name, declaration]) => [name, declaration.default])
  )
  for (const [name, value] of Object.entries(selection)) values.set(name, value)

  const active = (reference) => conditionMatches(reference.condition, values)
  const lookup = dependencyLookup(releases)
  let selected
  let fixed
  let examples = new Map()
  // Required examples can themselves activate a reference. Re-evaluate the
  // graph until the command and its selected parameter contract agree.
  for (let attempt = 0; ; attempt++) {
    selected = resolveGraph(releases, root, active, graphOptions).reverse()
    fixed = new Set(
      selected
        .flatMap((pack) =>
          pack.dependencies
            .filter(active)
            .flatMap((reference) => Object.keys(reference.parameters))
        )
        .filter((name) => !Object.hasOwn(root.parameters, name))
    )
    const next = new Map()
    for (const name of new Set(
      selected.flatMap((pack) => Object.keys(pack.parameters))
    )) {
      const declaration = declarations.get(name)
      if (
        !fixed.has(name) &&
        !Object.hasOwn(selection, name) &&
        (declaration.required === true ||
          (declaration.requiredWhen &&
            conditionMatches(declaration.requiredWhen, values)))
      ) {
        next.set(name, exampleValue(name, declaration))
      }
    }
    if (
      next.size === examples.size &&
      [...next.keys()].every((name) => examples.has(name))
    )
      break
    if (attempt >= declarations.size) {
      throw new Error(
        `Required install examples for ${root.id} do not converge.`
      )
    }
    for (const name of examples.keys())
      values.set(name, declarations.get(name).default)
    for (const [name, value] of next) values.set(name, value)
    examples = next
  }

  // Keep the paths to configurable parameters so visitors can see when a
  // parameter from a non-default tier or option applies.
  const availability = new Map()
  const visit = (pack, conditions, bound, ancestors) => {
    if (ancestors.includes(pack)) return
    for (const name of Object.keys(pack.parameters)) {
      if (bound.has(name)) continue
      const paths = availability.get(name) ?? new Set()
      paths.add(conditions.join(' and '))
      availability.set(name, paths)
    }
    for (const reference of pack.dependencies) {
      const child = lookup(reference)
      if (!child) continue
      const childConditions = reference.condition
        ? [...conditions, reference.condition]
        : conditions
      const childBound = new Set([
        ...bound,
        ...Object.keys(reference.parameters)
      ])
      visit(child, childConditions, childBound, [...ancestors, pack])
    }
  }
  visit(root, [], new Set(), [])

  const parameters = [...declarations].flatMap(([name, declaration]) => {
    const paths = availability.get(name)
    if (!paths || fixed.has(name)) return []
    return [
      {
        name,
        type: declaration.type ?? 'string',
        multiple: declaration.multiple === true,
        default: declaration.default ?? null,
        values: declaration.values ?? [],
        description: declaration.description ?? '',
        required: declaration.required === true,
        requiredWhen: declaration.requiredWhen ?? null,
        conditions: paths.has('') ? [] : [...paths]
      }
    ]
  })

  return { parameters, examples }
}
