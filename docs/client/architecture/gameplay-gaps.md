# Gameplay gaps (Milestone 6 G0)

What the client still gets wrong when it plays the released cards under `pocket-v4`, and the check that keeps this list true. [Milestone 6](../roadmap/milestone-6-gameplay-completeness.md) takes its work from here: G1 removes the rows about questions, G2 the rows about the Battle Log and revealed cards.

## What the check does

`GameplayCoverageTests` plays every released card with fixed seeds, so the same cards and code always give the same result:

- **One full match per card**, with a deck built round it, against one of the baseline decks.
- **Four prepared tables per attack, Ability and Trainer effect**, set up so that the effect can be used. A card the match never reaches is still covered here.
- **One made-up event of every type**, read as the player it belongs to and as the opponent. Rare events do not depend on how a match goes.

Every question is read the way the client reads it: its kind, where it is drawn, its words in English and Spanish, and whether its answers can be told apart. The check reads the model the client draws from. It does not draw the screens. The smoke harness draws one prepared match of each kind of question.

Hidden information stays out of it. Events are read only after the engine has filtered them for the player who is looking.

## Rules

| Rule | What it means | Phase |
| --- | --- | --- |
| can't be drawn | The client refuses the question, or leaves out one of its answers | G1 |
| cards as text | Cards, or Pokémon in play, are offered as rows of text | G1 |
| same answers | Two different answers read the same. Identical copies of one card do not count | G1 |
| no question | Nothing says what is being asked | G1 |
| wrong count | The number in the question, or in the count the client shows with it, does not fit the number of answers it takes | G1 |
| English question, English answer | The Spanish text is the English text | G1 |
| raw answer | An answer shows an internal id | G1 |
| no Battle Log line | An event type leaves no line for a player who is sent it | G2 |
| cards not shown | Cards were looked at or revealed and the client does not show them | G2 |
| not reached | The check never saw this move, question or kind of choice, so it proves nothing about it | – |

## The exact list

The check reads the rows of this table. It fails on a gap that is not here and on a row that is no longer true, so a fix takes its row away. The failure message gives an example and the row as it should be. Do not add a row to let a new gap through without the owner's agreement.

