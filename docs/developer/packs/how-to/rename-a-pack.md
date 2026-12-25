# Rename a pack

Give a pack a new ID without breaking projects that use the earlier one. The new
pack declares the earlier ID in `replaces`, and Luna redirects consumers and
updates their project files.

## Before you start

- Consumers need a Luna CLI version that supports `replaces`. Earlier versions
  ignore the field. They cannot find the earlier ID in a local or Git catalog
  after its folder is deleted. OCI consumers can keep using the earlier release.
- Both IDs must belong to the same configured source.
- Do not change the version. `replaces` in `new@1.0.0` redirects only
  `old@1.0.0`.

## Rename the pack

1. Rename the pack folder. You do not need to keep the earlier one.
2. In `pack.yml`, change `id`, keep `version`, and add `replaces`:

   ```yml
   id: repository-gitignore
   version: 1.0.0
   replaces:
     - gitignore-baseline
   ```

3. Repeat this for every version you keep in the catalog. Versions of the
   earlier ID without a matching new version are not redirected.
4. Leave managed-file targets and the markers of `merge:section` content
   unchanged. Consumers may get a duplicate section when a marker changes.
5. Update composite packs that you maintain to reference the new ID in their
   next version. Existing versions keep working through the redirect.

## Validate the rename

From a project that uses the catalog as a source, run:

```powershell
luna validate gitignore-baseline
```

Luna reports the redirect and validates the new pack. Validation fails when:

- the source still contains the same version of the earlier ID
- several packs replace the same release, or the renames form a cycle
- the source's Git history shows other versions of the earlier ID, but not this
  one

It warns about versions that are not renamed yet. It also warns when it cannot
verify the earlier version, for example in a shallow clone, or when the
`pack.yml` files of the earlier ID have more than 200 revisions in the Git
history or one of them is larger than `resource-limits.pack-manifest-bytes`.

## Publish the rename to an OCI registry

```powershell
luna publish ./repository-gitignore --target registry
```

Luna publishes the new pack, then adds a redirect to the repository of the
earlier ID. The credentials need push access to both repositories. The earlier
release stays unchanged, so existing lock files remain valid.

If a redirect fails, run the same command again with unchanged content. Luna
accepts the published release and adds the missing redirects.

If the registry never contained the earlier ID, Luna publishes the new pack and
reports that it added no redirect. Consumers of that registry cannot have
installed the earlier ID from it, so they need none. If the registry contains
the earlier ID but not this version, the command fails.

## Release new versions

Release the next version under the new ID as usual. Do not repeat `replaces`,
because the version you renamed already records it.

If you rename the pack again, list both earlier IDs in the newest pack:

```yml
id: repository-ignore-rules
version: 1.0.0
replaces:
  - repository-gitignore
  - gitignore-baseline
```

See [Update packs](../../update-packs.md#update-renamed-packs) for what
consumers see.
