# D5 design note: a Trainer-level play condition

Status: **for the owner's decision.** Nothing in this note is built. It answers D5 of `trainer-coverage-plan.md` (you said yes: "a Trainer-level play condition should hide unplayable cards from legal actions") and settles how, so the build can start once the questions in section 9 are answered.

## 1. The problem (finding F1)

A Trainer's `condition` lives on an effect. When it fails, the effect does nothing, and the card is still a legal play. The player spends their Supporter for nothing, and an AI is offered the play as if it were useful. In the real game the card cannot be played at all.

Today the pool has **four** cards whose text says "You can use this card only if ...":

| Card | Set | Status | Condition |
|---|---|---|---|
| Lusamine | A3a | shipped | opponent has at least 1 point |
| Beast Wall | A3a | shipped | opponent has no points |
| Rising Star | C1 | review-needed | 3 or more different Pokemon types in play |
| Blue's Provocation | C1 | review-needed | you have Venusaur, Charizard, Blastoise or Pidgeot in play |

and **three more** that are not encoded yet: Lana (Araquanid in play), Piers (Galarian Obstagoon in play), Juggler (3 or more Energy types on your Pokemon), plus Psychic (your Active has the Psychic attack). That is eight cards, four of them wrong today.

Two shipped cards (Rare Candy, Quick-Grow Extract) say "you can't use this card during your first turn ...". I have **not** checked how they are enforced today; section 9 asks whether they move to the new mechanism.

## 2. What it must do, and what it must not

Must:
- Hide the card from `GenerateLegalActions` when the condition does not hold, and refuse `PlayTrainerAction` with a clear reason, through the **same** check (the engine already has one admission path, `AdmitPlayTrainer`, that both use).
- Read like the card text, and reuse the condition vocabulary that already exists (`pokemonInPlay`, `points`, `distinctTypes`, `hasAttack`, ...). No second vocabulary.
- Add no state to a game, so the **save format does not change**.

Must not:
- Change any golden. I grepped the golden files: none mentions Lusamine, Beast Wall, Rising Star or Blue's Provocation. The test suite will still prove it.
- Hide a card for a reason the player cannot see. See section 5 (hidden information).

## 3. Options

**A. A `playCondition` on the Trainer (recommended).** A list of the existing condition entries, on the `trainer` object next to `effects`. All must hold. Evaluated in `AdmitPlayTrainer`.

**B. Mark an effect's `condition` as a gate** (`"gate": true`). No new field, but the gate is hidden inside an effect, a card can gate on effect 2 and not effect 1, and the legal-action code has to read inside effects. It repeats the F1 confusion in a new place.

**C. Keep today's behavior.** Four wrong cards become eight.

A is the one that reads like the card ("You can use this card only if ...") and puts the rule where admission looks.

## 4. Proposed design (A)

Data:

```json
"trainer": {
  "kind": "supporter",
  "playCondition": [ { "subject": "player", "check": "pokemonInPlay", "value": "Araquanid" } ],
  "effects": [ ... ]
}
```

- `playCondition` is optional, a list of the same entries as `condition` (including `anyOf` / `allOf`, `negate`, `quantifier`). Entries are ANDed.
- Subjects are the board keywords an effect condition already uses, read from the **acting player's** point of view: `self`, `activeSelf`, `benchSelf`, `activeOpponent`, `player`, `opponent`.
- Checks that need something only an effect produces are refused at load: a `ref` subject, `ran`, `resultCount`, and event checks (`eventKnockedOut`, ...). Nothing has happened yet when a card is being considered.
- Allowed for every Trainer kind except Stadium and Tool in the first build (a Stadium or Tool "can't be used" is a different rule; section 9).

Where it runs:
- `TrainerResolver.AdmitPlayTrainer`, after the card is found and its kind is known, **before** `CheckEffectsSatisfiable`. Failing returns `Refusal("You can use this card only if ...", "PLAY_CONDITION")`. The message is built from the condition, or the card text when it has one. The legal-action generator already filters candidates through admission, so nothing else changes there.
- I will read how a condition is evaluated outside a running effect (the feasibility check builds a read-only context with `Legality.Read`) and **confirm in a first spike** that `ConditionEvaluator` can run on it without an effect list. That is the one unverified assumption in this note.

Copying (Penny, Smeargle, Copycat-like effects): a copied Supporter runs in another card's play. Recommended rule: **the copy is judged by the copied card's `playCondition` against the copier's board when it is about to run; if it fails, the copy does nothing.** It is not "ineligible to be picked" (that would change the random pick, which is what the card says). Section 9 asks you to confirm, because I do not know the official ruling.

