using PocketEngine.App.Presentation;

namespace PocketEngine.Client;

internal sealed record CardRow(string Label, CardPresentation? Card = null, int? BenchNumber = null, bool IsSlot = false,
    bool IsNextBench = false, bool IsDetail = false, string? Cue = null)
{
    public override string ToString() => Label;
}

/// <summary>Formats platform-neutral presentation data for the current list-based controls.</summary>
internal static class MatchRenderer
{
    public static string Turn(BattlefieldPresentation match, long seed) => $"Viewing {match.ViewerId}  •  " + (match.Turn.Status switch
    {
        MatchStatusView.Setup => $"Opening placement  •  First turn: {match.Turn.FirstPlayerId}  •  Seed {seed}",
        MatchStatusView.Finished => $"{(match.Result!.IsDraw ? "Draw" : $"{match.Result.WinnerId} wins")}  •  {match.Result.Reason}  •  Turn {match.Turn.Number}  •  Seed {seed}",
        _ => $"Turn {match.Turn.Number}  •  {match.Turn.ActivePlayerId}  •  {match.Turn.Phase}  •  Seed {seed}",
    });

    public static string TurnTitle(TurnPresentation turn) => turn.Status == MatchStatusView.Setup
        ? "Opening placement"
        : $"Turn {turn.Number} · {turn.ActivePlayerId} · {turn.Phase}";

    public static string Result(ResultPresentation result) =>
        (result.IsDraw ? "Draw" : $"{result.WinnerId} wins") + " · " + (result.Reason switch
        {
            WinReason.Points => "Points goal reached",
            WinReason.NoPokemonToPromote => "No Pokémon available to promote",
            WinReason.DeckEmpty => "Deck empty",
            WinReason.TurnLimit => "Turn limit reached",
            WinReason.Concede => "Conceded",
            _ => result.Reason?.ToString() ?? "Match complete",
        });

    public static CardRow[] Hand(HandPresentation hand) => hand.Cards.Select(card => new CardRow(card.Name, card)).ToArray();

    public static CardRow[] Board(PlayerBoardPresentation player)
    {
        var rows = new List<CardRow>
        {
            new($"{player.PlayerId}  •  {player.Points} points"),
            new($"Hand {player.HandCount}  •  Deck {player.DeckCount}"),
            new($"Energy Zone: {player.EnergyZone.Next?.ToString() ?? "—"}  •  Queue: {Join(player.EnergyZone.Queue)}"),
        };
        foreach (string effect in player.StandingEffects) rows.Add(new CardRow(effect));
        if (player.OpeningHidden)
            rows.Add(new CardRow(player.SetupReady ? "Opening board is face down" : "Waiting for opening placement"));
        else
        {
            int? nextBench = player.Bench.FirstOrDefault(slot => slot.Pokemon == null)?.BenchNumber;
            AddSlot(player.Active);
            foreach (var slot in player.Bench) AddSlot(slot, nextBench != null && slot.BenchNumber == nextBench);
        }
        rows.Add(new CardRow($"Energy discard: {Join(player.EnergyZone.Discard)}"));
        rows.Add(new CardRow($"Card discard ({player.Discard.Length})"));
        foreach (var card in player.Discard) rows.Add(new CardRow($"    {card.Name}", card));
        return rows.ToArray();

        void AddSlot(PokemonSlotPresentation slot, bool isNextBench = false)
        {
            string label = slot.BenchNumber is { } number ? $"Bench {number}" : "Active";
            if (slot.Pokemon is not { } card)
            {
                rows.Add(new CardRow($"{label}: —", BenchNumber: slot.BenchNumber, IsSlot: true, IsNextBench: isNextBench));
                return;
            }
            string hp = card.MaxHp is int max ? $"  •  HP {Math.Max(0, max - card.Damage)}/{max}" : "";
            rows.Add(new CardRow($"{label}: {card.Name}{hp}", card, slot.BenchNumber, IsSlot: true));
            rows.Add(new CardRow($"    Damage {card.Damage}  •  Energy {Join(card.AttachedEnergy)}", card, IsDetail: true));
            if (!card.StatusConditions.IsEmpty || !card.AttachedTools.IsEmpty)
                rows.Add(new CardRow($"    Status {Join(card.StatusConditions)}  •  Tools {Join(card.AttachedTools)}", card, IsDetail: true));
            foreach (string effect in card.StandingEffects) rows.Add(new CardRow($"    {effect}", card, IsDetail: true));
        }
    }

    public static string Join<T>(IEnumerable<T> items)
    {
        string result = string.Join(", ", items);
        return result.Length == 0 ? "—" : result;
    }
}
