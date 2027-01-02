# security-sast

Run CodeQL on GitHub pull requests to find insecure patterns in the source code.

```powershell
luna install security-sast@1.0.0
```

The pack installs `.github/workflows/security-sast.yml` and takes no parameters.
It works on public GitHub repositories and on private repositories with GitHub
Code Security enabled. GitHub's CodeQL default setup and this workflow are
alternatives: if you already use default setup, keep it or switch to advanced
setup before running the workflow.

## Required setup for language coverage

Replace the placeholder in the workflow matrix with one job per supported
language in your repository. The placeholder fails the job until it is removed.
For example, the following rows analyze C#, Java/Kotlin, and JavaScript/TypeScript:

```yaml
include:
  - language: csharp
    build-mode: autobuild
    runner: ubuntu-latest
  - language: java-kotlin
    build-mode: autobuild
    runner: ubuntu-latest
  - language: javascript-typescript
    build-mode: none
    runner: ubuntu-latest
```

Use the [CodeQL build options](https://docs.github.com/en/code-security/reference/code-scanning/codeql/build-options-for-compiled-languages)
to choose a supported runner and mode for each language. Use `autobuild` or
`manual` for Kotlin; `none` analyzes Java only. For manual builds, add the SDK
setup and a language-specific build between the initialization and analysis
steps. Build all projects you intend that job to cover. Recheck the matrix
when the repository adds a language.

## Required setup for merge blocking

A failure to build, analyze, or upload results fails the job. Findings are
shown in GitHub code scanning and do not by themselves make the workflow fail,
even if you require its Actions check.

1. In **Settings → Rules → Rulesets**, add **Require code scanning results** to
   an active branch ruleset covering the target branch. Select **CodeQL** and
   set the security and non-security alert thresholds.
2. Run the workflow on the default branch, then open a test pull request. In
   **Security → Code scanning → Tool status**, confirm a current successful
   analysis for each expected `/language:` category. Check the pull request
   workflow logs for build or extraction warnings, including skipped code.
3. Check that the pull request merge box evaluates the CodeQL rule separately
   from the Actions jobs. Review and record the reason for any alert dismissal
   in code scanning.

See [the code scanning ruleset documentation](https://docs.github.com/en/repositories/configuring-branches-and-merges-in-your-repository/managing-rulesets/available-rules-for-rulesets#require-code-scanning-results).

The workflow uses a pull-request trigger with read access to repository
contents and workflow runs, and permission to submit code scanning results.
It does not need publishing credentials. You can install it alongside
[`foundation-security`](foundation-security.md), which checks secrets and
dependencies separately.
