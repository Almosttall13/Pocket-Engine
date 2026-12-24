# Motion plan (Milestone 7 A1)

How the table gets from the board it shows to the one just published: which cards move, from where to where, and in what order. [Milestone 7](../roadmap/milestone-7-card-animation.md) draws it from A2 on. Nothing in the client plays it yet.

## Where it comes from

1. The engine emits its events, filtered for the player who is looking.
2. `TableEvents` (App) turns them into what the table can show, in the engine's order. They are published as `EventCuePresentation.Table`, with `TableFrom`, the event the publication starts at, and `Resolving`, a Trainer whose effect still waits for an answer.
3. `MotionPlanner.Plan(before, after, styles)` (`PocketEngine.Client.Core/Motion/`) replays them on the old board, one step for each thing to see. The new board supplies what an event leaves out, such as which Bench slot a card went to or which Energy paid for a retreat.

A `MotionPlan` has ordered steps. Each has a kind, a start, a time, a look, what travels (`Moves`), the Pokémon that change where they are (`Cards`) and the whole table once it is over (`After`). Places are names, such as "slot 2 of player B's Bench"; `TableGeometry` has the coordinates. It holds no UI types.

## What it promises

- **The published board is the end.** `End` is always that board.
- **It jumps when it can't follow.** The plan has no steps and says why: no earlier board, another match or view, a publication the table did not show, a board that is not live, or an event it doesn't know. Resizing and going to the background are the table's part, in A2.
- **It knows only what the player knows.** It is made from the player's own two boards and events. A card they may not see is a card back without an id.
- **It fits the time.** Steps overlap by a tenth. A chain longer than `longest` in `motion.json` plays faster, in the same order. That is 2.5 seconds for now, under the 3-second display watchdog. The owner has since chosen that a whole attack plays in full, about 6 seconds, so A3 raises it together with the watchdog.

Times and looks are in `clients/PocketEngine.Client.Avalonia/Assets/Layout/motion.json`. Each kind of step has one entry, and wrong or missing entries are refused. `MotionStyles.AtPace` makes all of it faster or slower with one value, for the speed setting planned in A4.

## The check

The "Motion coverage" test watches the same matches and prepared tables as the [gameplay coverage check](gameplay-gaps.md), once as each player, from the deal to the last board. It compares every plan with both boards and the engine's own state, without using the planner's code. It fails when:

| Rule | What it means |
| --- | --- |
| jumps | A table that saw every publication can't follow |
| change not told | The boards differ and no event says why |
| an event without a step | Something happened that the plan leaves out, such as the hit before a Knock Out |
| card changes place without a move, a count changes without a move, a card changes without its step | A step leaves the table different in a way it does not show |
| other end | The last step is not the published board |
| hidden card, wrong card | A plan names a card the player was never shown, or calls it another card |
| out of order, too long | Steps are not in the engine's order, or take more than the longest time |

A new card or event type that breaks a rule fails the build.

**What has no motion on purpose:** the number of a Pokémon's maximum HP when something elsewhere on the table changes it (`MotionPlanner.Quiet`), and the event types in `TableEvents.Still`, each with its reason there. A test fails on an event type that is neither read nor listed.

## Added to the engine's events

- `ActiveSwitched` says which Pokémon an effect switched in and which went to the Bench. A retreat still has `RetreatDeclared`. The Battle Log has a line for it.
- `TrainerPlayed` has the `instanceId` of the copy that was played.

No rule changed. Saved matches and recordings hold actions, states and hashes of states, not events, so old files load and replay as before and need no new version.

## Run it

```bash
dotnet run -c Release --project src/PocketEngine.Tests -- --filter Motion
```

It takes about a minute on four cores.
