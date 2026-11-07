# Mutation testing

A passing test suite says the tests agree with the code. It does not say the tests would *notice* if the code were wrong. Mutation testing asks that directly: make one small deliberate fault in a
source file (flip a `==`, force an `if` one way, move a number by one), run the tests, and see whether any fails. A fault no test notices is a **survivor**, and each survivor is either a missing
test or a change that makes no difference to what the program does.

`tools/Mutate` does this with no packages (it uses nothing but the .NET SDK, so it works anywhere the repo builds, including offline).

## Running it

```
dotnet run -c Release --project tools/Mutate -- src/PocketEngine/Engine/TurnManager.cs --max 20 --report mutation-report.md
```

| Option | What it does |
|---|---|
| `FILE...` | One or more source files, relative to the repo root. |
| `--max N` `--seed N` | Run a random sample of N mutants (a file has hundreds; each costs a build and a test run). |
| `--lines A-B` | Only mutants on those lines: the way to work on one method. |
| `--list` | Show what would run and stop (free). |
| `--timeout SEC` | Per-mutant limit for the tests (default 300). A run that hangs counts as noticed: an endless loop is a fault the tests found. |
| `--report PATH` | Also write the report as markdown. |
| `--keep` | Keep the temporary working copy. |
| `-- ...` | Everything after a lone `--` goes to the test runner (`--filter`, `--skip`). With none, the slow whole-game tests are skipped (`c1-search`, `mcts`, `arena`, `refusal: thousands`). |
| `--self-test` | Check the scanner itself (CI runs this). |

The real repository is never touched: the tool copies it to a temporary folder and makes every change there. It first builds and runs the unmutated copy, and refuses to go on if that fails.

## What it changes

Comparisons (`==` and `!=`, `<` and `<=`, `>` and `>=`), `&&` and `||`, `+` and `-` between spaces, `true` and `false`, a `!` removed, a whole `if` or `while` condition forced to `false` (and an
`if` forced to `true`), and a number plus one. Comments, strings and character literals are never changed. A change that does not compile is discarded and not counted.

## Reading a report

- **Killed**: a test failed, or the run hung. Good. The report names the first test that failed.
- **Survived**: nothing failed. Read the line it names and decide:
  - *The behaviour matters and no test covers it.* Write the test (this is the usual result), then run the mutant again.
  - *The change makes no difference* (an equivalent mutant): the code is defensive or redundant. Either leave it, or take it as a hint that the code can go. The tool cannot tell the two apart.
- The **score** is killed over killed plus survived. Do not chase 100%: equivalent mutants are always there. Use the list of survivors, not the number.

## Cost, and when to run it

A build is about 10 to 20 seconds and a surviving mutant then costs a full run of the fast tests (about a minute). A killed mutant stops at its first failing test, so it is usually quicker. That
makes a whole file an overnight job, and a method a coffee-break job. So: not part of `ci.sh`; run it on the file you just changed, or on a schedule, with `--max` and a `--seed` that you move on.
Narrow the tests with `-- --filter core-rules` when you know which area owns the file.

## What it found the first time

Run on the Checkup code (`TurnManager.ResolveBetweenTurns`), 8 sampled mutants: 6 were killed and 2 survived. Both survivors were the `if (State.Status == GameStatus.Finished) return;` guards after the
Poison and Burn damage. Nothing finishes a game in the middle of a Checkup (the game end is settled once the Checkup is over, so that two players left with nothing at the same time is a draw), so
the guards never fire: equivalent mutants. The result still earned its keep: it showed that the draw rule had no test, and `StatusAndDriverCoverageTests` now has one for Poison and for Burn.
