## Apply the line-ending rules to existing files

Git applies `.gitattributes` to a file the next time it stages that file. Files
that are already committed keep their line endings until then. Convert them in
one separate commit:

```sh
git add --renormalize .
git commit -m "Normalize line endings"
```

Check an existing `.gitattributes` before you run these commands. A later line
wins over an earlier line for the same file, and the Lunapack section is at
the end of the file. Its first rule, `* text=auto eol=lf`, therefore overrides
every earlier rule that sets `text`, `-text`, `eol`, or `binary`:

- line-ending rules for single file types, such as `*.sln text eol=crlf`;
- rules that switch conversion off, such as `*.dat -text` or `*.bin binary`.

Move these rules below the Lunapack section first. Otherwise
`git add --renormalize .` converts the line endings of files that the earlier
rules protected, and that can damage a file that is not text.
