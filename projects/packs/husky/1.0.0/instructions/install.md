## Install and initialize Husky

Run the install command for the repository's Node package manager. Then run the
`prepare` script once if the package manager does not run lifecycle scripts.

The pre-commit hook runs every script in `.husky/pre-commit.d/` in file name
order. Other packs add their checks there. Add your own check as a script in
that folder, or keep it in `.husky/pre-commit` outside the Lunapack section.
