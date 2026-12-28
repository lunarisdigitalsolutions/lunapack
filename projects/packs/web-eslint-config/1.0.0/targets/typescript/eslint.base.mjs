// The shared rules. Change rules for this project in eslint.config.mjs.
import comments from '@eslint-community/eslint-plugin-eslint-comments'
import js from '@eslint/js'
import { defineConfig, globalIgnores } from 'eslint/config'
import globals from 'globals'
import tseslint from 'typescript-eslint'

export default defineConfig(
  // Scripts in .github/ come from packs or belong to the pipeline.
  globalIgnores(['**/dist/', '**/coverage/', '.github/']),
  {
    files: ['**/*.{js,mjs,cjs,jsx,ts,tsx,mts,cts}'],
    extends: [js.configs.recommended],
    plugins: { 'eslint-comments': comments },
    languageOptions: {
      globals: { ...globals.browser, ...globals.node },
      parserOptions: { ecmaFeatures: { jsx: true } }
    },
    linterOptions: { reportUnusedDisableDirectives: 'error' },
    rules: {
      // Limits for size and nesting. Blank lines and comments do not count.
      'max-lines': [
        'error',
        { max: 300, skipBlankLines: true, skipComments: true }
      ],
      'max-lines-per-function': [
        'error',
        { max: 30, skipBlankLines: true, skipComments: true }
      ],
      complexity: ['error', 14],
      'max-depth': ['error', 4],
      eqeqeq: 'error',
      // A comment that turns a rule off names the rule and the reason.
      'eslint-comments/no-unlimited-disable': 'error',
      'eslint-comments/require-description': 'error'
    }
  },
  {
    // These rules read the types, so tsconfig.json must include every file.
    files: ['**/*.{ts,tsx,mts,cts}'],
    extends: [
      tseslint.configs.strictTypeChecked,
      tseslint.configs.stylisticTypeChecked
    ],
    languageOptions: {
      parserOptions: {
        projectService: true,
        tsconfigRootDir: import.meta.dirname
      }
    }
  },
  {
    files: ['**/*.{test,spec}.*'],
    rules: { 'max-lines-per-function': 'off' }
  }
)
