# Milestone 8: deck builder and match setup

**Status:** Done on 2026-12-27. Direction chosen by the owner on 2026-12-26: the deck builder, with QR codes, match setup on the board and Retreat on the board.
**Follows:** [Milestone 7: card animation](milestone-7-card-animation.md), closed 2026-12-26.
**Next:** [Milestone 9: energy effects and motion everywhere](milestone-9-energy-effects-and-motion.md).

## Goal

Let the player build decks from every released card, share them as QR codes, and set up a match and retreat directly on the board. The two open issues are closed on the way.

## Starting point

| Today | Where | What it means |
| --- | --- | --- |
| New match lists 37 built-in decks, once for the player and once for the AI | `NewMatchSheet.cs` | More decks make a long sheet longer, so choosing a deck needs its own screen |
| The engine checks a deck and reports every problem at once, in English | `SetupValidator.ValidateDeck` | The builder uses these checks and gives each code its own wording in both languages |
| Decks are read once, when the content loads | `PreparedMatchCatalog.Decks` | A saved deck has to appear without a restart |
| Cards are only drawn for the match on screen | `PrintedCard.cs` | Scrolling through 1,050 cards is new work for the phone |
| 677 of the 1,050 released cards have no picture in the repository | `data/images` | They show the placeholder until art is added |
| Setup uses a tray over the table with its own slots and a Ready button | `ChoicePresenter.OpeningTray` | `OpeningDraft`, which holds the placement rules, stays. The surface is replaced |
| Retreat opens a list of Bench names, then a list of payments | `OfferActions.cs` | The engine's offers stay. Only the way to choose one changes |
| Deck codes are read by a Node tool, from pictures | `tools/deck-codes` | The reader is ported to C#. `card-map.json` already covers every released card |
| Sleep and Burn recovery coins are flipped without an event | `TurnManager.cs` | The engine has to report them before the table can show them |

## Match setup on the board

1. The hand is dealt as now. The Basic Pokémon that can be placed glow, and so do the empty Active Spot and Bench spots.
2. A Basic is dragged to a spot or tapped: the first tap fills the Active Spot, later ones the Bench.
3. A placed card can be dragged to another spot or back to the hand, or tapped to return it.
4. End Turn reads "Start" ("Comenzar"). It is disabled until there is an Active Pokémon.
5. Start submits the placement, and the opponent's cards turn over as now.

The tray goes away. The opponent's cards stay face down until Start, the menu stays in reach, and the Bench fills from the first spot without gaps. The hand keeps its closed size, so it does not cover the Bench.

## Retreat on the board

1. The Active card's Retreat row closes the card and leaves the board in view.
2. The eligible Benched Pokémon glow. A tap on one retreats to it.
3. If the engine offers more than one payment, Energy buttons ask which to discard, with the board still in view.
4. Back, or a tap anywhere else, cancels. Nothing is submitted before the last tap.

## Deck builder

- **Your decks:** opened from the menu and from New match. The player's decks come first, then the built-in ones. A built-in deck can be copied but not changed.
- **Editor:** the deck and its count at the top, the cards below. A tap adds a copy, minus removes one, and holding a card opens it to read.
- **Finding cards:** search by name in the app's language; filter by Pokémon or Trainer, type, stage, ex and set.
- **Rules:** deck size, copies per name and the need for a Basic Pokémon come from the ruleset. An evolution with nothing to evolve from gives a warning that does not block.
- **Unfinished decks:** every change is saved. An unfinished deck is listed with what is missing and can't be chosen for a match.

## QR codes

