# BEGIN Lunapack pre-commit fragments
for script in .husky/pre-commit.d/*.sh; do
  if [ -f "$script" ]; then
    sh "$script" || exit $?
  fi
done
# END Lunapack pre-commit fragments
