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

## What the workflow checks

Run the workflow once on the default branch to establish a comparison for
pull request findings.

CodeQL detects supported languages, uses its default security queries, and
tries to build when needed. For a repository with more than one compiled
language, use a language matrix. If automatic builds cannot build the project,
configure the workflow with the SDK and build steps your project requires.
See [advanced setup for code scanning](https://docs.github.com/en/code-security/code-scanning/creating-an-advanced-setup-for-code-scanning).

A failure to build, analyze, or upload results fails the job. Findings are
shown in GitHub code scanning and do not by themselves make the workflow fail.
To block merging at a chosen severity, configure a GitHub code scanning
merge rule. Review false positives in code scanning and record the reason
when dismissing one. The pack does not install a list of suppressed queries.

The workflow uses a pull-request trigger with read access to repository
contents and workflow runs, and permission to submit code scanning results.
It does not need publishing credentials. You can install it alongside
[`foundation-security`](foundation-security.md), which checks secrets and
dependencies separately.
