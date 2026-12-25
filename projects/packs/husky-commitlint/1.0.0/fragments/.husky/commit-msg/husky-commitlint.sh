# BEGIN Lunapack commit-msg fragments
for script in .husky/commit-msg.d/*.sh; do
  if [ -f "$script" ]; then
    sh "$script" "$@" || exit $?
  fi
done
# END Lunapack commit-msg fragments
