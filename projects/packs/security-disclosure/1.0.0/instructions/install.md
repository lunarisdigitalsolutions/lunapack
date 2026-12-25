## Publish the security contact

Read `SECURITY.md` and check that every sentence is true for your project: the
versions that get fixes, the contact, and the time in which you answer. Make
sure that someone reads the contact address.

When you installed `security.txt`: serve it at
`/.well-known/security.txt` of your site over HTTPS, and renew the `Expires`
field before its date. A file that has expired counts as missing.
