## Turn on the secret scan for commits

Run the install command of the repository's Node package manager, such as
`npm install`. It installs Husky, which registers the Git hooks. Every
developer runs it once after cloning.

From then on, each commit scans what is staged with Gitleaks. The first commit
downloads Gitleaks 8.30.1 into `.tools/` and needs the network for that. The
hook needs PowerShell 7 or later (`pwsh`). A commit stops when the scan finds
a secret, and also when the scan cannot run.
