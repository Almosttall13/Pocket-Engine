# Composition matrix: what a read of an earlier result sees

Generated from `CompositionMatrixTests` (`POCKET_UPDATE_DOCS=1` rewrites it; a test fails when it is stale). Rows are the places an effect can read the result of an earlier effect (its `id`); columns are the situations that change what the read sees. Every cell is **run** by the test suite, or refused by the loader (and the refusal is checked), or explained: there is no cell nobody has looked at.

In a cell, a number is what the read led to in the scenario the test plays (see the test for the effect list). The numbers are the point: they are what a read of a skipped or stale result *does*, so `0` under "producer skipped" means the reader found nothing and did nothing, and `20` against `10` under "referent Knocked Out" for `ran` means the Knocked Out Pokemon does not change that the producer ran.

| Reads | Through | Kind | direct | after a pause | after save/load at the pause | producer skipped | referent Knocked Out | reader inside a branch | producer inside a branch |
|---|---|---|---|---|---|---|---|---|---|
| target | `Target` | Targets | 15 | 15 | 15 | 0 | 0 | 15 | refused (U07) |
| destination | `Destination` | Targets | 1 | 1 | 1 | 0 | 0 | 1 | refused (U07) |
| source (MoveEnergy) | `Source` | Targets | 1 | 1 | 1 | 0 | 0 | refused (U01) | refused (U07) |
| condition `subject` | `Condition` | Targets | 17 | 17 | 17 | 0 | 0 | 17 | refused (U07) |
| query `selectedBy` | `Target` | Targets | 15 | 15 | 15 | 0 | 0 | 15 | refused (U07) |
| `amount` | `Amount` | Count | 1 | 1 | 1 | 0 | n/a | 1 | refused (U07) |
| `coins` | `Coins` | Count | 1 | 1 | 1 | 0 | n/a | 2 | refused (U07) |
| `pool` | `Pool` | Count | 1 | 1 | 1 | 0 | n/a | refused (U01) | refused (U07) |
| `per` | `Per` | Count | 2 | 3 | 3 | 0 | n/a | 2 | refused (U07) |
| condition `value` | `Condition` | Count | 10 | 10 | 10 | 0 | n/a | 10 | refused (U07) |
| `resultCount` | `Condition` | Count | 10 | 10 | 10 | 0 | n/a | 10 | refused (U07) |
| `triggered` | `Condition` | Verdict | 10 | 10 | 10 | 0 | n/a | 10 | refused (U07) |
| `ran` | `Condition` | (any) | 20 | 20 | 20 | 0 | 10 | 20 | refused (U07) |
| `selected` | `Condition` | Targets | 20 | 20 | 20 | 0 | 0 | 20 | refused (U07) |

**Reading the table.** Kinds: `Targets` (a selection: Pokemon), `Count` (a number), `Verdict` (a coin flip came up heads), `(any)` (`ran` only asks whether the effect ran).

**Not applicable, and why.**

* n/a: a number cannot go stale: the Pokemon that produced it is not part of what is read
* n/a: a verdict cannot go stale: it is about a coin flip, not a Pokemon

**Refused cells.** "Producer inside a branch": an `id` produced inside `onHeads` / `onTails` / `perHeads` is visible only inside that branch (unsupported-patterns U07), so reading it afterwards is refused at load. A reader inside a branch that CAN ask a player to choose is refused for a different reason (U01): a MoveEnergy whose `source` is a reference and a divided AttachEnergy can ask, so they are refused there even though in this scenario they would not have needed to. Read their result before the flip and link it with `id`/`ref` instead.

**Not a row.** A reference in a passive's `appliesWhen` is not a read: no results exist there, and a reference is refused at load (U11). Anything else in `EffectData` that can hold a reference must be a row, and the test fails until it is.