Migration of the four existing cards: the effect-level `condition` moves up to `playCondition`. Lusamine and Beast Wall are shipped, so their card data changes; Rising Star and Blue's Provocation are still in review, so they simply change before promotion. Their behavior rows change from "accept either outcome" to "not offered when the condition fails, offered and working when it holds".

## 5. Hidden information

A hidden-from-view reason must not decide what the player is offered. Every check I would allow reads either the acting player's own board, or the public board (points, Pokemon in play, attached Energy, hand **size**). None reads the opponent's hand contents or either deck's order. At load, `playCondition` is validated against an allow-list of checks marked "public"; anything else is refused. The 150-game non-interference sweep runs for each card wave, as for every other mechanism.

## 6. The mechanism's full contract (ground rule)

| Item | What |
|---|---|
| Load-time check | refuse `ref` / result / event checks; refuse non-public checks; unknown members refused by F2 |
| Schema | `trainer.playCondition` added to `card.schema.json` (regenerated) |
| Effect field row | not an effect; recorded in the card-model field list |
| Pause entry | none (evaluated, never asks) |
| Result kind | none |
| Composition-matrix cells | playCondition x each Trainer kind; x copy (Penny/Smeargle); x `FlipCoins` is not applicable |
| Register row | `unsupported-patterns` loses "only if" Trainers |
| Authoring guide | a "Play conditions" section; the "only if" cards use it |
| Lint | `ReviewCards check` warns when a card's text starts "You can use this card only if" and it has no `playCondition` (this is what keeps the next such card from regressing to F1) |

## 7. Compatibility and risk

| Concern | Answer |
|---|---|
| Save format | **Unchanged.** Nothing is added to game state. |
| Ruleset hash | **Unchanged.** The rules file is not touched. |
| Card database hash | **Changes**, as with any card edit or new card (Lusamine and Beast Wall change). A save made under the old card data is refused with the usual "a card changed" message. That is the same cost as every earlier round that touched a shipped card. |
| Goldens | None mention the four cards (checked). The suite must still show them byte-identical; any difference stops the work. |
| AI / MCTS | It will stop offering the four cards when they cannot be used. That is the intended gain. Search results change only in games that hold those cards. |
| Clients | A card that cannot be played is not in the list. A client that wants to show "why not" needs a reason; section 9 proposes exposing it. |

## 8. Test and build plan

1. Spike: confirm a condition evaluates on the admission context (assumption in section 4).
2. Add `playCondition` to the model, loader validation, schema, and `AdmitPlayTrainer`.
3. Tests: offered when it holds / hidden when it fails / refused with the reason when forced; each of the four cards; a negation case; copy (Penny) both ways; load refusals (ref subject, event check, non-public check); mutation checks on the admission line and on the copy rule.
4. Migrate the four cards; flip their rows; regenerate the desugared data and the reference.
5. Add the lint to `ReviewCards check`.
6. Docs, register, matrix; full `tools/ci.sh`; sweep.
7. Then encode Lana, Piers, Juggler and Psychic on top (they were waiting on this).

One change, one patch. Effort is **M**: the model and admission are small; the copy rule and the lint are the extra.

## 9. Decisions I need from you

| # | Question | My recommendation |
|---|---|---|
| D5a | A copied Supporter whose `playCondition` fails: does nothing (A), or is excluded from the random pick (B)? | A. I do not know the official ruling; this is the more literal reading of "use the effect of that card". |
| D5b | Move Rare Candy and Quick-Grow Extract ("can't use during your first turn ...") to `playCondition` as well? | Yes, after I read how they are enforced now. They are the same player-visible rule. Not in the first patch. |
| D5c | Allow `playCondition` on Tools and Stadiums? | No in the first build. Their "can't" is about attaching or placing, which has its own admission rules. |
| D5d | Expose the refusal reason to clients (a `WhyNotPlayable(card)` query), so a UI can grey a card out with the text? | Yes, as a small read-only call after the main patch. It adds no state. |
| D5e | Build the `ReviewCards check` lint (warn when "You can use this card only if" has no `playCondition`)? | Yes, in the same patch. |

## 10. Stop conditions for this work

Stop and report if: a golden changes; the condition cannot be evaluated without an effect context (the spike); a non-public check turns out to be needed by one of the eight cards; or the save format or ruleset hash would have to change.
