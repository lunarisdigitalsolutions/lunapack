## Check accessibility in HTML files

The HTML step of `lint.ps1` now also reports accessibility findings, such as
an image without a text alternative.

The rules read HTML files only. They do not check JSX or framework templates,
and they cannot see contrast, focus order, or what a script changes in the
browser. Test those in the running application. A run without a finding does
not mean that a page is accessible.
