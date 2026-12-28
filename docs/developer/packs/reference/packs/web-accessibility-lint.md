# web-accessibility-lint

Adds static accessibility rules for HTML files to the step of
[`web-html-lint`](web-html-lint.md), which it installs.

```powershell
luna install web-accessibility-lint@1.0.0
```

Run `npm install` and then `./lint.ps1`.

## What it installs

The pack adds the preset `html-validate:a11y` to `extends` in
`.htmlvalidate.json`. It adds no package and no step of its own. The rules
report, for example:

- an image without a text alternative;
- a form without a submit button;
- an empty heading or page title;
- a button without a `type`;
- a focusable element that is hidden from assistive technology.

## What it does not cover

- **JSX and framework templates.** The rules read `*.html` files only. For a
  framework, add its accessibility plugin to `eslint.config.mjs`, such as the
  template rules of angular-eslint or `eslint-plugin-vuejs-accessibility`.
  The pack does not install `eslint-plugin-jsx-a11y`: its last release, 6.10.2,
  does not accept ESLint 10 as a peer dependency, so `npm install` would stop.
- **The running page.** Contrast, focus order, keyboard use, and content that
  a script adds are not visible in a source file. Test them in a browser, with
  a tool such as axe and by hand.

A run without a finding does not mean that a page is accessible, and it says
nothing about conformance with WCAG or a law.

## What uninstall leaves

The entry in `.htmlvalidate.json`. Remove it by hand to turn the rules off.
