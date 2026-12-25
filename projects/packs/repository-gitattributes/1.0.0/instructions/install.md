## Apply the line-ending rules to existing files

Git applies `.gitattributes` to a file the next time it stages that file. Files
that are already committed keep their line endings until then. Convert them in
one separate commit:

```sh
git add --renormalize .
git commit -m "Normalize line endings"
```

In `.gitattributes`, a later line wins over an earlier line for the same file.
If the file already had rules for single file types, such as
`*.sln text eol=crlf`, move them below the Lunapack section so that they still
apply.
