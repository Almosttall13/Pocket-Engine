# Motion plan (Milestone 7 A1)

How the table gets from the board it shows to the one just published: which cards move, from where to where, and in what order. [Milestone 7](../roadmap/milestone-7-card-animation.md) draws it from A2 on: see [On the table](#on-the-table).

## Where it comes from

1. The engine emits its events, filtered for the player who is looking.
2. `TableEvents` (App) turns them into what the table can show, in the engine's order. They are published as `EventCuePresentation.Table`, with `TableFrom`, the event the publication starts at, and `Resolving`, a Trainer whose effect still waits for an answer.
3. `MotionPlanner.Plan(before, after, styles)` (`PocketEngine.Client.Core/Motion/`) replays them on the old board, one step for each thing to see. The new board supplies what an event leaves out, such as which Bench slot a card went to or which Energy paid for a retreat.

A `MotionPlan` has ordered steps. Each has a kind, a start, a time, a look, what travels (`Moves`), the Pokémon that change where they are (`Cards`) and the whole table once it is over (`After`). Places are names, such as "slot 2 of player B's Bench"; `TableGeometry` has the coordinates. It holds no UI types.

## What it promises

- **The published board is the end.** `End` is always that board.
- **It jumps when it can't follow.** The plan has no steps and says why: no earlier board, another match or view, a publication the table did not show, a board that is not live, or an event it doesn't know. Resizing and going to the background are the table's part, in A2.
- **It knows only what the player knows.** It is made from the player's own two boards and events. A card they may not see is a card back without an id.
- **It fits the time.** Steps overlap by a tenth, unless a step has an `overlap` of its own: the first draw starts while the turn banner is still there. A chain longer than `longest` in `motion.json` (3 seconds) plays faster, in the same order. A plan with an attack, a hit, a heal, a new Special Condition, a Knock Out or points has its own limit, `longestAttack` (11 seconds), because a whole attack plays in full. One with a Knock Out takes about 7 seconds, and one with two about 10.

Times and looks are in `clients/PocketEngine.Client.Avalonia/Assets/Layout/motion.json`. Each kind of step has one entry, and wrong or missing entries are refused. `effects` in the same file has the colors and amounts of what is not a card. `MotionStyles.AtPace` makes all of it faster or slower with one value, for Animation speed in Settings; `MotionStyles.Reduced` gives the times for reduced motion. A step's `fastest` is the quickest Animation speed at which the player's own cards are shown: a card you draw takes as long at Fast as at Normal, because two large cards within a second would flash too often. For the same reason it turns over while it is still small, and slowly. The rest of the chain does not play faster to make up for it.

## On the table

`CardMotion` (Avalonia) plays a plan. The table keeps showing the old board while cards move over it, and the published board is drawn when they come to rest. That gives most of the rules for free:

- **Finishing early is drawing the published board.** A tap, a key, a resize, the background, a concede or a fault stops the motion and draws it. Nothing has to be put right first. After a tap or a key, one frame puts every card where it ends, and the board is drawn under them right after it, because a phone needs several frames to draw a board.
- **No input is taken early.** The published board counts as seen only once it is drawn, and the session takes no move before that. A tap that ends the motion does nothing else. The menu button ends it and opens the menu.
- **A chain may be longer than the display watchdog.** The table tells the session how long its motion takes (`ClientSession.Underway`). The 3-second watchdog and the opponent's next step allow that much more.
- **The opponent waits.** `MatchController` plays its next step after the player has seen the last one. Printed cards that are not needed yet are drawn once the cards rest (`PrintedCards.Hold`): drawing them during a move made it pause on the phone.

`MotionScript` turns each step's look into movers on a layer over the table, and hides the originals they stand for. A mover (`MotionMover`) is one control moved by the compositor. Only the turn of a card is set from the UI thread. A card and its shadow are each drawn once as a picture and then moved. That happens before the first card leaves (`MotionMover.Rehearse`), because the compositor makes no picture of what it is not showing, and one made on the way holds up the motion.

In a chain, each card has to look as it did at that moment. Its picture is drawn from the plan's `After` boards and changes on the way (`MotionScript.Attack.cs`). The damage, healing and coins on a card are the same markers as on a board at rest. `FeedbackQueue.Played` tells the queue that they were shown: the published board goes on with coins for the time they have left, and does not repeat a hit, a heal or a Knock Out. The score bar changes when the point banner leaves, a deck's number as each card leaves it, and the results view opens after the chain.

**What still jumps:** a match that was conceded, or a board published while a sheet is open or the table is being peeked at. So does a move whose pictures are not there after 0.8 seconds, or whose first frame is not drawn within 0.4 seconds: a card never travels unfinished, and a motion is only timed from a frame that showed it.

`ClientHost.MotionPace` makes it all faster or slower, on top of the player's own Animation speed. The checks set it to 0, which draws every board at once.

### Match moments

`MotionScript.Moments.cs` and `MotionScript.Conditions.cs` draw what Milestone 9 E2 added. All of it is in the plan like any other step, so a tap, a resize or the background ends it the same way.

| Moment | How it is drawn |
| --- | --- |
| Coins | Each coin is a mover of its own, which flips end over end. It shows a blank side until it lands, exactly where the marker on the card has it, and then its result. The marker with the count takes over when the last one is down. `each` and `most` in `motion.json` space many coins closer |
| Ability | `AbilityUsed` reaches the table as `TableEventKind.Ability`, with the row of the Ability on the card. The Pokémon stays in place and glows, light spreads from it twice, and a light plaque with the red Ability tag and the name comes out of the card to the middle of the table, between the Active Spots, and goes back in. An attack is the other way round: the card jumps, and a dark banner crosses the table. A Stadium's effect has no plaque |
| Turn | A banner across the table, blue for the player and red for the opponent (`opponentTurn` in the theme). After a point it comes in behind the points banner, which waits for it: the bright table seen between the two for less than a tenth of a second would be a flash |
| Hit | The damage on a star like an explosion (`HitBurst`), and the card shakes |
| Heal | The number in a soft light (`HealBurst`), while sparkles and stars fly off the card |
| HP | It stays as it was until the number of the hit or the heal is gone, which takes the share `told` of the step. Then it is counted in `count` steps on the card's new picture (`CardFace.ShowHp`) |
| Special Condition | The card is tinted and glows in the condition's color for a moment, its marker comes in on the new picture, and its parts come off the card (see below). One that ends is a step of its own, `cure`: the marker fades on the old picture first |

- **The start of the match has no turn banner.** "Boards revealed" and "Your first turn" are there instead, and two banners would lie over each other. The planner gives those turns no time.
- **A coin's result can be read.** When the same card has more to say next, such as at the Checkup, the coins step is up to `rest` longer.
- **The parts of a condition** are small pictures that the compositor moves, at the same places every time. `conditions` in `motion.json` has the color, the strength of the tint, the parts and their number:
  - Asleep, blue: Zs float up from the card.
  - Paralyzed, yellow: a few thin arcs of electricity crackle on the card and its edges.
  - Poisoned, purple: bubbles rise through the card and pop above it.
  - Confused, green: spirals drift off to all sides, each spinning a little.
  - Burned, red: flames climb the card and throw sparks.
- **Reduced motion:** a new condition only tints the card. Coins and markers fade in with their result, the glow and the banners fade in and out in place, and HP changes at once after the number of a hit or a heal is gone.

### Energy effects

`MotionScript.Energy.cs` draws what Milestone 9 E1 added. The effects belong to steps that were there before, so the plan is the same; only Evolve got longer, by 0.34 seconds.

| Step | Effect |
| --- | --- |
| Evolve | Streaks rush at the card while it hovers and it whites out. It gets its colors back as it drops, and streaks shoot up around it as it lands |
| Trainer, Stadium, Tool | The card grows a little and fades into a burst: yellow, green or purple. A Stadium is then in its place, and a Tool on its Pokémon |
| Attack | Streaks shoot from the sides of the card as it lands, before the target shakes |
| Knock Out | A beam goes from the spot to the discard pile while the stamp fades |

- **Colors, numbers and times are data:** `effects.energy` in `motion.json`. No effect knows a card, and the check looks at the color of every released attack. An attack takes the color of the first typed Energy in its cost, or of the Pokémon when there is none.
- **A streak is a picture that the compositor moves** (`EnergyStreak`), as the [phone trial](../../../clients/README.md#motion-trial) decided. All streaks of a color share their pictures.
- **Everything is drawn once before the move starts**, too faint to be seen: each streak turned and stretched, and a card that turns in perspective. The trial paused on the first play of some moves, and this is meant to prevent that. In the game no move paused for more than 60 ms on the Moto G, the first time included ([measurements](../../../clients/README.md#motion-trial)).
- **The opponent's Tools and Stadiums** are found through `EventCuePresentation.Played`, because the card is on no board that the player has seen.
- **Reduced motion** has none of the effects.
- **Flashes:** `--motion-only --flashes` plays every prepared move from start to end at Fast, for both players, and a Trainer that draws two cards at Normal as well. It measures the brightness of each of 240 places frame by frame, as a 60 Hz screen shows it. More than three flashes in a second over a twentieth of the table (12 places) fail the build. The move is played slowed down, and slower still on a computer that misses frames, because a flash between two frames is not counted. An earlier version did miss them.

### The deal

A match that was just dealt has no board before it. `MotionPlanner.BeforeDeal` makes one: the same table with every card in its deck. The table draws that first, and the deal is then a plan like any other, with the same rules for ending it early. A match is dealt once: not again after a language change, the background, or when Android makes the activity again, even while the cards are still on their way (`ClientSession.HasDealt`).

The deal waits up to 1.5 seconds for its cards' pictures, instead of 0.8, because nothing has been decoded yet when a match starts. The full decks are on screen meanwhile.

### What the player does before the engine hears of it

Placing a Pokémon in setup, taking it back, opening the hand and letting a card go where it can't go change no publication, so they have no plan. `TableGlides` (Avalonia) moves them the other way round from `CardMotion`:

- **The table is drawn at once, and takes input at once.** What has another place on it is then moved by the compositor from where it was seen to where it is. Nothing is copied, hidden or waited for.
- **It reads two layouts.** `TableRenderer.Measure` gives it every new `TableGeometry`. On the same board at the same size, whatever has another place glides there: the placed card, the hand closing the gap, and the whole board when the open hand takes room from it.
- **What glides is a picture of itself.** It is drawn once and moved, because the phone takes more than a frame to draw the hand again. At rest it is itself again.
- **What is let go comes from the finger.** `TableGlides.LetGo` says where a card was let go, and the next layout takes it from there to its spot, or back.
- **A second tap turns it round where it is.** A gliding card is tapped where it is seen.
- **It ends by leaving everything where it is.** Another window size, the background, a publication or a motion does that.

Its times are `glides` in `motion.json`. With reduced motion a placed card fades in, and the rest is in its place at once.

### Menus, decks and the result

Milestone 9 E4 added this motion. It is not in the plan, because it shows no board. Every surface is laid out in its place at once and takes input from its first frame. The compositor only shows it on its way.

- **One layer.** `SheetLayer` holds whatever lies over the table, and dims the table behind it. A sheet that is closed gives the input back at once and is only seen to go. A tap where a sheet is about to be does not count as a tap beside it.
- **Where things come from:** the menu and the Battle Log from the left, Settings, match status and the match history from the right, New match from the bottom. Screens fade in and rise a little.
- **A card that is read** grows from its place, on the table or in a card list, and goes back to where that place is by then. While its large picture is still being made, the small one stands in for it.
- **The deck's row:** `DeckStrip` lets an added card pop in and a removed one shrink away, and the others close up. The deck itself has changed before any of it is seen.
- **The result:** `ResultSheet` counts its numbers up once for each match, line after line. Any tap or key ends the count and still does what it does. A win has a gold burst behind the text. A loss or a draw fades in.
- **What a phone has to draw:** while something lies over the table, the table is one picture (`SheetLayer.Hold`), and so is each sheet or card that moves. Everything is drawn once, unseen, before it starts. A control's `CacheMode` reaches the compositor only with another change in that control, so `SurfaceRides.Picture` and `Redraw` make one. Without it everything looks the same and is drawn part by part for every frame.
- **What ends it:** a resize, the background or a new publication puts everything where it belongs, as for a match. With reduced motion everything only fades, and there is no burst and no count.
- **Looks and times** are `menus` and `result` in `motion.json`. A menu time above 0.2 seconds is refused.

### Reduced motion

Settings has **Motion** (Full or Reduced) and **Animation speed** (Fast 0.7, Normal 1, Slow 1.5). Both are kept in `settings.json` and change the next motion.

- **The first value follows the device.** Until the player chooses, `ClientHost.DeviceReducesMotion` decides: "Remove animations" on Android and "Animation effects" on Windows. Linux desktops each keep their own setting, which the app does not read, so motion starts as Full there.
- **The plan is the same, in the same order.** `MotionScript.Fade` draws it: a card fades out where it was and in where it goes. Nothing travels, turns or grows.
- **It is short.** The times are `reduced` in `motion.json`: 0.24 seconds for a step, and 0.9 for a card that is shown in the middle, an attack's name, coins, an Ability, whose turn it is, a Knock Out and points. A shuffle takes none.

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
