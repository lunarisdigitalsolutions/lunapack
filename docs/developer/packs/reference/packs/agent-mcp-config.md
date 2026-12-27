# agent-mcp-config

Adds the file in which a repository lists its Model Context Protocol (MCP)
servers, so that every developer and every coding agent gets the same tool
servers. The list starts empty.

```powershell
luna install agent-mcp-config@1.0.0
```

An MCP server gives an agent tools, such as a search in your documentation
or access to an issue tracker.

## What it installs

| File               | Content                | Installed                   |
| ------------------ | ---------------------- | --------------------------- |
| `.mcp.json`        | `{ "mcpServers": {} }` | By default.                 |
| `.vscode/mcp.json` | `{ "servers": {} }`    | Only with `formats=vscode`. |

The pack adds no server. A server is code that runs on the computer of every
developer who opens the repository, and the pack cannot know which servers
you trust. An example with `npx -y` and no version would also run whatever
is the newest release on the day of the first start.

## Parameters

| Parameter | Type                | Required | Default    | Values               |
| --------- | ------------------- | -------- | ---------- | -------------------- |
| `formats` | enum, more than one | No       | `portable` | `portable`, `vscode` |

- `portable` adds `.mcp.json` in the root, with the key `mcpServers`.
- `vscode` adds `.vscode/mcp.json`, with the key `servers`.

To install both files, name both values:

```powershell
luna install agent-mcp-config@1.0.0 -p formats=portable -p formats=vscode
```

