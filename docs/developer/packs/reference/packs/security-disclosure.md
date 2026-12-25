# security-disclosure

Publishes how to report a vulnerability: a security policy in `SECURITY.md`
and, on request, a `security.txt` file that follows
[RFC 9116](https://www.rfc-editor.org/rfc/rfc9116).

```powershell
luna install security-disclosure@1.0.0 -p securityContact=mailto:security@example.com
```

For a site that is reachable from the internet, add `security.txt`:

```powershell
luna install security-disclosure@1.0.0 `
  -p securityContact=mailto:security@example.com `
  -p securityTxt=true `
  -p securityTxtExpires=2027-06-30T00:00:00Z `
  -p securityTxtCanonical=https://www.example.com/.well-known/security.txt
```

The pack writes down a way to report. It does not create the mailbox or the
form, and it does not make anyone read it. Before you publish the files, make
sure that the contact works and that the answer times in `SECURITY.md` are
ones that your team keeps.

## What it installs

| File                       | Installed               | Adds                                                   |
| -------------------------- | ----------------------- | ------------------------------------------------------ |
| A section in `SECURITY.md` | Always                  | Supported versions, how to report, and what to expect. |
| `.well-known/security.txt` | With `securityTxt=true` | The contact, the expiry date, and the languages.       |

### `SECURITY.md`

The policy has the title `# Security policy` and three parts:

- **Supported versions:** the latest released version gets security fixes.
- **Report a vulnerability:** not in public, but to the contact. It lists what
  a report should contain.
- **What to expect:** a confirmation within five working days, an answer on
  whether the problem could be reproduced, and a note when a fix is released.

GitHub and other platforms show a `SECURITY.md` in the repository root as the
security policy of the repository.

The text is a starting point. When it is not true for your project, change it.
Luna then treats the file as edited, see
[What uninstall leaves](#what-uninstall-leaves).

### `security.txt`

```text
# Where to report a security problem of this site, in the format of RFC 9116.
# Renew "Expires" before that date. A file that has expired counts as missing.
Contact: mailto:security@example.com
Expires: 2027-06-30T00:00:00Z
Preferred-Languages: en
Canonical: https://www.example.com/.well-known/security.txt
```

RFC 9116 requires the fields `Contact` and `Expires`.

- **Renew `Expires`.** The date is a fixed value that you pass at install
  time. Nothing renews it. RFC 9116 recommends a date less than a year ahead,
  and a reader treats a file whose date has passed as if there were none. Put
  the renewal into your calendar, and change the date in the file by hand.
- **Serve the file from the site.** A reader asks for
  `https://<your site>/.well-known/security.txt`. The file in the repository
  root does nothing until the site serves it at that path, over HTTPS. A
  static site serves it from the folder that becomes the web root, which is
  `public/` or `static/` for many site generators, or `wwwroot/` for an
  ASP.NET Core application. Install the file there with a remapping:

  ```powershell
  luna install security-disclosure@1.0.0 `
    -p securityContact=mailto:security@example.com `
    -p securityTxt=true `
    -p securityTxtExpires=2027-06-30T00:00:00Z `
    --remap-directory .well-known=public/.well-known --save-remap
  ```

  Check that your build copies folders whose name starts with a dot. See
  [Remap managed targets](../../../remap-targets.md).

- **`Canonical`** names the address at which the file is served. Leave the
  parameter out when you do not know it yet. The file then has no such field.

The pack does not sign the file.

## Parameters

| Parameter              | Type   | Required                | Default | Use                                                                         |
| ---------------------- | ------ | ----------------------- | ------- | --------------------------------------------------------------------------- |
| `securityContact`      | string | Yes                     | None    | Where to report: an address that starts with `mailto:` or `https://`.       |
| `securityPolicyTitle`  | bool   | No                      | `true`  | `false` leaves the title out, for a `SECURITY.md` that already has one.     |
| `securityTxt`          | bool   | No                      | `false` | `true` also installs `.well-known/security.txt`.                            |
| `securityTxtExpires`   | string | With `securityTxt=true` | None    | The expiry date, such as `2027-06-30T00:00:00Z`.                            |
| `securityTxtCanonical` | string | No                      | Empty   | The `https://` address at which the site serves the file.                   |
| `securityTxtLanguages` | string | No                      | `en`    | Language tags of the languages in which reports are read, such as `en, de`. |

A pack manifest cannot describe the form of a string, so nothing checks these
values. The pack does not check that the contact starts with `mailto:` or
`https://`, that `securityTxtExpires` is a date, that the date is in the
future, or that the languages are language tags. Check the installed files
yourself.

The pack changes a value in two ways only. It writes each value on one line:
a line break inside a value becomes a space, so a value cannot add a field to
`security.txt`. In `SECURITY.md`, a contact that starts with `mailto:` is
shown as the address alone.

## How it shares files

`SECURITY.md` receives a marked section between the lines
`<!-- BEGIN Lunapack vulnerability reporting -->` and
`<!-- END Lunapack vulnerability reporting -->`. See
[Share files between packs](../../explanation/shared-files.md).

When `SECURITY.md` existed before the install, its content stays, and the
section is added below it. A Markdown file has one title. When your file
already has one, install the section without its title:

```powershell
luna install security-disclosure@1.0.0 `
  -p securityContact=mailto:security@example.com `
  -p securityPolicyTitle=false
```

Without `securityPolicyTitle=false`, the file has two first-level headings,
and a Markdown check such as markdownlint reports the second one (rule
`MD025`). Luna cannot see whether the file has a title, so you make this
choice. A file with your policy and the section still has two policies. Read
both and remove what your own text says twice.

To keep your own policy and install only `security.txt`, leave the section
out:

```powershell
luna install security-disclosure@1.0.0 `
  -p securityContact=mailto:security@example.com `
  -p securityTxt=true `
  -p securityTxtExpires=2027-06-30T00:00:00Z `
  --remap-file SECURITY.md=@ignore --save-remap
```

### With `github-community-health`

`github-community-health@1.0.0` copies a whole `SECURITY.md` with its own
policy, which names the address from its `securityUrl` parameter. It does not
share the file. What happens depends on the order:

| Order                                           | Result                                                                                                                                |
| ----------------------------------------------- | ------------------------------------------------------------------------------------------------------------------------------------- |
| `github-community-health` first, then this pack | Both install. `SECURITY.md` has the copied policy and, below it, the section of this pack: two policies and two first-level headings. |
| This pack first, then `github-community-health` | The second install stops with `Target 'SECURITY.md' is already managed by 'security-disclosure'` and changes nothing.                 |

To end up with one policy, leave `SECURITY.md` out of one of the two packs.
The option works in both orders.

Keep the policy of `security-disclosure`:

```powershell
luna install security-disclosure@1.0.0 -p securityContact=mailto:security@example.com
luna install github-community-health@1.0.0 `
  -p projectName="My project" `
  -p projectEmail=team@example.com `
  -p securityUrl=https://example.com/security `
  -p supportUrl=https://example.com/support `
  --remap-file SECURITY.md=@ignore --save-remap
```

`github-community-health` then installs `CODE_OF_CONDUCT.md` and `SUPPORT.md`
only. Luna prints the warning
`Managed file target 'SECURITY.md' could not be resolved while rendering 'SUPPORT.md'`,
and the link from `SUPPORT.md` to `SECURITY.md` is written as expected.

Keep the policy of `github-community-health`, for example to add only
`security.txt`:

```powershell
luna install security-disclosure@1.0.0 `
  -p securityContact=mailto:security@example.com `
  --remap-file SECURITY.md=@ignore --save-remap
```

`--save-remap` records the choice in `lunapack.yml`, so a later update keeps
it. See [Remap managed targets](../../../remap-targets.md).

## Known limits

- The policy names one supported version and one answer time. It has no rules
  for researchers, no scope, and no statement on publication, which a full
  coordinated disclosure policy has.
- The text is English.
- `security.txt` has no `Policy`, `Encryption`, or `Acknowledgments` field.
  Add them by hand when you need them.

## What uninstall leaves

`luna uninstall security-disclosure` removes its section from `SECURITY.md`
and deletes `security.txt`. `SECURITY.md` stays as an empty file when it only
had the section.

Uninstall stops with `Managed target '<path>' has changed` when you edited
`SECURITY.md`, or when you renewed the date in `security.txt`. Both are normal
here. Luna deletes none of your text. To uninstall anyway, rename the file
that Luna names, run the uninstall again, and give the file its name back
when you want to keep it.
