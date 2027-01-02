| Primitive | Fields it reads (besides `type`, `id`, `condition`) |
|---|---|
| `ApplyStatus` | `target`, `status`, `statuses`, `pick`, `recoveryCoins`, `poisonDamage`, `chance` |
| `ArrangeDeckTop` | `count`, `per`, `target` |
| `AttachEnergy` | `amount`, `target`, `energyType`, `source`, `filter`, `distribution`, `pool`, `differentTypes`, `perRecipient` |
| `AttachTool` | `target` |
| `ChangeEnergyType` | `target` |
| `ChangeNextEnergy` | `target`, `energyTypes` |
| `Choose` | `options` |
| `CoinModifier` | not audited yet: any field loads, so check its section of this guide |
| `CoinReroll` | not audited yet: any field loads, so check its section of this guide |
| `CopyAttack` | `copyFrom`, `onUnpayable`, `requireCost` |
| `CopySupporter` | `source` |
| `CostModifier` | `amount`, `appliesWhen`, `attackId`, `binding`, `costType`, `duration`, `energyType`, `target` |
| `CreateCard` | `card`, `tag`, `destination`, `target` |
| `Damage` | `amount`, `per`, `target`, `chance` |
| `DamageModifier` | `amount`, `appliesToBench`, `appliesWhen`, `attackId`, `binding`, `direction`, `duration`, `nonStackingGroup`, `target` |
| `DamagePrevention` | `binding`, `direction`, `duration`, `includesAbilityDamage`, `target` |
| `Denial` | `appliesWhen`, `attackId`, `binding`, `deny`, `duration`, `gate`, `pick`, `scope`, `statuses`, `target` |
| `Devolve` | `target` |
| `Discard` | `target`, `filter`, `destination`, `beforeDamage` |
| `Draw` | `amount`, `per`, `target` |
| `EarlyEvolution` | `binding` |
| `EffectPrevention` | `direction`, `duration`, `target` |
| `EndTurn` | none |
| `EnergyDiscard` | `target`, `energyType`, `amount` |
| `EnergyMultiplier` | not audited yet: any field loads, so check its section of this guide |
| `EvolveFromDeck` | `target`, `filter` |
| `EvolveFromHand` | `target`, `skipStage` |
| `EvolvesAs` | `binding`, `card` |
| `ExtraRandomPick` | `amount`, `attackId`, `duration` |
| `FlipCoins` | `coins`, `mode`, `onHeads`, `onTails`, `perHeads`, `target` |
| `ForceNextCoin` | none |
| `Heal` | `amount`, `target`, `filter`, `chance` |
| `HpModifier` | not audited yet: any field loads, so check its section of this guide |
| `KnockOut` | `target` |
| `KnockoutDestination` | `destination` |
| `KnockoutPoints` | `amount` |
| `LookAtDeck` | `target`, `count`, `take`, `destination`, `remainder`, `filter` |
| `MoveDamage` | `target`, `destination`, `amount` |
| `MoveEnergy` | `amount`, `source`, `target`, `destination`, `energyType`, `energyTypes`, `filter`, `distribution`, `pool`, `perRecipient` |
| `PreviousEvolutionAttacks` | not audited yet: any field loads, so check its section of this guide |
| `PutOnBench` | `target` |
| `Reaction` | `anchor`, `binding`, `duration`, `on`, `target`, `then` |
| `ReduceDamage` | `amount` |
| `RemoveStatus` | `target`, `status`, `pick` |
| `RepeatAttack` | `amount` |
| `RerollNextEnergy` | none |
| `RetreatCost` | `amount`, `appliesWhen`, `attackId`, `binding`, `costType`, `duration`, `energyType`, `target` |
| `ReturnPokemon` | `target`, `destination` |
| `ReturnTrainerToHand` | none |
| `RevealDeck` | `target`, `count`, `filter`, `public`, `remainder` |
| `RevealHand` | `target`, `filter`, `public`, `count` |
| `Search` | `count`, `destination`, `filter`, `source`, `target` |
| `SearchRandom` | `count`, `destination`, `filter`, `source`, `target` |
| `SetRemainingHp` | `target`, `amount` |
| `ShuffleDeck` | `target` |
| `ShuffleHandIntoDeck` | `target` |
| `ShuffleIntoDeck` | `target`, `public`, `beforeDamage` |
| `StatusDamageModifier` | `amount`, `binding`, `status` |
| `SurviveKnockout` | `amount` |
| `SwapWithDeck` | `filter`, `target` |
| `Switch` | `target`, `destination`, `chooser` |
| `TakeRandomFromOpponentDiscard` | `count`, `filter` |
| `ToolSlots` | `amount`, `binding` |
| `VariableDamage` | `amount`, `amounts`, `per`, `target`, `direction` |
| `WeaknessMultiplier` | `amount`, `binding` |
