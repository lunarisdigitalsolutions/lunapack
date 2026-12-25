# security-secret-scanning-gitleaks

Scans a Git repository for secrets, such as access tokens and private keys,
with [Gitleaks](https://github.com/gitleaks/gitleaks). One script scans what
is staged for the next commit or the whole history, with the rules that are
built into Gitleaks and an allow list that the project owns.

```powershell
luna install security-secret-scanning-gitleaks@2.0.0
```

The first public version is 2.0.0. A pack with this ID and the version 1.0.0
was published in a private catalog, with other content. See
[Coming from version 1.0.0](#coming-from-version-100).

After the install, scan the history once:

```powershell
./eng/security/secret-scan.ps1
```

The pack needs PowerShell 7 or later and Git. To scan before every commit, add
[`husky-gitleaks`](husky-gitleaks.md). To scan every pull request on GitHub,
add [`github-gitleaks-workflow`](github-gitleaks-workflow.md).

A scan reports what matches a known pattern. A clean scan does not show that
the repository holds no secret.

## What it installs

| File                           | Adds                                                                  |
| ------------------------------ | --------------------------------------------------------------------- |
| `eng/security/secret-scan.ps1` | The script that gets Gitleaks and runs the scan.                      |
| `.gitleaks.toml`               | The configuration: the built-in rules, and a place for an allow list. |
| A section in `.gitignore`      | A line that ignores `.tools/`, where the script keeps Gitleaks.       |

### Run a scan

| Command                                        | Scans                                            |
| ---------------------------------------------- | ------------------------------------------------ |
| `./eng/security/secret-scan.ps1`               | Every commit of the repository, on all branches. |
| `./eng/security/secret-scan.ps1 -Scope staged` | What is staged for the next commit.              |

Further arguments go to Gitleaks. This scans only the commits that a branch
adds:

```powershell
./eng/security/secret-scan.ps1 --log-opts "origin/main..HEAD"
```

The script does not accept `--exit-code`, because it sets that option itself.
It ends with exit code `2` when you pass it.

| Exit code | Meaning                                                                                                     |
| --------- | ----------------------------------------------------------------------------------------------------------- |
| `0`       | No finding.                                                                                                 |
| `1`       | At least one finding.                                                                                       |
| `2`       | The scan could not run: no Git repository, no download, a `.gitleaks.toml` with an error, or another error. |

A finding and an error have different exit codes. Gitleaks itself ends with
the same code for both, so the script asks it for another code for findings.
A `.gitleaks.toml` that Gitleaks cannot read therefore gives exit code `2`
with the message of Gitleaks, and not a finding.

The output has no color when it does not go to a terminal, or when the
environment variable `NO_COLOR` is set.

Each finding names the rule, the file, the line, the commit, and a
fingerprint. The secret itself is not printed.

A finding in the history stays a finding after a later commit removed the
value, because everyone with the repository can still read it. Revoke the
secret and replace it. Then record the finding as handled, as described in the
next section.

### Allow a value that is not a secret

Gitleaks also reports values that only look like secrets, such as sample keys
in documentation. Use the narrowest way that fits, and write down why the
value is safe:

1. **One line.** End the line with the comment `gitleaks:allow`.
2. **One finding in the history.** Add its fingerprint to a file named
   `.gitleaksignore` in the repository root, one fingerprint on each line.
3. **A value or a file wherever it appears.** Add an entry to
   `.gitleaks.toml`:

   ```toml
   [[allowlists]]
   description = "Sample keys in the API documentation. They open nothing."
   paths = ['''^docs/api/samples/.*\.http$''']
   ```

   `paths` are regular expressions for the file path. `regexes` are regular
   expressions for the secret that was found.

Each entry hides findings in every later scan. Who may add one, and who reviews
it, is a decision for your team.

### How the script gets Gitleaks

The script uses Gitleaks 8.30.1 and no other version. On its first run in a
clone, it downloads the archive for your operating system from the release
page of the Gitleaks project on GitHub, compares its SHA-256 checksum with the
value that is written in the script, and unpacks the program to
`.tools/gitleaks/8.30.1/`. When the checksum differs, the script deletes the
download, reports both values, and ends with exit code `2`. Later runs start
the program from `.tools/` and need no network.

The script checks the download and not the program that it keeps. When the
kept file is empty or cannot be started, the script ends with exit code `2`
and tells you to delete the folder `.tools/gitleaks`. The next run downloads
the program again.

The script has checksums for Windows, Linux, and macOS, each on x64 and Arm64.
On another system it ends with exit code `2`.

The pack does not use the Gitleaks container image, so it needs no container
runtime, and it does not use the Gitleaks GitHub Action, which needs a licence
key for organization accounts.

## Parameters

None.

## How it shares files

`.gitignore` receives a marked section between the lines
`# BEGIN Lunapack downloaded tool ignores` and
`# END Lunapack downloaded tool ignores`. See
[Share files between packs](../../explanation/shared-files.md).

`.gitleaks.toml` belongs to the project. Luna creates it when it is missing
and keeps an existing file unchanged. In that case, check that your file has
these lines, so that the built-in rules apply:

```toml
[extend]
useDefault = true
```

## Coming from version 1.0.0

Version 1.0.0 came from a private catalog. It installed `scripts/gitleaks.ps1`
and `scripts/gitleaks.sh`, which ran the newest Gitleaks container image, and
it had the parameter `shells`. Version 2.0.0 has one PowerShell script in
`eng/security/`, needs no container runtime, and has no parameter.

`luna update` does not move a project to 2.0.0. An installed pack stays with
the source that it came from, and Luna prints `No updates are available.` An
install of 2.0.0 on top stops:

```text
error: Pack 'security-secret-scanning-gitleaks' is already installed as version '1.0.0', which conflicts with version '2.0.0'.
```

Uninstall the old version and install the new one:

1. When you changed `.gitleaks.toml` after the install, rename it, for example
   to `.gitleaks.toml.keep`. Luna does not uninstall a file that has changed.
   Do the same for a script that you changed.
2. Uninstall version 1.0.0. This works while its source is still configured,
   also when the source no longer has the pack. Luna then warns that the
   uninstall hooks are unavailable and continues:

   ```powershell
   luna uninstall security-secret-scanning-gitleaks
   ```

3. Add the source that has the public packs when the project does not have it
   yet. Remove the private source when no other installed pack uses it.
4. Give `.gitleaks.toml.keep` its name back.
5. Install the new version, or a pack that includes it, such as
   [`foundation-security`](foundation-security.md):

   ```powershell
   luna install security-secret-scanning-gitleaks@2.0.0
   ```

   Luna keeps your `.gitleaks.toml` and reports it as skipped. Rules that you
   added to it still apply.

6. Replace calls of `scripts/gitleaks.ps1` and `scripts/gitleaks.sh` in hooks,
   pipelines, and documentation with `eng/security/secret-scan.ps1`. The old
   scripts scanned the files of the working folder. The new script scans the
   Git history, or what is staged with `-Scope staged`.

There is no Bash script any more. A computer that runs the scan needs
PowerShell 7.

## Known limits

- The scan covers what Git tracks. A file that Git ignores, such as a local
  `.env` file, is not scanned.
- With `-Scope staged`, the scan sees only what is staged. A secret in a
  commit that already exists is found by the history scan.
- The first run in a clone needs access to `github.com`. Behind a proxy that
  blocks it, the script ends with exit code `2`.
- Gitleaks does not report a commit range that Git cannot read. With such a
  value for `--log-opts`, it scans no commit and the scan passes. Check the
  line `commits scanned` in the output when you pass a range.
- A new Gitleaks version needs a new version of this pack, because the
  checksums are part of the script.

## What uninstall leaves

`luna uninstall security-secret-scanning-gitleaks` deletes the script and the
section in `.gitignore`. It deletes `.gitleaks.toml` only when Luna created it
and you did not change it. It leaves `.tools/`, which you can delete, and a
`.gitleaksignore` file that you added.

Uninstall stops with `Managed target '.gitleaks.toml' has changed` when you
edited the file that Luna created. Rename the file, run the uninstall again,
and give the file its name back when you want to keep it.
