using PocketEngine.Model;

namespace PocketEngine.Client;

internal sealed record CardRow(string Label, string? Key = null, CardView? Card = null)
{
    public override string ToString() => Label;
}

/// <summary>Projects the current seat's view into display rows without owning controls or session state.</summary>
internal sealed class MatchRenderer(MatchText text, int benchSize)
{
    public static string Turn(GameView view, long seed) => $"Viewing {view.ViewerId}  •  " + (view.Status switch
    {
        GameStatus.Setup => $"Opening placement  •  First turn: {view.TurnOrder[0]}  •  Seed {seed}",
        GameStatus.Finished => $"{(view.IsDraw ? "Draw" : $"{view.WinnerId} wins")}  •  {view.WinReason}  •  Turn {view.TurnNumber}  •  Seed {seed}",
        _ => $"Turn {view.TurnNumber}  •  {view.ActivePlayerId}  •  {view.Phase}  •  Seed {seed}",
    });

    public CardRow[] Hand(GameView view) => view.Player(view.ViewerId!).Hand
        .Select(card => new CardRow(text.Name(card.DefinitionKey), card.DefinitionKey, card)).ToArray();

    public string Inspect(CardRow row) => row.Key is { } key ? text.Describe(key, row.Card) : "";

    public CardRow[] Board(GameView view, PlayerView player)
    {
        var rows = new List<CardRow>
        {
            new($"{player.PlayerId}  •  {player.Points} points"),
            new($"Hand {player.HandCount}  •  Deck {player.DeckCount}"),
            new($"Energy Zone: {player.NextEnergy?.ToString() ?? "—"}  •  Queue: {MatchText.Join(player.QueuedEnergy)}"),
        };
        foreach (var effect in player.StandingEffects) rows.Add(new CardRow(MatchText.Effect(effect)));
        if (view.Stadium is { } stadium && player.PlayerId == view.ViewerId)
        {
            rows.Add(new CardRow($"Stadium: {text.Name(stadium.DefinitionKey)} ({stadium.OwnerId})", stadium.DefinitionKey));
            var used = stadium.AbilityUsedOnTurn.Where(entry => entry.Value == view.TurnNumber).Select(entry => entry.Key).ToArray();
            if (used.Length > 0) rows.Add(new CardRow($"    Ability used this turn: {MatchText.Join(used)}", stadium.DefinitionKey));
        }
        if (view.Status == GameStatus.Setup && player.PlayerId != view.ViewerId)
            rows.Add(new CardRow(player.SetupReady ? "Opening board is face down" : "Waiting for opening placement"));
        else
        {
            AddBoardCard("Active", player.Active);
            for (int i = 0; i < benchSize; i++)
                AddBoardCard($"Bench {i + 1}", player.Bench.ElementAtOrDefault(i));
        }
        rows.Add(new CardRow($"Energy discard: {MatchText.Join(player.EnergyDiscard)}"));
        rows.Add(new CardRow($"Card discard ({player.Discard.Count})"));
        foreach (var card in player.Discard) rows.Add(new CardRow($"    {text.Name(card.DefinitionKey)}", card.DefinitionKey, card));
        return rows.ToArray();

        void AddBoardCard(string slot, CardView? card)
        {
            if (card == null)
            {
                rows.Add(new CardRow($"{slot}: —"));
                return;
            }
            string hp = card.MaxHp is int max ? $"  •  HP {Math.Max(0, max - card.Damage)}/{max}" : "";
            rows.Add(new CardRow($"{slot}: {text.Name(card.DefinitionKey)}{hp}", card.DefinitionKey, card));
            rows.Add(new CardRow($"    Damage {card.Damage}  •  Energy {MatchText.Join(card.AttachedEnergy)}", card.DefinitionKey, card));
            if (card.StatusConditions.Count > 0 || card.AttachedTools.Count > 0)
                rows.Add(new CardRow($"    Status {MatchText.Join(card.StatusConditions)}  •  Tools {MatchText.Join(card.AttachedTools.Select(text.Name))}", card.DefinitionKey, card));
            foreach (var effect in card.StandingEffects)
                rows.Add(new CardRow($"    {MatchText.Effect(effect)}", card.DefinitionKey, card));
        }
    }
}
