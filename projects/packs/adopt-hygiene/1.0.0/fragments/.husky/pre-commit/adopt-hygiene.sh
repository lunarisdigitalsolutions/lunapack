# BEGIN Lunapack adopt-hygiene
# Verify reachability with: node eng/hygiene/check-format.mjs --verify-hook
node eng/hygiene/check-format.mjs --hook || exit $?
# END Lunapack adopt-hygiene
