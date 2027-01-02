param($Context)

& node (Join-Path $Context.RepositoryRoot 'eng/hygiene/check-format.mjs')
exit $LASTEXITCODE
