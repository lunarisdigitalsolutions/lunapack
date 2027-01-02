import React from 'react'
import Layout from '@theme/Layout'
import CodeBlock from '@theme/CodeBlock'
import Link from '@docusaurus/Link'
import { PackLink, Tags, typeLabels } from './Catalog'
import styles from './catalog.module.css'

function Values({ values }) {
  if (values == null || (Array.isArray(values) && values.length === 0))
    return '—'
  return [values].flat().map((value, index) => (
    <React.Fragment key={index}>
      {index > 0 && ', '}
      <code>{value === '' ? '""' : String(value)}</code>
    </React.Fragment>
  ))
}

function ParameterTable({ parameters }) {
  if (!parameters.length) return <p>This release exposes no parameters.</p>
  return (
    <table className={styles.table}>
      <thead>
        <tr>
          {[
            'Parameter',
            'Type',
            'Default',
            'Allowed values',
            'Description'
          ].map((heading) => (
            <th key={heading} scope='col'>
              {heading}
            </th>
          ))}
        </tr>
      </thead>
      <tbody>
        {parameters.map((parameter) => (
          <tr key={parameter.name}>
            <th scope='row'>
              <code>{parameter.name}</code>
            </th>
            <td>
              {parameter.type}
              {parameter.multiple && ' (multiple)'}
            </td>
            <td>
              <Values values={parameter.default} />
            </td>
            <td>
              <Values
                values={
                  parameter.values.length
                    ? parameter.values
                    : parameter.type === 'bool'
                      ? [true, false]
                      : null
                }
              />
            </td>
            <td>
              {parameter.description && <div>{parameter.description}</div>}
              {parameter.required && (
                <div>
                  Required {parameter.conditions.length ? 'when included' : ''}
                </div>
              )}
              {parameter.requiredWhen && (
                <div>
                  Required when <code>{parameter.requiredWhen}</code>
                </div>
              )}
              {parameter.conditions.length > 0 && (
                <div>
                  Available when <Values values={parameter.conditions} />
                </div>
              )}
            </td>
          </tr>
        ))}
      </tbody>
    </table>
  )
}

export default function PackDetail({ pack }) {
  return (
    <Layout title={pack.id} description={pack.description}>
      <main className={styles.catalog}>
        <nav aria-label='Breadcrumb'>
          <Link to='/packs'>Pack catalog</Link>
        </nav>
        <article>
          <h1>{pack.id}</h1>
          <p>{pack.description}</p>
          {pack.whenToUse && (
            <p>
              <strong>When to use:</strong> {pack.whenToUse}
            </p>
          )}
          <dl className={styles.metadata}>
            <div>
              <dt>Type</dt>
              <dd>
                {typeLabels[pack.type]} ·{' '}
                {pack.composite ? 'Composite' : 'Single pack'}
              </dd>
            </div>
            <div>
              <dt>Version</dt>
              <dd>{pack.version}</dd>
            </div>
            {pack.license && (
              <div>
                <dt>License</dt>
                <dd>{pack.license}</dd>
              </div>
            )}
            {pack.author && (
              <div>
                <dt>Author</dt>
                <dd>{pack.author}</dd>
              </div>
            )}
          </dl>
          <Tags tags={pack.tags} />
          <p className={styles.links}>
            {pack.reference && (
              <>
                <Link to={pack.reference}>Read the pack reference</Link>{' '}
              </>
            )}
            <Link to={pack.sourceUrl}>View the pack source on GitHub</Link>
          </p>

          <section>
            <h2>Installation</h2>
            {pack.directInstallable ? (
              <>
                <p>
                  For a new project, run <code>luna init</code> first. If you
                  haven't added the LunaPack source to this project, run:
                </p>
                <CodeBlock language='powershell'>
                  {pack.sourceCommand}
                </CodeBlock>
                <p>
                  Install this release with its default selection. Replace any
                  example values with your own. Add <code>--dry-run</code> to
                  preview the changes.
                </p>
                <CodeBlock language='powershell'>
                  {pack.installCommand}
                </CodeBlock>
                <p>
                  <Link to='/developer/install-packs'>
                    Read the installation guide
                  </Link>{' '}
                  before allowing pack-provided scripts.
                </p>
              </>
            ) : (
              <p>This pack installs only as a dependency of another pack.</p>
            )}
          </section>

          <section>
            <h2>Parameters</h2>
            <ParameterTable parameters={pack.parameters} />
          </section>

          {pack.children.length > 0 && (
            <section>
              <h2>Child packs</h2>
              <ul>
                {pack.children.map(({ id, version, condition }, index) => (
                  <li key={`${id}-${index}`}>
                    <PackLink id={id} />
                    {version && (
                      <>
                        {' '}
                        <code>{version}</code>
                      </>
                    )}
                    {condition && (
                      <>
                        {' '}
                        when <code>{condition}</code>
                      </>
                    )}
                  </li>
                ))}
              </ul>
            </section>
          )}
          {pack.usedBy.length > 0 && (
            <section>
              <h2>Used by</h2>
              <ul>
                {pack.usedBy.map((id) => (
                  <li key={id}>
                    <PackLink id={id} />
                  </li>
                ))}
              </ul>
            </section>
          )}
        </article>
      </main>
    </Layout>
  )
}
