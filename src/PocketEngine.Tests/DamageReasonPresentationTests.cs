using System.Globalization;
using PocketEngine.App;
using PocketEngine.App.Presentation;
using PocketEngine.Events;
using PocketEngine.Model;
using ModelReason = PocketEngine.Model.DamageReason;
using View = PocketEngine.Presentation.DamageReason;

namespace PocketEngine.Tests;

/// <summary>The client's "Weakness", "Poison" and "Burn" labels come from the reason on `DamageApplied`: history text, the damage cue's reason and its weakness bonus.</summary>
public static class DamageReasonPresentationTests
{
    private static MatchHistory HistoryOf(params GameEventData[] events)
    {
        var cards = new CardDatabase().Add(World.Mon("Visible", "fire", 80));
        var view = new GameView("history", "A", GameStatus.InProgress, TurnPhase.Action, 2, "A", null, null, ["A", "B"], null,
            new Dictionary<string, PlayerView>
            {
                ["A"] = new("A", [EnergyType.Fire], 0, null, [], [], 0, 10, [], [], null, true, []),
                ["B"] = new("B", [EnergyType.Water], 0, null, [], [], 1, 10, [], [], null, true, []),
            }, null);
        var bus = new EventBus();
        foreach (var e in events) bus.Emit(e);
        var history = new MatchHistory(cards, CultureInfo.GetCultureInfo("en"));
        history.Add(new SeatUpdate(view, bus.GetLogFor("A"), bus.Count, null), 1);
        return history;
    }

    private static DamageApplied Hit(ModelReason reason, int amount = 30, int? weakness = null) => new("A", "x", amount, null, reason, weakness);

    public static IEnumerable<(string, Action)> All()
    {
        yield return ("the presentation DamageReason has exactly the engine's reasons, in the engine's order, and the adapter maps each one", () =>
        {
            Check.Seq(Enum.GetNames<ModelReason>(), Enum.GetNames<View>());
            foreach (var reason in Enum.GetValues<ModelReason>()) Check.Eq(reason.ToString(), PresentationAdapter.ToView(reason).ToString());
        });

        yield return ("history says where a hit came from: Poison, Burn, recoil, an Ability, a Trainer card, a reaction", () =>
        {
            foreach (var (reason, key, text) in new[]
            {
                (ModelReason.Poison, "history.damage.poison", "from Poison"), (ModelReason.Burn, "history.damage.burn", "from Burn"), (ModelReason.Recoil, "history.damage.recoil", "recoil"),
                (ModelReason.Ability, "history.damage.ability", "from an Ability"), (ModelReason.Trainer, "history.damage.trainer", "from a Trainer card"), (ModelReason.Reaction, "history.damage.reaction", "from a reaction"),
            })
            {
                var row = HistoryOf(Hit(reason)).Snapshot().Rows.Single();
                Check.Eq(key, row.Message.Key); Check.True(row.Text.Contains(text), $"'{row.Text}' says '{text}'"); Check.True(row.Text.Contains("30"));
            }
        });

        yield return ("a plain attack hit keeps the original wording; a hit Weakness added to names the bonus", () =>
        {
            var plain = HistoryOf(Hit(ModelReason.Attack)).Snapshot().Rows.Single();
            Check.Eq("history.damage", plain.Message.Key); Check.True(plain.Text.EndsWith("took 30 damage."), plain.Text);
            var weak = HistoryOf(Hit(ModelReason.Attack, 70, weakness: 20)).Snapshot().Rows.Single();
            Check.Eq("history.damage.weakness", weak.Message.Key); Check.True(weak.Text.Contains("70") && weak.Text.Contains("20 from Weakness"), weak.Text);
        });

        yield return ("the damage cue carries the reason and the weakness bonus, so the board can label a hit without reading text", () =>
        {
            var poison = HistoryOf(Hit(ModelReason.Poison, 10)).Snapshot().Cue!;
            Check.Eq(PocketEngine.Presentation.MatchCueKind.Damage, poison.Kind); Check.Eq(View.Poison, poison.DamageReason!.Value); Check.True(poison.WeaknessBonus == null);
            var weak = HistoryOf(Hit(ModelReason.Attack, 70, weakness: 20)).Snapshot().Cue!;
            Check.Eq(View.Attack, weak.DamageReason!.Value); Check.Eq(20, weak.WeaknessBonus!.Value);
            var other = HistoryOf(new TurnStarted("A", 2, "fire")).Snapshot().Cue;
            Check.True(other == null || other.DamageReason == null, "a cue that is not damage has no reason");
        });
    }
}
