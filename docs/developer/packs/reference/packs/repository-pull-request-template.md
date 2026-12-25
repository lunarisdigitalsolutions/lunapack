# repository-pull-request-template

Adds a pull request template. GitHub puts its text into the description of
every new pull request.

```powershell
luna install repository-pull-request-template@1.0.0
```

## What it installs

| File                               | Adds                                          |
| ---------------------------------- | --------------------------------------------- |
| `.github/pull_request_template.md` | The template, with a comment in each section. |

| Section                | Asks for                                                          |
| ---------------------- | ----------------------------------------------------------------- |
| What changed           | A few short points                                                |
| Why                    | The problem that the change solves, or the goal that it serves    |
| Work item              | The link or number of the issue, such as `Closes #123`            |
| How it was tested      | The automated tests, and what was tried by hand                   |
| Notes for the reviewer | Where to look closely, and what a consumer must change afterwards |
| Checklist              | Six lines that the author ticks                                   |

The checklist asks the author to read the diff once more, and asks about
tests, documentation, changes that concern security, new dependencies, and
secrets. Change the sections and the lines to the rules of your project.

GitHub reads the template from the default branch, so it applies after the
file is merged.

## Parameters

None.

## How it shares files

The template belongs to the project. Luna creates it when it is missing and
keeps an existing file unchanged.

## Known limits

- **Other locations.** GitHub also reads a template in the repository root
  and in `docs/`, and several templates in a folder `PULL_REQUEST_TEMPLATE/`.
  Luna looks only at `.github/pull_request_template.md`. Remove a template in
  another location, or do not install this pack.
- **Upper and lower case.** GitHub does not look at the case of the file
  name. A repository that has `.github/PULL_REQUEST_TEMPLATE.md` gets a second
  file on Linux. On Windows and macOS, the existing file usually counts as the
  same file and stays.
- **Nothing is enforced.** The template is a text. No check fails when a
  section is empty or a line is not ticked.
- **Other platforms.** The location is the one of GitHub.
- The text is English.

## What uninstall leaves

`luna uninstall repository-pull-request-template` deletes the template only
when Luna created it and you did not change it. Uninstall stops with
`Managed target '.github/pull_request_template.md' has changed` when you
edited the file that Luna created. Rename the file, run the uninstall again,
and give the file its name back when you want to keep it.
