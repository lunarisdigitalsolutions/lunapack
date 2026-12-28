/** @type {import('stylelint').Config} */
export default {
  extends: ['stylelint-config-standard'],
  overrides: [
    {
      files: ['**/*.scss', '**/*.SCSS'],
      extends: ['stylelint-config-standard-scss']
    }
  ],
  // A comment that turns a rule off is needed and gives a reason.
  reportNeedlessDisables: true,
  reportDescriptionlessDisables: true
}
