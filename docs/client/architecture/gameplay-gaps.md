# Gameplay gaps (Milestone 6 G0)

What the client still gets wrong when it plays the released cards under `pocket-v4`, and the check that keeps this list true. [Milestone 6](../roadmap/milestone-6-gameplay-completeness.md) takes its work from here: G1 removed the 46 rows about questions, and G2 the 53 about the Battle Log and revealed cards. No released card has a gap left.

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
| same answers | Two different answers read or look the same. Identical copies of one card do not count, but one Tool on two Pokémon does | G1 |
| no question | Nothing says what is being asked | G1 |
| no source | Nothing names the card or effect that asks. Choosing a new Active Pokémon is asked by the rules, so it has none | G1 |
| wrong count | The number in the question, or in the count the client shows with it, does not fit the number of answers it takes | G1 |
| English question, English answer | The Spanish text is the English text, or is empty. A card file can give the Spanish itself, or `texts` in `data/locales/messages.es.json` can | G1 |
| raw answer | An answer shows an internal id | G1 |
| no Battle Log line | An event type leaves no line for a player who is sent it, and is not [silent on purpose](#silent-on-purpose) | G2 |
| cards not shown | An event told a player which cards were looked at or revealed, and the client gets nothing to show. Cards the player has just picked from do not count | G2 |
| no Spanish on the card | A released card's name, attack, Ability or printed text has no Spanish, so its English would stand inside Spanish questions, the Battle Log and the card. A name that is the same in both languages still has to be given | G6 |
| not reached | The check never saw this move, question or kind of choice, so it proves nothing about it | – |

## The exact list

The check reads the rows of this table. It fails on a gap that is not here and on a row that is no longer true, so a fix takes its row away. The failure message gives an example and the row as it should be. Do not add a row to let a new gap through without the owner's agreement.

| Phase | Rule | What |
| --- | --- | --- |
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

## Silent on purpose

These event types leave no Battle Log line. The list is `MatchHistory.Silent`, and a test keeps this table and the code the same. Every other type has a line for every player who is sent it.

| Event | Why it has no line |
| --- | --- |
| EnergyPreviewUpdated | Comes with every turn. The Energy Zone always shows the next Energy. |
| PhaseChanged | The steps of a turn. What happens in them has lines of its own. |
| TargetsSelected | What the effect then does to the target has its own line. A line here would come before every one of those. |

## Notes on the list

- **No G1 or G2 rows are left.** Their rules still run, so a new card that asks an unclear question, or a new event type that nobody hears about, fails the check.
- **Not reached** holds no released card. Every move of all of them was used. The rows are eleven general questions and one kind of choice, naming an Energy type, that the engine supports and no released card uses. A new card that asks one takes its row away.
- **Never a question in practice.** Koga, Budding Expeditioner and Lyra have written questions that only ever offer the one Active Pokémon, so the engine does not ask. Their texts are read from the card files.
- **No Pokémon to use them on.** Lana, Whitney, Marlon and Piers name Pokémon that are not released. The check plays them with stand-in Pokémon.

## Run it

```bash
dotnet run -c Release --project src/PocketEngine.Tests -- --filter "Gameplay coverage"
```

It takes about a minute on four cores, most of it for the [motion plan check](motion-plan.md), which watches the same matches. Set `POCKET_COVERAGE_REPORT` to a file path to also write every question the check saw, with the cards that ask it. CI keeps that report with the test output, as `test-output-gameplay-coverage.txt`.
