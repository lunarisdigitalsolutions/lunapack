# repository-gitattributes

Adds line-ending rules, binary markers, and generated-file markers to
`.gitattributes`, so that every clone stores and checks out files the same way
on Windows, Linux, and macOS.

```powershell
luna install repository-gitattributes@1.0.0
```

## What it installs

One section in `.gitattributes`, between the lines
`# BEGIN Lunapack general attributes` and `# END Lunapack general attributes`:

| Rule                            | Effect                                                             |
| ------------------------------- | ------------------------------------------------------------------ |
| `* text=auto eol=lf`            | Git detects text files and stores and checks them out with LF.     |
| `*.bat`, `*.cmd`                | Checked out with CRLF, because these scripts only run on Windows.  |
| Images, fonts, archives, media  | Marked `binary`: no line-ending conversion and no text diff.       |
| Lock files of common ecosystems | Marked `linguist-generated`, which GitHub uses to collapse a diff. |

The pack does not set up Git LFS.

After the install, Luna shows how to convert files that are already committed:
run `git add --renormalize .` and commit the result on its own. When the
repository already had a `.gitattributes`, read
[How it shares the file](#how-it-shares-the-file) first.

## Parameters

None.

## How it shares the file

The pack uses the `section` merge method, so an existing `.gitattributes`
keeps its content and the section is added at the end. Other packs add their
own sections in the same way. See
[Share files between packs](../../explanation/shared-files.md).

In `.gitattributes`, a later line wins over an earlier line for the same file.
The section comes after the existing content, so its first rule,
`* text=auto eol=lf`, overrides every earlier rule that sets `text`, `-text`,
`eol`, or `binary`:

- line-ending rules for single file types, such as `*.sln text eol=crlf`;
- rules that switch conversion off, such as `*.dat -text` or `*.bin binary`.

Move these rules below the section before you run `git add --renormalize .`.
Otherwise Git converts the line endings of files that the earlier rules
protected, and that can damage a file that is not text.

The source of the section is in the pack folder `fragments/gitattributes/`,
without the leading dot that other merge inputs have. Git hosts reject a push
that contains a directory named `.gitattributes`.

## What uninstall leaves

`luna uninstall repository-gitattributes` removes the section and keeps the
rest of the file. A file that only had the section stays as an empty file.
Line endings that Git already converted stay converted.

Uninstall stops when `.gitattributes` was edited after the install. Lines that
you added below the section count as an edit.
