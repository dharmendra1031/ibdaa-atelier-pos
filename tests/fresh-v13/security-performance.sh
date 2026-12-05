# Only after original smoke, concurrency and financial safety checks.
[[ -n "$container" && "$container" == ibdaa-fresh-ci-* ]]
{ cat concurrent-prefix.sql; cat "$GITHUB_WORKSPACE/tests/fresh-v13/runtime-permissions.sql"; } > runtime-permissions-ci.sql
run_file runtime-permissions-ci.sql
{ cat concurrent-prefix.sql; cat "$GITHUB_WORKSPACE/tests/fresh-v13/performance.sql"; } > performance-ci.sql
run_file performance-ci.sql

{ cat concurrent-prefix.sql; cat "$GITHUB_WORKSPACE/tests/fresh-v13/index-ab.sql"; } > index-ab-ci.sql
run_file index-ab-ci.sql

source "$GITHUB_WORKSPACE/tests/fresh-v13/ef-read.sh"
