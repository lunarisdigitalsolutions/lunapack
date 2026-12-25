## Start checking links

Run the install command of the repository's Node package manager, such as
`npm install`. It installs remark and its link plugins. Then check every
Markdown file:

```sh
pwsh ./lint.ps1
```

The check covers links to files and headings in this repository. To check
links to other sites as well, set `LINK_CHECK_EXTERNAL` to `true` for one run.
Do that in a scheduled job, not for every pull request, because another site
that is down then fails the run.
