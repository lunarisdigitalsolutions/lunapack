## Publish the security contact

Read `SECURITY.md` and check that every sentence is true for your project: the
versions that get fixes, the contact, and the time in which you answer. Make
sure that someone reads the contact address. Luna does not check the form of
the values that you passed.

When `SECURITY.md` existed before, it now has your text and the new section.
Remove what the file says twice. When it has two titles, uninstall the pack
and install it again with `-p securityPolicyTitle=false`.

When `github-community-health@1.0.0` is installed too, `SECURITY.md` has two
policies. To get one, uninstall this pack and install it again with
`--remap-file SECURITY.md=@ignore --save-remap`. It then leaves the policy of
`github-community-health` as it is.

When you installed `security.txt`: serve it at
`/.well-known/security.txt` of your site over HTTPS, and renew the `Expires`
field before its date. A file that has expired counts as missing.