| Phase | Rule | What |
| --- | --- | --- |
| G1 | cards as text | divide from Energy for Pokémon in play |
| G1 | cards as text | divide from Pokémon in play |
| G1 | cards as text | select from Stadium |
| G1 | cards as text | select from attached Energy |
| G1 | cards as text | select from attached Tools |
| G1 | cards as text | select from discard pile |
| G1 | cards as text | select from hand |
| G1 | same answers | select from discard pile |
| G1 | same answers | select from hand |
| G1 | wrong count | count shown with divide |
| G1 | wrong count | count shown with order |
| G1 | wrong count | prompt.choose.exactly |
| G1 | English question | Choose 1 of your Basic Pokémon in play |
| G1 | English question | Choose 1 of your Benched Pokémon |
| G1 | English question | Choose 1 of your Benched [L] Pokémon |
| G1 | English question | Choose 1 of your Electivire or Luxray |
| G1 | English question | Choose 1 of your Grass Pokémon in play |
| G1 | English question | Choose 1 of your Palossand or Mimikyu that has damage on it |
| G1 | English question | Choose 1 of your Stage 2 Pokémon |
| G1 | English question | Choose 1 of your Water Pokémon with a maximum HP of 50 or less |
| G1 | English question | Choose 1 of your damaged Pokémon |
| G1 | English question | Choose 1 of your opponent's Benched Basic Pokémon |
| G1 | English question | Choose 1 of your opponent's Benched Pokémon |
| G1 | English question | Choose 1 of your opponent's damaged Benched Pokémon |
| G1 | English question | Choose Golem or Onix |
| G1 | English question | Choose a Basic Pokémon from your opponent's discard pile |
| G1 | English question | Choose a Pokémon to shuffle into your deck for each Pokémon you put into your hand |
| G1 | English question | Choose a Psychic Pokémon with 2 or more Psychic Energy |
| G1 | English question | Choose a Water Pokémon that is not an ex |
| G1 | English question | Choose a damaged Colorless Pokémon |
| G1 | English question | Choose one of your Benched Pokemon (grass-type) |
| G1 | English question | Choose one of your Benched Pokémon |
| G1 | English question | Choose one of your opponent's Pokemon |
| G1 | English question | Choose one of your opponent's Pokémon |
| G1 | English question | Choose one of your own Pokemon |
| G1 | English question | Choose one of your own Pokemon (water-type) |
| G1 | English question | Choose your Carracosta or Jellicent |
| G1 | English question | Choose your Mew ex in the Active Spot |
| G1 | English question | Choose your Miltank |
| G1 | English question | Choose your Muk or Weezing in the Active Spot |
| G1 | English question | Choose your Shiinotic or Tsareena |
| G1 | English question | Your Active Pokémon that has damage on it |
| G1 | English answer | During this turn, attacks used by your Pokémon that evolve from Eevee do +10 damage to your opponent's Active Pokémon. |
| G1 | English answer | Heal 20 damage from each of your Pokémon that evolves from Eevee. |
| G1 | English answer | Leave your deck as it is. |
| G1 | English answer | Shuffle your deck. |
| G2 | no Battle Log line | ActionDenied |
| G2 | no Battle Log line | AttackCopied |
| G2 | no Battle Log line | AttackFailedConfusion |
| G2 | no Battle Log line | AttackFailedDenial |
| G2 | no Battle Log line | AttackGateCheck |
| G2 | no Battle Log line | CardCreated |
| G2 | no Battle Log line | CardCreated, as the other player sees it |
| G2 | no Battle Log line | CardTaken |
| G2 | no Battle Log line | CardsDiscarded |
| G2 | no Battle Log line | CardsShuffledIntoDeck |
| G2 | no Battle Log line | CardsShuffledIntoDeck, as the other player sees it |
| G2 | no Battle Log line | CoinsRerolled |
| G2 | no Battle Log line | ConfusionCheck |
| G2 | no Battle Log line | DamageIntercepted |
| G2 | no Battle Log line | DamageMoved |
| G2 | no Battle Log line | DeckLooked, as the other player sees it |
| G2 | no Battle Log line | DeckShuffled |
| G2 | no Battle Log line | DenialApplied |
| G2 | no Battle Log line | DrawBlockedHandFull |
| G2 | no Battle Log line | DrawDiscardedHandFull |
| G2 | no Battle Log line | DrawFailedEmptyDeck |
| G2 | no Battle Log line | EffectPrevented |
| G2 | no Battle Log line | EffectsEnded |
| G2 | no Battle Log line | EnergyPreviewUpdated |
| G2 | no Battle Log line | EnergyTypeChanged |
| G2 | no Battle Log line | EnergyZoneRerolled |
| G2 | no Battle Log line | HandRevealed, as the other player sees it |
| G2 | no Battle Log line | HandShuffledIntoDeck |
| G2 | no Battle Log line | KnockedOutToHand |
| G2 | no Battle Log line | KnockoutAvoided |
| G2 | no Battle Log line | KnockoutPointsChanged |
| G2 | no Battle Log line | ModeChosen |
| G2 | no Battle Log line | NextCoinForced |
| G2 | no Battle Log line | NextEnergyChanged |
| G2 | no Battle Log line | PhaseChanged |
| G2 | no Battle Log line | PokemonDiscarded |
| G2 | no Battle Log line | PokemonReturned |
| G2 | no Battle Log line | ReactionTriggered |
| G2 | no Battle Log line | SearchResolved |
| G2 | no Battle Log line | SearchResolved, as the other player sees it |
| G2 | no Battle Log line | SpotMarked |
| G2 | no Battle Log line | SpotReactionTriggered |
| G2 | no Battle Log line | StadiumDiscarded |
| G2 | no Battle Log line | StadiumTriggered |
| G2 | no Battle Log line | SupporterCopied |
| G2 | no Battle Log line | TargetsSelected |
| G2 | no Battle Log line | TargetsSelected, as the other player sees it |
| G2 | no Battle Log line | ToolsReturnedToHand |
| G2 | no Battle Log line | TrainerReturnedToHand |
| G2 | cards not shown | CardsRevealed |
| G2 | cards not shown | DeckLooked |
| G2 | cards not shown | DeckRevealed |
| G2 | cards not shown | HandRevealed |
| – | not reached | Energy type choice |
| – | not reached | prompt.ability |
| – | not reached | prompt.bench |
| – | not reached | prompt.choose |
| – | not reached | prompt.choose.any |
| – | not reached | prompt.distribute |
| – | not reached | prompt.hand |
| – | not reached | prompt.pokemon.opponent.typed |
| – | not reached | prompt.pokemon.own |
| – | not reached | prompt.pokemon.own.typed |
| – | not reached | prompt.search |
| – | not reached | prompt.tool |

## Notes on the list

- **Wrong count** in a question is one card, Nasty Notice (B2B-065): it asks to "Choose 0 card" and takes 2 to 6.
- **The count shown with a division or an ordering** was not in the milestone plan. Dividing 2 Energy says "Choose 0 to 2" and offers "Select none", but the engine takes exactly 2. Ordering 3 cards draws one slot, and also offers "Select none".
- **English answer** was not in the milestone plan. The four texts are the choices on A3-145, A3B-066, A4B-308 and A4B-309.
- **No Battle Log line** includes bookkeeping such as `PhaseChanged`. G2 decides which types get a line and which are deliberately silent.
- **Not reached** holds no released card. Every move of all of them was used. The rows are eleven general questions and one kind of choice, naming an Energy type, that the engine supports and no released card uses. A new card that asks one takes its row away.
- **Never a question in practice.** Koga, Budding Expeditioner and Lyra have written questions that only ever offer the one Active Pokémon, so the engine does not ask. Their texts are read from the card files.
- **No Pokémon to use them on.** Lana, Whitney, Marlon and Piers name Pokémon that are not released. The check plays them with stand-in Pokémon.

## Run it

```bash
dotnet run -c Release --project src/PocketEngine.Tests -- --filter "Gameplay coverage"
```

It takes about 20 seconds on four cores. Set `POCKET_COVERAGE_REPORT` to a file path to also write every question the check saw, with the cards that ask it. CI keeps that report with the test output, as `test-output-gameplay-coverage.txt`.
