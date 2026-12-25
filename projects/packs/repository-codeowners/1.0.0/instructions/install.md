## Check the code owners

The install added a section to `.github/CODEOWNERS`. Its one rule gives every
file to the default owner.

- Add your own rules **below** the line `# END Lunapack code owners`. The last
  line that matches a file decides its owners.
- When the file already had rules, the section is now at the end, and its
  `*` rule wins over every rule above it. Move the whole section, from its
  `BEGIN` line to its `END` line, to the top of the file.
- A code owner is asked for a review. A review by a code owner is required
  only when a ruleset or a branch protection rule says so.
