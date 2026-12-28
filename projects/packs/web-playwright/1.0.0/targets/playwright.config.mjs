import { createConfig } from './playwright.base.mjs'

export default createConfig({
  // The built output. Set "singlePage" to true when the client handles the
  // routes. To use a server of your own, replace both lines with "command"
  // and "url", for example 'npm run preview' and 'http://localhost:4173/'.
  build: {
    directory: '{{ buildDirectory | string.replace "\\" "/" }}',
    singlePage: false
  },
  // The development server, used with E2E_SERVER=dev.
  dev: {
    command: 'npm run dev',
    url: 'http://localhost:5173/'
  },
  // Add 'firefox' or 'webkit', and run init.ps1 again.
  browsers: ['chromium']
})
