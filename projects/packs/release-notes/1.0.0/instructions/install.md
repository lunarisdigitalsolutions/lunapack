## Draft the notes of a release

The install changed nothing on GitHub. The workflow `Release notes` starts
only by hand, once it is on the default branch and on the branch that you
release. Pass that branch with `--ref`, or the CLI uses the default branch:

```sh
gh workflow run release-notes.yml --ref main -f tag=v1.2.0
```

It creates a draft release. Review the text, correct it, and publish the
draft yourself. A new tag does not exist before you publish. A tag that
already exists must point at the tip of the branch, or the workflow stops.

GitHub groups the pull requests by label. A pull request without a label of
`.github/release.yml` is listed under "Other changes". The labels
`breaking-change` and `deprecation` are not in the list of the pack
`github-labels`. Create them when you want these two groups.

Luna keeps a `.github/release.yml` that already existed. When the repository
has `.github/release.yaml`, keep only one of the two files.