- **Scan:** the phone's camera, inside the app. A picture or screenshot can be opened on the phone and on Windows. The deck opens in the editor before it is saved.
- **Share:** a complete deck can be shown as a code and saved as a picture.
- **Format:** the payload Pokémon TCG Pocket shares ([how it is read](../../../tools/deck-codes/README.md#decoding-and-identity-resolution)). The game accepts codes made here: the owner scanned one of Venusaur ex and Exeggutor ex on 2026-12-27, and got that deck.
- **Left out of a code:** the deck's name, sometimes its Energy types, and the exact artwork. The editor asks for missing Energy. A card that is not released here is named, and the rest is kept as an unfinished deck.

## Phase status

| Phase | Result | Size | Needs | Status |
| --- | --- | --- | --- | --- |
| B0 Open issues | [Issue 121](https://github.com/Almosttall13/Pocket-Engine/issues/121) and [issue 113](https://github.com/Almosttall13/Pocket-Engine/issues/113) closed | Small | – | Done ([PR 150](https://github.com/Almosttall13/Pocket-Engine/pull/150)) |
| B1 Setup and Retreat on the board | Both work on the board at every supported size | Medium | – | Done ([PR 153](https://github.com/Almosttall13/Pocket-Engine/pull/153)) |
| B2 Decks on the device | Decks are saved, changed and deleted, and appear without a restart | Medium | – | Done ([PR 151](https://github.com/Almosttall13/Pocket-Engine/pull/151)) |
| B3 Card browser | Phone trial, then search, filters and card reading | Large | – | Done ([PR 149](https://github.com/Almosttall13/Pocket-Engine/pull/149)) |
| B4 Deck editor | Your decks, the editor, and choosing a deck in New match | Large | B2, B3 | Done ([PR 156](https://github.com/Almosttall13/Pocket-Engine/pull/156)) |
| B5 QR codes | Camera trial, then scanning, opening pictures and sharing | Large | B2; its screens need B4 | Done 2026-12-27: camera trial ([PR 152](https://github.com/Almosttall13/Pocket-Engine/pull/152)), then the screens ([PR 157](https://github.com/Almosttall13/Pocket-Engine/pull/157)). On the Moto G Power all 18 of the owner's scans opened a deck, half of them within 2.0 s and the slowest in 5.8 s. Pokémon TCG Pocket accepts a code made by the app |
| B6 Exit review | Targets measured, owner playtest | Small | All | Done 2026-12-27: targets measured, playtest passed on the phone and on Windows ([PR 158](https://github.com/Almosttall13/Pocket-Engine/pull/158)) |

Statuses are Not started, Started and Done. A phase is Done when every success criterion has executed evidence or the owner records a scope change. B0 to B3 and B5's camera trial can run side by side. If the milestone has to shrink, the stage and set filters go first.

### Success criteria

- **B0:** each Sleep and Burn recovery flip has an event, a coin on the table and a Battle Log line, heads or tails, for both players. The random stream does not change, so seeded matches play out as before. The nine attacks whose damage varies show it, worked out from the attack's effect.
- **B1:** setup by drag and by tap, and Retreat with one and with several payments, are checked at all 17 layout sizes in both languages. A resize, the background and a cancel leave the correct board. The match-start animation checks pass with the new setup.
- **B2:** a deck survives a restart. A damaged file affects only its own deck, and an app killed while saving leaves the old file whole. A deck with a card that no longer exists is listed with the reason.
- **B3:** the trial scrolls real cards on the Moto G Power and chooses the way they are drawn. Every released card can then be found, in CI. *Result (2026-12-26): a small simple card, drawn as one control. Over two runs on the phone the list's median frame is 16.6 ms, with 95% within 33.0 ms in a slow drag and 33.3 ms in a fast flick; the printed card was far too slow ([all numbers](../../../clients/README.md)).*
- **B4:** the editor and `ValidateDeck` agree on every deck the checks build, and a deck built by hand starts a match.
- **B5:** the app reads every deck code picture in the repository, and every built-in deck survives being shown and read again. The camera reads the owner's real codes from another screen on the Moto G Power.

### Rules

- **The engine decides.** The client never works out for itself whether a deck, a placement or a retreat is legal.
- **New screens follow Milestone 5.** Each meets the [layout rules](../architecture/layout-rules.md) and joins the size grid in the same PR.
- **The engine stays free of packages.** A QR package may be added to `clients/` only. The candidate is [ZXing.Net](https://www.nuget.org/packages/ZXing.Net) (Apache 2.0, no dependencies). The camera trial says whether another is needed.
- **Every PR stays green.** The portable suite, the smoke harness and both Release builds pass at every PR.

**Out of scope:** card collections and packs, suggested decks, syncing decks between devices, webcam scanning on Windows, resuming a match after the app closes, energy effects, online play.

## Exit targets

| Measure | Target |
| --- | --- |
| Released cards that can be found and added | All, in CI |
| Decks lost or changed by a restart, an app update or a damaged file | 0, apart from the damaged one |
| Layout grid violations | 0, new screens included |
| Frame time on the Moto G Power while scrolling cards | Median 20 ms or less, 95% within 33 ms |
| Image memory held at once | Within the 128 MiB budget |
| Startup on the Moto G Power | No worse than 4.38 s beyond normal variation |
| Owner playtest | One deck built on the phone and one on Windows, one scanned, and a match with each |

### Exit review (2026-12-27)

Measured on main at `aad2301`, which holds every feature phase.

| Measure | Result | Met |
| --- | --- | --- |
| Released cards that can be found and added | All 1,050, checked on every build: each is found by its name and filters in both languages, and can be added to a deck | Yes |
| Decks lost or changed | 0 in the checks: every built-in deck copied and read again after a restart, twelve kinds of damaged file beside a whole deck, and a save cut short. The owner's own decks were still there after an app update on the phone | Yes |
| Layout grid violations | 0: 272 tables and 13,524 surfaces at 17 sizes, in both languages and text sizes, with the new screens | Yes |
| Frame time on the Moto G Power while scrolling cards | Two runs: median 16.6 ms; 95% within 32.9 and 33.0 ms in a drag, 33.2 and 33.3 ms in a flick. One pause of 133 ms, in one flick, during a full garbage collection | Yes, to the 33.5 ms that the script allows, as in Milestone 7 |
| Image memory held at once | 28.2 MiB at most while scrolling | Yes |
| Startup on the Moto G Power | 4.43 s to the start screen (median of 15 launches, 4.37–4.53 s), against 4.38 s. The first launch after the install took 6.07 s and is not counted | Yes: 50 ms more, taken as normal variation |
| Owner playtest | Passed on the Moto G Power: a deck built and one scanned, a match with each, and a picture of a code opened. Passed on Windows but for the deck's row, below, which the owner tried again after the fix | Yes |

**Found in the playtest, and fixed:** with a mouse, the deck's row in the editor did not scroll, so on Windows the cards past its edge could not be reached. The wheel now scrolls it, and so does dragging it, which the owner tried on Windows and liked. `DeckChecks` does both; before, it moved the row only in code. Nothing said that holding a card opens it to read once the deck had a card in it, so the editor now always says so (the owner's choice over a right-click or a preview under the mouse).

**Still unexplained:** one freeze of at least 5 s after a scan, in an earlier build, while the phone was installing app updates. It has not come back. Slow deck saves are now logged.

## Owner decisions

| # | Question | Decision |
| --- | --- | --- |
| 1 | What is the milestone about? | The deck builder (2026-12-26) |
| 2 | Are QR codes part of it? | Yes, scanning included (2026-12-26) |
| 3 | Where do setup and Retreat happen? | On the board, without a tray or a menu (2026-12-26) |
| 4 | How should the 16 attacks in issue 113 look? | *Recommended:* "50×" on the nine whose damage varies; no number on the seven that hit a chosen, Benched, every or later target |
| 5 | How many Energy types may a deck have? | *Recommended:* up to 3 in the builder. `pocket-v4` allows 10, but a deck code holds at most 3 |
| 6 | Do cards without art appear? | *Recommended:* yes, with the placeholder |

The recommended answers stand unless the owner says otherwise.

## Risks

| Risk | Handling |
| --- | --- |
| Scrolling is not smooth on the phone: preparing a new card took about 25 ms in the Milestone 7 trial | B3 starts with a trial. Only cards on screen are drawn, and small simple cards are the fallback |
| The camera can't read the game's dotted codes: the reader has been tested on pictures, not on a screen filmed at an angle | B5 starts with a trial. Opening a screenshot works without the camera |
| Android's camera permission is refused | It is asked for at the first scan only, and opening pictures still works |
| The hand covers the Bench on a small phone | B1 checks 360 x 640 first |
| The new setup breaks the match-start animation | The Milestone 7 checks are updated in the same PR |
