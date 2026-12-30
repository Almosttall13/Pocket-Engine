#!/usr/bin/env bash
# The CI gate. Builds, runs every test, and runs the randomized invariant sweep.
# Any failing test, and ANY invariant violation in the sweep, makes this exit non-zero.
#   POCKET_CI_TIER      full (default): everything below, the gate a merge to main must pass
#                       fast: the same steps with a 120-game sweep (pull requests: .github/workflows/ci.yml)
#                       docs: build and every test except the randomized sweeps (documentation-only changes)
#   POCKET_SMOKE_GAMES  games in the invariant sweep   (default: 1000 for full, 120 for fast)
#   POCKET_SMOKE_SEED   first seed of the sweep minus 1 (default 0; a nightly job passes a fresh value)
set -euo pipefail
cd "$(dirname "$0")/.."
tier="${POCKET_CI_TIER:-full}"
case "$tier" in
  full) default_games=1000 ;;
  fast) default_games=120 ;;
  docs) default_games=0 ;;
  *) echo "CI: unknown POCKET_CI_TIER '$tier' (full, fast or docs)"; exit 2 ;;
esac
export POCKET_SMOKE_GAMES="${POCKET_SMOKE_GAMES:-$default_games}"
export POCKET_SMOKE_SEED="${POCKET_SMOKE_SEED:-0}"
# Every question the gameplay coverage check saw, for a person to read (docs/client/architecture/gameplay-gaps.md); uploaded with the test output.
export POCKET_COVERAGE_REPORT="$PWD/test-output-gameplay-coverage.txt"
if [ "$tier" = docs ]; then
  # Tests read README.md and docs/ (generated tables, save format, architecture), so a docs change still runs them; only the sweeps are skipped.
  dotnet build PocketEngine.sln -c Release --nologo
  dotnet run --no-build -c Release --project src/PocketEngine.Tests -- --skip '[invariant-smoke]' --skip '[non-interference]' --skip '[determinizer]' | tee test-output.txt
  grep -q '^# fail 0$' test-output.txt || { echo "CI: tests failed"; exit 1; }
  echo "CI: ok (docs tier: build and tests, no randomized sweeps)"
  exit 0
fi
node --test tools/localization/localize-cards.test.mjs tools/card-art/art.test.mjs
dotnet build PocketEngine.sln -c Release --nologo   # warnings are errors: Directory.Build.props
dotnet run --no-build -c Release --project src/PocketEngine.Tests | tee test-output.txt
dotnet run --no-build -c Release --project tools/Mutate -- --self-test   # the mutation tool's scanner still tells code from comments and strings
grep -q '^# fail 0$' test-output.txt || { echo "CI: tests failed"; exit 1; }
grep -q 'invariant-smoke\] CI gate: randomized' test-output.txt || { echo "CI: the invariant sweep did not run"; exit 1; }
# The same randomized sweeps (invariants, hidden information, the search player's samples) once more with the Energy Preview on: World.LoadSweepRuleset reads this variable.
POCKET_SWEEP_ENERGY_PREVIEW=1 dotnet run --no-build -c Release --project src/PocketEngine.Tests -- --filter '[invariant-smoke]' --filter '[non-interference]' --filter '[determinizer]' | tee test-output-preview.txt
grep -q '^# fail 0$' test-output-preview.txt || { echo "CI: the sweeps failed with the Energy Preview on"; exit 1; }
grep -q 'invariant-smoke\] CI gate: randomized' test-output-preview.txt || { echo "CI: the invariant sweep did not run with the Energy Preview on"; exit 1; }
# Generated data must be current: regenerate data/cards-desugared into a scratch dir and diff it against what is committed.
desugared="$(mktemp -d)"; trap 'rm -rf "$desugared"' EXIT
dotnet run -c Release --project tools/DesugarCards -- data/cards "$desugared" >/dev/null
diff -r "$desugared" data/cards-desugared >/dev/null || {
  echo "CI: data/cards-desugared is stale. Regenerate it:  dotnet run --project tools/DesugarCards -- data/cards data/cards-desugared"
  diff -rq "$desugared" data/cards-desugared || true; exit 1; }
echo "CI: ok ($tier tier, $POCKET_SMOKE_GAMES sweep games from seed $POCKET_SMOKE_SEED)"
