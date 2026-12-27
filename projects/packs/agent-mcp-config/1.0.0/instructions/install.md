## Add tool servers with care

The configuration has no server yet. A server that you add runs with the
rights of the developer who starts it, so review every change to these files
like code.

- Name an exact version of each server, not `latest`.
- Write no secret into the files. Refer to an environment variable instead.
- Tell the team when you add a server. Some clients ask each developer
  before they start a server of the repository, and others start it once the
  folder is trusted.

If you installed `.vscode/mcp.json`, check that Git does not ignore it:
`git check-ignore -v .vscode/mcp.json` prints nothing for a file that Git
adds. A `.gitignore` with the rule `.vscode/*`, such as the one of
`repository-gitignore`, ignores the file. Add the line `!.vscode/mcp.json`
at the end of `.gitignore`, after the rule `.vscode/*`.
