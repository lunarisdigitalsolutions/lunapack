# repository-readme

Adds a skeleton to the root `README.md` that explains what the repository is
for and how to build, run, and test it.

```powershell
luna install repository-readme@1.0.0 -p projectName="Order service"
```

## What it installs

One section in `README.md`, between the lines
`<!-- BEGIN Lunapack repository overview -->` and
`<!-- END Lunapack repository overview -->`. It has the headings Purpose,
Build, Run, and Test. Under each heading, a short note says what belongs
there. Replace every note with the facts of your repository.

## Parameters

| Parameter     | Type   | Required | Default | Effect                                                          |
| ------------- | ------ | -------- | ------- | --------------------------------------------------------------- |
| `projectName` | string | No       | Empty   | Adds `# <projectName>` as the title above the section headings. |

Leave `projectName` out when `README.md` already has a title. The section
then starts with the Purpose heading.

## How it shares the file

The pack uses the `section` merge method, so an existing `README.md` keeps its
content and the section is added at the end. Other packs add their own
sections in the same way; `repository-tasks` adds a Tasks section. See
[Share files between packs](../../explanation/shared-files.md).

## What uninstall leaves

`luna uninstall repository-readme` removes the section and keeps the rest of
the file, but only while `README.md` still has the content that Luna wrote.

You are meant to edit this file, so expect uninstall to stop with
`Managed target 'README.md' has changed`. To uninstall anyway, save your
README text elsewhere, restore the file as it was after the install, for
example from Git history, uninstall, and put your text back.
