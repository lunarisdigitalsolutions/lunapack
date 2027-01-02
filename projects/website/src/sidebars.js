/** @type {import('@docusaurus/plugin-content-docs').SidebarsConfig} */
const sidebars = {
  developerSidebar: [
    {
      type: 'doc',
      id: 'index',
      label: 'What is LunaPack?'
    },
    {
      type: 'category',
      label: 'Get started',
      collapsed: false,
      items: [
        'installation',
        'luna-cli-skill',
        'sources',
        'evaluate-packs',
        'install-packs',
        'copy-files-from-git'
      ]
    },
    {
      type: 'category',
      label: 'Everyday use',
      items: [
        'update-packs',
        'parameters-and-variables',
        'remap-targets',
        'lifecycle-hooks'
      ]
    },
    {
      type: 'category',
      label: 'Advanced use',
      items: [
        'manage-links',
        'advanced/approve-external-sources',
        'advanced/git-source-behavior',
        'advanced/adopt-existing-files',
        'advanced/install-multiple-packs',
        'advanced/audit-and-recover',
        {
          type: 'category',
          label: 'Automation',
          items: ['automation', 'advanced/publish-private-packs']
        }
      ]
    },
    {
      type: 'category',
      label: 'Author packs',
      items: [
        'packs/index',
        {
          type: 'category',
          label: 'Tutorials',
          items: [
            'packs/tutorials/first-pack',
            'packs/tutorials/create-a-pack-version'
          ]
        },
        {
          type: 'category',
          label: 'Core authoring',
          items: [
            'packs/how-to/add-managed-content',
            'packs/how-to/add-conditional-files',
            'packs/how-to/release-a-pack',
            'packs/how-to/rename-a-pack'
          ]
        },
        {
          type: 'category',
          label: 'Advanced authoring',
          items: [
            'packs/how-to/merge-managed-content',
            'packs/how-to/compose-packs',
            'packs/how-to/use-external-pack-sources',
            'packs/how-to/use-scriban-templates',
            'packs/how-to/use-pack-scripts'
          ]
        },
        {
          type: 'category',
          label: 'Concepts',
          items: [
            'packs/explanation/scope-taxonomy-and-naming',
            'packs/explanation/composition-and-lifecycle',
            'packs/explanation/shared-files',
            'packs/explanation/ownership-and-safety'
          ]
        }
      ]
    },
    {
      type: 'category',
      label: 'Reference',
      items: [
        {
          type: 'category',
          label: 'CLI',
          items: [
            'cli/index',
            'cli/overview',
            {
              type: 'category',
              label: 'Commands',
              items: [
                'cli/commands',
                {
                  type: 'category',
                  label: 'Setup',
                  items: [
                    'cli/commands/init',
                    'cli/commands/config',
                    'cli/commands/doctor',
                    'cli/commands/completions'
                  ]
                },
                {
                  type: 'category',
                  label: 'Sources, trust, and project state',
                  items: [
                    'cli/commands/sources',
                    'cli/commands/trust',
                    'cli/commands/variables',
                    'cli/commands/remap',
                    'cli/commands/links'
                  ]
                },
                {
                  type: 'category',
                  label: 'Catalog and lifecycle',
                  items: [
                    'cli/commands/catalog',
                    'cli/commands/pack',
                    'cli/commands/publish',
                    'cli/commands/lifecycle',
                    'cli/commands/mv'
                  ]
                },
                {
                  type: 'category',
                  label: 'Diagnostics',
                  items: [
                    'cli/commands/audit',
                    'cli/commands/sbom',
                    'cli/commands/hooks',
                    'cli/commands/cache'
                  ]
                }
              ]
            },
            {
              type: 'category',
              label: 'Configuration and state',
              items: [
                'cli/configuration-reference',
                'cli/configuration',
                'cli/manifests',
                'cli/lock-file',
                'cli/links',
                'cli/trust-and-scripts',
                'cli/environment'
              ]
            }
          ]
        },
        {
          type: 'category',
          label: 'Files and schemas',
          items: [
            'packs/reference/manifest',
            'packs/reference/catalog-layout',
            'packs/reference/project-documents'
          ]
        },
        {
          type: 'category',
          label: 'Maintained packs',
          items: [
            'packs/reference/packs/index',
            {
              type: 'category',
              label: 'Starters',
              items: [
                'packs/reference/packs/starter-repository',
                'packs/reference/packs/starter-dotnet-library'
              ]
            },
            'packs/reference/packs/adopt-hygiene',
            {
              type: 'category',
              label: '.NET repositories',
              items: [
                'packs/reference/packs/dotnet-repository',
                'packs/reference/packs/dotnet-library',
                'packs/reference/packs/dotnet-nuget-policy',
                'packs/reference/packs/dotnet-banned-apis',
                'packs/reference/packs/dotnet-tools',
                'packs/reference/packs/dotnet-husky'
              ]
            },
            {
              type: 'category',
              label: '.NET testing foundation',
              items: [
                'packs/reference/packs/foundation-dotnet-testing',
                'packs/reference/packs/dotnet-testing',
                'packs/reference/packs/dotnet-coverage',
                'packs/reference/packs/dotnet-integration-tests',
                'packs/reference/packs/dotnet-architecture-tests',
                'packs/reference/packs/dotnet-mutation-tests'
              ]
            },
            {
              type: 'category',
              label: 'Repository foundation',
              items: [
                'packs/reference/packs/foundation-repository',
                'packs/reference/packs/repository-gitattributes',
                'packs/reference/packs/repository-readme',
                'packs/reference/packs/repository-tasks',
                'packs/reference/packs/husky-commitlint',
                'packs/reference/packs/repository-blame-ignore'
              ]
            },
            {
              type: 'category',
              label: 'Documentation foundation',
              items: [
                'packs/reference/packs/foundation-documentation',
                'packs/reference/packs/docs-structure',
                'packs/reference/packs/docs-adr-index',
                'packs/reference/packs/docs-arc42',
                'packs/reference/packs/docs-adr-exception',
                'packs/reference/packs/docs-markdown-tasks',
                'packs/reference/packs/docs-cspell',
                'packs/reference/packs/docs-link-check'
              ]
            },
            {
              type: 'category',
              label: 'Security foundation',
              items: [
                'packs/reference/packs/foundation-security',
                'packs/reference/packs/security-secret-scanning-gitleaks',
                'packs/reference/packs/husky-gitleaks',
                'packs/reference/packs/security-dependency-scan',
                'packs/reference/packs/security-license-check',
                'packs/reference/packs/security-disclosure',
                'packs/reference/packs/security-sast',
                'packs/reference/packs/security-container-scan',
                'packs/reference/packs/security-iac-scan',
                'packs/reference/packs/security-sbom-artifact',
                {
                  type: 'category',
                  label: 'GitHub workflows',
                  items: [
                    'packs/reference/packs/github-gitleaks-workflow',
                    'packs/reference/packs/github-dependency-scan-workflow',
                    'packs/reference/packs/github-license-check-workflow'
                  ]
                }
              ]
            },
            {
              type: 'category',
              label: 'Web quality foundation',
              items: [
                'packs/reference/packs/foundation-web-quality',
                'packs/reference/packs/web-npm-policy',
                'packs/reference/packs/web-typescript-config',
                'packs/reference/packs/web-eslint-config',
                'packs/reference/packs/web-stylelint-config',
                'packs/reference/packs/web-html-lint',
                'packs/reference/packs/web-accessibility-lint'
              ]
            },
            {
              type: 'category',
              label: 'Web testing foundation',
              items: [
                'packs/reference/packs/foundation-web-testing',
                'packs/reference/packs/web-vitest',
                'packs/reference/packs/web-component-tests',
                'packs/reference/packs/web-playwright'
              ]
            },
            {
              type: 'category',
              label: 'GitHub governance and CI',
              items: [
                'packs/reference/packs/repository-codeowners',
                'packs/reference/packs/repository-pull-request-template',
                'packs/reference/packs/github-ruleset',
                'packs/reference/packs/github-labels',
                'packs/reference/packs/github-dependabot',
                'packs/reference/packs/repository-renovate-config',
                'packs/reference/packs/github-ci-documentation',
                'packs/reference/packs/github-ci-dotnet',
                'packs/reference/packs/github-ci-web',
                'packs/reference/packs/github-format-check',
                'packs/reference/packs/github-workflow-hygiene',
                'packs/reference/packs/github-required-check',
                'packs/reference/packs/github-publish-nuget',
                'packs/reference/packs/release-notes'
              ]
            },
            {
              type: 'category',
              label: 'Azure infrastructure',
              items: ['packs/reference/packs/azure-bicep-lint']
            },
            {
              type: 'category',
              label: 'Coding agents',
              items: [
                'packs/reference/packs/agent-instructions',
                'packs/reference/packs/agent-mcp-config'
              ]
            }
          ]
        }
      ]
    },
    {
      type: 'category',
      label: 'Help and security',
      items: [
        'troubleshooting',
        {
          type: 'doc',
          id: 'threat-model',
          label: 'Usage threat model'
        }
      ]
    }
  ]
}

module.exports = sidebars
