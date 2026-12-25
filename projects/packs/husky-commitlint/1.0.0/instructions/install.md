## Install the packages and try the hook

Run the install command for the repository's Node package manager, such as
`npm install`. It installs Husky and Commitlint and enables the hooks in this
clone. Every developer runs it once after cloning.

From then on, Git checks the message of every commit against
`.commitlintrc.cjs` and rejects a message that breaks a rule. A message such
as `feat: Add the order export` passes.

The commit-msg hook runs every script in `.husky/commit-msg.d/` in file name
order and passes the path of the message file as the first argument. Add your
own check as a script in that folder, or keep it in `.husky/commit-msg` outside
the Lunapack section.
