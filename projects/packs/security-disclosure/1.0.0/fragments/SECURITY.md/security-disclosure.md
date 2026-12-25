<!-- BEGIN Lunapack vulnerability reporting -->
{{ if securityPolicyTitle }}
# Security policy
{{ end }}
## Supported versions

Security fixes are made for the latest released version.

## Report a vulnerability

Do not report a vulnerability in a public issue, discussion, or pull request.
Report it privately to <{{ securityContact | string.replace "\r" "" | string.replace "\n" " " | string.strip | string.remove_first "mailto:" }}>.

Include what helps to reproduce the problem:

- the affected version or commit,
- the steps to reproduce it, or a proof of concept,
- the effect that an attacker could have.

Do not include personal data or real credentials in the report.

## What to expect

- We confirm within five working days that we received the report.
- We tell you whether we could reproduce the problem and what we plan to do.
- We tell you when a fix is released.

Give us reasonable time to release a fix before you publish details.

<!-- END Lunapack vulnerability reporting -->
