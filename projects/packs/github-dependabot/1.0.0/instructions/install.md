## Turn on Dependabot

The install wrote `.github/dependabot.yml`. Dependabot reads the file from
the default branch, so it starts after the file is merged.

- The file has one entry for each ecosystem that you selected. To add one
  later, copy an entry in the file and change its names.
- When your package files are not in the repository root, change
  `directory`, or use `directories` with a list.
- The commit prefixes are `ci` for GitHub Actions and `build` for the other
  ecosystems, each with the scope `deps`. When a commit rule of your
  repository has a fixed list of scopes, allow `deps` and `deps-dev` there.
- Use Dependabot or Renovate in one repository, not both. Two update tools
  open two pull requests for the same update.
