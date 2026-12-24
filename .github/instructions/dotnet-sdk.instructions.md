---
applyTo: 'global.json'
---

# .NET SDK Configuration

`global.json` pins the exact approved .NET SDK version; keep `rollForward` set
to `disable`. Update it only with a compatible toolchain change, refresh the
NuGet lock files in the same commit as described in
[Build and lock files](../../docs/internal/development/build-lock-files.md#update-the-sdk),
and validate the solution build and test suite afterward.