With `vscode`, check that Git does not ignore the file. See
[`.vscode/mcp.json` and `.gitignore`](#vscodemcpjson-and-gitignore).

## Which tools read which file

Checked against the vendor documentation on 25 December 2026. A statement
with its own date was checked on that date.

| File               | Read by                                                                             |
| ------------------ | ----------------------------------------------------------------------------------- |
| `.mcp.json`        | Claude Code, Copilot in Visual Studio Code, and Copilot CLI.                        |
| `.vscode/mcp.json` | The MCP client of the Visual Studio Code editor. Copilot does not read it directly. |

`.mcp.json` is the default because one file serves the three tools. The
Visual Studio Code documentation names it for new Copilot configurations and
calls `.vscode/mcp.json` the format of its deprecated Local harness. The
editor forwards a server from `.vscode/mcp.json` to a Copilot session only
when the server needs no `${input:...}` value. Choose `vscode` when your
team uses a version of the editor that reads only that file.

The Copilot cloud agent and Copilot code review on GitHub.com read neither
file. Their servers are a setting of the repository on GitHub.

Two tools read `.mcp.json` in a way that you should know (both checked on
27 December 2026):

- **Copilot CLI.** Its documentation calls `.mcp.json` the "local or
  per-checkout configuration" and `.github/mcp.json` the "shared
  configuration that is committed to the repository". Both accept the key
  `mcpServers`. When both files are in one folder, `.mcp.json` wins. The
  pack writes `.mcp.json`, because that is the file that Claude Code and
  Visual Studio Code read as well, and it does not write
  `.github/mcp.json`.
- **Visual Studio.** Microsoft Learn lists `<SOLUTIONDIR>\.mcp.json` as the
  location for "an MCP configuration that you can track in source control
  for a repository", and `<SOLUTIONDIR>\.vscode\mcp.json` as "typically not
  source controlled". Its example of `.mcp.json` has the key `servers`. The
  page does not name `mcpServers`, so it is not confirmed that Visual
  Studio reads the servers of the file that this pack writes. Try it with
  one server before your team relies on it. See
  [Use MCP servers](https://learn.microsoft.com/en-us/visualstudio/ide/mcp-servers),
  last changed on 14 October 2026.

The two formats differ, so do not copy an entry from one file to the other:

|                         | `.mcp.json`                     | `.vscode/mcp.json`                     |
| ----------------------- | ------------------------------- | -------------------------------------- |
| Key with the servers    | `mcpServers`                    | `servers`                              |
| Environment variable    | `${NAME}` or `${NAME:-default}` | `${env:NAME}`                          |
| Value that is asked for | Not supported                   | `${input:id}`, declared under `inputs` |

Sources:
[Claude Code: MCP](https://code.claude.com/docs/en/mcp),
[Visual Studio Code: MCP configuration reference](https://code.visualstudio.com/docs/copilot/reference/mcp-configuration),
and
[Copilot CLI: Adding MCP servers](https://docs.github.com/en/copilot/how-tos/copilot-cli/customize-copilot/add-mcp-servers).

## Add a server

The names, the package, and the address in these examples are made up. No
package `@<publisher>/<server>` exists: the angle brackets mark what you
replace, and npm accepts no such name. The examples do not start a server
as they are. Replace the placeholders with a server that you reviewed.

In `.mcp.json`, a server that runs on the computer, and a server that is
reached over HTTP:

```json
{
  "mcpServers": {
    "search": {
      "type": "stdio",
      "command": "npx",
      "args": ["-y", "@<publisher>/<server>@1.4.2"],
      "env": {
        "SEARCH_API_KEY": "${SEARCH_API_KEY}"
      }
    },
    "docs": {
      "type": "http",
      "url": "https://mcp.example.com/mcp",
      "headers": {
        "Authorization": "Bearer ${DOCS_API_TOKEN}"
      }
    }
  }
}
```

- Name an exact version, as in `@1.4.2`. Without a version, `npx -y` runs
  the newest release, also one that was published an hour ago.
- Write no token into the file. `${SEARCH_API_KEY}` takes the value from an
  environment variable of the developer. Claude Code starts a server whose
  variable is not set with the text `${SEARCH_API_KEY}` and shows a
  warning.
- In Claude Code, an entry with a `url` needs a `type`.
- The examples have no `tools` field. Some examples of GitHub and of Visual
  Studio Code have `"tools": ["*"]`, which makes every tool of the server
  available. Neither documentation calls the field required, and Copilot
  CLI names `*` as its default (checked on 27 December 2026). Add the
  field to limit a server to the tools that you name.

The same HTTP server in `.vscode/mcp.json`. The editor asks for the token at
the first start and stores it:

```json
{
  "inputs": [
    {
      "type": "promptString",
      "id": "docs-token",
      "description": "Token of the documentation server",
      "password": true
    }
  ],
  "servers": {
    "docs": {
      "type": "http",
      "url": "https://mcp.example.com/mcp",
      "headers": {
        "Authorization": "Bearer ${input:docs-token}"
      }
    }
  }
}
```

## What to know before you add a server

The pack writes a file. It does not make a server safe, and it checks no
server.

- **A server runs with your rights.** A server that runs on the computer can
  read and change what the developer who started it can. Treat it like any
  other dependency: know who publishes it, and name an exact version.
- **Review the files like code.** A change to `.mcp.json` or
  `.vscode/mcp.json` can start a new program on every computer that opens
  the repository. Give the files an owner, for example with
  [`repository-codeowners`](repository-codeowners.md).
- **What a client asks before it starts a server differs.** Claude Code asks
  each developer once for each server of `.mcp.json` in an interactive
  session. It does not ask in a run with `claude -p`. Copilot CLI loads the
  servers after the developer trusted the folder. Visual Studio Code starts
  the servers of a trusted workspace without a further question, also after
  the file changed.
- **Answers of a server are input, not instructions.** A server that reads
  web pages or issues can pass on text that tries to steer the agent.
- **No secrets in the files.** Use the placeholders above. A secret scan,
  for example [`foundation-security`](foundation-security.md), also covers
  these files.

## When the file is already there

The pack uses the `json` merge method. Luna keeps every server and every
other key of an existing file, and adds the key with the empty list only
when it is missing.

- Luna writes the file again with two spaces for each level, so the layout
  of an existing file can change. Its values do not.
- The file must be valid JSON without comments. For a file with a comment,
  the install stops with `JSON merge requires valid UTF-8 JSON` and changes
  no file. Remove the comments, or install with `formats=portable` only.

## Known limits

- **Line endings on Windows.** On Windows, Luna writes a file that it
  merges with CRLF line endings and without a line break at the end. It
  does so also when the key was already there. A new file has LF line
  endings and a final line break. A check with Prettier then fails for the
  merged file. Format it once, for example with
  `npx prettier --write .mcp.json`. Only white space changes.
- **Byte order mark.** For a file that starts with a UTF-8 byte order mark,
  the install stops with `JSON merge requires valid UTF-8 JSON`, followed by
  `'0xEF' is an invalid start of a value`, and changes no file. The message
  does not name the file. Save `.mcp.json` and `.vscode/mcp.json` as UTF-8 without a
  byte order mark, and install again.
- **Comments.** See above. The message does not name the file either.

### `.vscode/mcp.json` and `.gitignore`

The pack `repository-gitignore` in version 1.0.0, which
[`foundation-repository`](foundation-repository.md) installs, ignores
`.vscode/*` and excepts five kinds of files. `mcp.json` is not among them.
Next to it, Git ignores `.vscode/mcp.json`, and the file never reaches your
team. The same holds for every `.gitignore` with such a rule.

Add this line at the end of `.gitignore`, below the sections that Luna
manages, so that it comes after the rule `.vscode/*`:

```text
!.vscode/mcp.json
```

Then check it. The command prints nothing when Git no longer ignores the
file:

```powershell
git check-ignore -v .vscode/mcp.json
```

The pack does not add the line itself. Luna adds a section at the end of
`.gitignore`, and the last rule that matches wins, so the line would have
no effect whenever `repository-gitignore` is installed after this pack.
`.mcp.json` in the root is not affected.

## What uninstall leaves

`luna uninstall agent-mcp-config` removes the pack from `lunapack.yml` and
leaves both files as they are, also when the pack created them. The files
are the list of servers of your project, and Luna does not remove merged
JSON values. Servers that you added do not stop the uninstall. Delete a file
by hand when no tool should read it any more.
