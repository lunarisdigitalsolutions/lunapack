## Finish the repository setup

Run the install command for the repository's Node package manager, such as
`npm install`. It installs Husky, lint-staged, and Commitlint and enables the
Git hooks in this clone. Every developer runs it once after cloning. Commit
`package.json` and the lock file; `node_modules/` is ignored.

From then on, Git checks every commit message against `.commitlintrc.cjs`, and
lint-staged runs before every commit. lint-staged has no task yet: the entry
`lint-staged.placeholder` in `package.json` matches no file and only keeps
lint-staged from stopping the commit. Packs that format or check staged files
add their tasks next to it.

`README.md` has no title unless you passed `projectName`. Add a first-level
heading at the top of the file when it has none.
