## Turn on Dependabot

The install wrote `.github/dependabot.yml`. Dependabot reads the file from
the default branch, so it starts after the file is merged.

- The file has one entry for each ecosystem that you selected. To add one
  later, copy an entry in the file and change its names.
- When your package files are not in the repository root, change
  `directory`, or use `directories` with a list.
- The commit prefixes are `ci: Dependencies:` for GitHub Actions and
  `build: Dependencies:` for the other ecosystems, without a scope. A title
  such as `build: Dependencies: bump example from 1.2.3 to 1.2.4` passes the
  commit rules of the pack `repository-commitlint`. When your repository has
  no such rules, you can shorten the prefix in the file.
- Use Dependabot or Renovate in one repository, not both. Two update tools
  open two pull requests for the same update.
