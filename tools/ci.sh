#!/usr/bin/env bash
# The CI gate. Builds, runs every test, and runs the randomized invariant sweep.
# Any failing test, and ANY invariant violation in the sweep, makes this exit non-zero.
#   POCKET_SMOKE_GAMES  games in the invariant sweep   (default here: 1000)
#   POCKET_SMOKE_SEED   first seed of the sweep minus 1 (default 0; a nightly job passes a fresh value)
set -euo pipefail
cd "$(dirname "$0")/.."
export POCKET_SMOKE_GAMES="${POCKET_SMOKE_GAMES:-1000}"
export POCKET_SMOKE_SEED="${POCKET_SMOKE_SEED:-0}"
node --test tools/localization/localize-cards.test.mjs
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
echo "CI: ok ($POCKET_SMOKE_GAMES sweep games from seed $POCKET_SMOKE_SEED)"
