## Draft the notes of a release

The install changed nothing on GitHub. The workflow `Release notes` starts
only by hand, once it is on the default branch:

```sh
gh workflow run release-notes.yml -f tag=v1.2.0
```

It creates a draft release. Review the text, correct it, and publish the
draft yourself. A new tag does not exist before you publish. When the tag
already exists without a release, GitHub uses the commit of that tag, not the
tip of the branch.

GitHub groups the pull requests by label. A pull request without a label of
`.github/release.yml` is listed under "Other changes". The labels
`breaking-change` and `deprecation` are not in the list of the pack
`github-labels`. Create them when you want these two groups.

Luna keeps a `.github/release.yml` that already existed. When the repository
has `.github/release.yaml`, keep only one of the two files.
