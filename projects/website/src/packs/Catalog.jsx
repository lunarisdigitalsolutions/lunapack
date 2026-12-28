import React, { useEffect, useState } from 'react'
import Layout from '@theme/Layout'
import Link from '@docusaurus/Link'
import styles from './catalog.module.css'

export const typeLabels = {
  starter: 'Starter',
  foundation: 'Foundation',
  adopt: 'Adopt',
  other: 'Other'
}

export function PackLink({ id }) {
  return <Link to={`/packs/${id}`}>{id}</Link>
}

export function Tags({ tags }) {
  if (!tags.length) return null
  return (
    <ul className={styles.tags} aria-label='Tags'>
      {tags.map((tag) => (
        <li key={tag}>{tag}</li>
      ))}
    </ul>
  )
}

export default function Catalog({ catalog: { packs, popularTags } }) {
  const [query, setQuery] = useState('')
  const [type, setType] = useState('')
  const [selectedTags, setSelectedTags] = useState([])
  const [ready, setReady] = useState(false)
  useEffect(() => setReady(true), [])

  const needle = query.trim().toLowerCase()
  const visible = packs.filter(
    (pack) =>
      (!type || pack.type === type) &&
      selectedTags.every((tag) => pack.tags.includes(tag)) &&
      [pack.id, pack.description, ...pack.tags].some((text) =>
        text.toLowerCase().includes(needle)
      )
  )
  const decisions = packs
    .filter((pack) => pack.whenToUse)
    .sort(
      (left, right) =>
        Object.keys(typeLabels).indexOf(left.type) -
        Object.keys(typeLabels).indexOf(right.type)
    )

  return (
    <Layout
      title='Pack catalog'
      description='Browse public LunaPack releases and find the right pack for your project.'
    >
      <main className={styles.catalog}>
        <h1>Pack catalog</h1>
        <p>
          Find a pack for your project, then open its page for install commands,
          parameters, and dependencies.
        </p>

        <section className={styles.guide}>
          <h2>Which one do I need?</h2>
          <table className={styles.table}>
            <thead>
              <tr>
                <th scope='col'>When to use it</th>
                <th scope='col'>Pack</th>
              </tr>
            </thead>
            <tbody>
              {decisions.map(({ id, whenToUse }) => (
                <tr key={id}>
                  <td>{whenToUse}</td>
                  <td>
                    <PackLink id={id} />
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
        </section>

        <section>
          <h2 id='installable-packs'>Installable packs</h2>
          {ready && (
            <>
              <div className={styles.filters}>
                <label>
                  Filter packs
                  <input
                    type='search'
                    value={query}
                    placeholder='Name, description, or tag'
                    onChange={(event) => setQuery(event.target.value)}
                  />
                </label>
                <label>
                  Pack type
                  <select
                    value={type}
                    onChange={(event) => setType(event.target.value)}
                  >
                    <option value=''>All types</option>
                    {Object.entries(typeLabels).map(([value, label]) => (
                      <option key={value} value={value}>
                        {label}
                      </option>
                    ))}
                  </select>
                </label>
              </div>
              {popularTags.length > 0 && (
                <fieldset className={styles.tagFilters}>
                  <legend>Popular tags</legend>
                  <div>
                    {popularTags.map(([tag, count]) => (
                      <button
                        key={tag}
                        type='button'
                        aria-pressed={selectedTags.includes(tag)}
                        onClick={() =>
                          setSelectedTags((current) =>
                            current.includes(tag)
                              ? current.filter((value) => value !== tag)
                              : [...current, tag]
                          )
                        }
                      >
                        {tag} <span>({count})</span>
                      </button>
                    ))}
                  </div>
                </fieldset>
              )}
            </>
          )}
          <p role='status'>
            {visible.length === 0
              ? 'No matching packs. Try changing a filter.'
              : `${visible.length} ${visible.length === 1 ? 'pack' : 'packs'}`}
          </p>
          <ul className={styles.results} aria-labelledby='installable-packs'>
            {visible.map(({ id, description, type, tags }) => (
              <li key={id}>
                <div className={styles.resultHeading}>
                  <h3>
                    <PackLink id={id} />
                  </h3>
                  <span>{typeLabels[type]}</span>
                </div>
                <p>{description}</p>
                <Tags tags={tags} />
              </li>
            ))}
          </ul>
        </section>
      </main>
    </Layout>
  )
}
