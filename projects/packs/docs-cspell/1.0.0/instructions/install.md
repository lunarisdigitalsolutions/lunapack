## Start checking the spelling

Run the install command of the repository's Node package manager, such as
`npm install`. It installs cspell. Then check every Markdown file:

```sh
pwsh ./lint.ps1
```

cspell names each word that it does not know. Correct a word that is wrong.
Add a word that is right, such as a product name, on its own line to
`cspell-dictionary.txt`.
