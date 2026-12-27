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

## Which tools read which file

Checked against the vendor documentation on 25 December 2026.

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

The two formats differ, so do not copy an entry from one file to the other:

|                         | `.mcp.json`                     | `.vscode/mcp.json`                     |
| ----------------------- | ------------------------------- | -------------------------------------- |
| Key with the servers    | `mcpServers`                    | `servers`                              |
| Environment variable    | `${NAME}` or `${NAME:-default}` | `${env:NAME}`                          |
| Value that is asked for | Not supported                   | `${input:id}`, declared under `inputs` |
| Comments                | No                              | The editor accepts them                |

Sources:
[Claude Code: MCP](https://code.claude.com/docs/en/mcp),
[Visual Studio Code: MCP configuration reference](https://code.visualstudio.com/docs/copilot/reference/mcp-configuration),
and
[Copilot CLI: Adding MCP servers](https://docs.github.com/en/copilot/how-tos/copilot-cli/customize-copilot/add-mcp-servers).

## Add a server

The names, the package, and the address in these examples are placeholders.
Replace them with a server that you reviewed.

In `.mcp.json`, a server that runs on the computer, and a server that is
reached over HTTP:

```json
{
  "mcpServers": {
    "search": {
      "type": "stdio",
      "command": "npx",
      "args": ["-y", "@example/search-server@1.4.2"],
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
- The file must be valid JSON. Visual Studio Code accepts comments in
  `.vscode/mcp.json`, and Luna does not: the install stops with
  `JSON merge requires valid UTF-8 JSON` and changes no file. Remove the
  comments, or install with `formats=portable` only.

## What uninstall leaves

`luna uninstall agent-mcp-config` removes the pack from `lunapack.yml` and
leaves both files as they are, also when the pack created them. The files
are the list of servers of your project, and Luna does not remove merged
JSON values. Servers that you added do not stop the uninstall. Delete a file
by hand when no tool should read it any more.
