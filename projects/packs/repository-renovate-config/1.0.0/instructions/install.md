## Turn on Renovate

The install wrote `renovate.json`. The file configures Renovate and does not
run it. Renovate must be set up for the repository: as an app on your Git
platform, or as a scheduled pipeline that you run yourself.

- Major updates arrive one by one. Minor, patch, and digest updates arrive as
  one pull request for each package manager.
- A new release is proposed five days after it was published at the earliest.
  A release whose registry gives no publication date is held back. See
  `minimumReleaseAgeBehaviour` in the Renovate documentation when a registry
  that you trust gives none.
- Every commit and pull request title has the type `build`, no scope, and a
  capital letter, such as `build: Update dependency example to v1.2.4`. Such
  a title passes the commit rules of the pack `repository-commitlint`.
- Use Renovate or Dependabot in one repository, not both. Two update tools
  open two pull requests for the same update.
