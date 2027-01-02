| Primitive | Can pause? | What it asks |
|---|---|---|
| `Damage`, `Heal`, `ApplyStatus`, `RemoveStatus`, `Reaction`, `DamageModifier` (instance-bound), `Denial` (Pokémon-bound), `DamagePrevention` (incoming), `EffectPrevention`, `CostModifier`, `RetreatCost`, `AttachTool` | yes | which Pokémon (a `choose...` target) |
| `FlipCoins` | yes | which Pokémon to pin - asked before the first coin |
| `AttachEnergy` | yes | which Pokémon; from the discard pile also which Energy; with `distribution: "playerChoice"` how to divide |
| `EnergyDiscard`, `MoveEnergy` | yes | which Energy (one decision; a chosen host or destination as well is rejected); with `distribution: "playerChoice"` how to divide one Energy type among the destination Pokémon |
| `Discard` | yes | which cards / Pokémon / Tool (whatever the canonical target selects) |
| `Switch` | yes | which Benched Pokémon replaces the Active (the controller or, e.g. Sabrina, the opponent) |
| `Search` | yes | which cards to take, from the deck or the discard pile (legacy `instance` choice) |
| `EvolveFromDeck` | yes | which Pokémon evolves (a `choose...` target); the evolution card itself is picked at random |
| `EvolveFromHand` | yes | which Pokémon evolves (a `choose...` target), then which card from the hand when different cards fit it |
| `ArrangeDeckTop` | yes | the order of the top cards of the deck looked at, your own or your opponent's (legacy `order` choice, shown to the chooser only) |
| `LookAtDeck` (with `take`) | yes | which of the cards looked at go into the hand (a legacy `instance` choice, shown to the chooser only) |
| `ChangeEnergyType` | yes | which of the opponent's Active Pokémon's Energy to change, when it is chosen |
| `ShuffleIntoDeck` | yes | which cards (a hand or discard-pile query, or Pokémon Tools in play) go back into the deck |
| `SwapWithDeck` | yes | which card in the hand is sent back to the deck (the card drawn in its place is random) |
| `ReturnPokemon` | yes | which Pokémon returns to the hand or deck (a `choose...` target) |
| `KnockOut` | yes | which Pokémon is Knocked Out (a `choose...` target) |
| `SetRemainingHp` | yes | which Pokémon's remaining HP is set (a `choose...` target) |
| `Devolve` | yes | which Pokémon devolves (a `choose...` target) |
| `CopyAttack` | yes | which attack to use as this attack (`copyFrom: "opponentHandAndDeck"` picks at random and asks nobody) |
| `Choose` | yes | which option, when two or more are on offer (a `mode` choice; the option's own effects may then ask, in a frame of their own) |
| `MoveDamage` | yes | which Pokémon the damage comes from; the receiving Pokémon is fixed (a chosen one is rejected at load) |
| `PutOnBench` | yes | which card (a `card` query, e.g. over a discard pile) goes onto the Bench |
| `Draw`, `ReturnTrainerToHand`, `KnockoutDestination`, `SearchRandom`, `TakeRandomFromOpponentDiscard`, `RevealDeck`, `VariableDamage`, `HpModifier`, `StatusDamageModifier`, `WeaknessMultiplier`, `EnergyMultiplier`, `CopySupporter`, `ForceNextCoin`, `EndTurn`, `CoinReroll`, `CoinModifier`, `ExtraRandomPick`, `CreateCard`, `RerollNextEnergy`, `ChangeNextEnergy`, `PreviousEvolutionAttacks`, `RevealHand`, `ShuffleHandIntoDeck`, `ShuffleDeck`, `ReduceDamage`, `SurviveKnockout`, `KnockoutPoints`, `EarlyEvolution`, `EvolvesAs`, `RepeatAttack`, `ToolSlots` | no | - |
