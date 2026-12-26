using System.Globalization;
using PocketEngine.Actions;
using PocketEngine.App;
using PocketEngine.App.Presentation;
using PocketEngine.Events;
using PocketEngine.Model;
using PocketEngine.Presentation;
using static PocketEngine.Tests.World;
using static PocketEngine.Tests.ReviewedCardTests;
using ModelReason = PocketEngine.Model.DamageReason;

namespace PocketEngine.Tests;

/// <summary>
/// What the table needs to show a hit, a Knockout or a coin flip on the card itself. The engine reports each hit's HP before and after (`DamageApplied.hpBefore`/`hpAfter`),
/// where a Knocked Out Pokemon was and where its cards went (`PokemonKnockedOut.spot`/`destination`/`cardIds`) and which card flipped coins (`CoinsFlipped.sourceInstanceId`);
/// the App turns the events of each update into <see cref="CardMomentPresentation"/>s.
/// </summary>
public static class CardMomentTests
{
    private static CardDefinition Mon(string name, int hp, params AttackDefinition[] attacks) => new()
    {
        Id = name, Name = name, CardType = CardType.Pokemon,
        Pokemon = new PokemonDefinition { Hp = hp, Stage = PokemonStage.Basic, Types = new() { "colorless" }, Attacks = attacks.ToList(), RetreatCost = 0 },
    };
    private static AttackDefinition Free(string id, int? damage, params EffectData[] effects) => new() { Id = id, Cost = new(), Damage = damage, Effects = effects.ToList() };

    private static World Ready(Action<World> setup)
    {
        var w = new World(db =>
        {
            LoadRealCards(db);
            db.Add(Mon("MomentHitter", 300, Free("hit", 50)));
            db.Add(Mon("MomentFlipper", 300, Free("flip", 10, E("FlipCoins", coins: 3, onHeads: [E("Damage", "defendingActive", amount: 10)]))));
            db.Add(Mon("MomentFrail", 40));
            db.Add(Mon("MomentSturdy", 120));
        });
        setup(w);
        for (int i = 0; i < 4; i++) { Real(w, "p1", "t:MomentSturdy", "deck"); Real(w, "p2", "t:MomentSturdy", "deck"); }
        w.Engine.RebaselineInvariants(); w.S.ActivePlayerId = "p1"; w.S.Phase = TurnPhase.Action;
        return w;
    }

    private static List<T> Events<T>(World w, int from) where T : GameEventData => w.Events.GetLog().Skip(from).Select(e => e.Data).OfType<T>().ToList();

    private static MatchHistory HistoryOf(params GameEventData[] events)
    {
        var cards = new CardDatabase().Add(World.Mon("Visible", "fire", 80));
        var bus = new EventBus();
        foreach (var e in events) bus.Emit(e);
        var history = new MatchHistory(cards, CultureInfo.GetCultureInfo("en"));
        history.Add(new SeatUpdate(View(), bus.GetLogFor("A"), bus.Count, null), 1);
        return history;
    }

    private static GameView View() => new("history", "A", GameStatus.InProgress, TurnPhase.Action, 2, "A", null, null, ["A", "B"], null,
        new Dictionary<string, PlayerView>
        {
            ["A"] = new("A", [EnergyType.Fire], 0, null, [], [], 0, 10, [], [], null, true, []),
            ["B"] = new("B", [EnergyType.Water], 0, null, [], [], 1, 10, [], [], null, true, []),
        }, null);

    public static IEnumerable<(string, Action)> All()
    {
        yield return ("a hit reports the Pokemon's HP before and after it: 50 on a 120 HP Pokemon goes 120 -> 70", () =>
        {
            var w = Ready(w => { Real(w, "p1", "t:MomentHitter", "active"); Real(w, "p2", "t:MomentSturdy", "active"); });
            int from = w.Events.Count;
            w.Engine.Act(new AttackAction("p1", "hit"));
            var hit = Events<DamageApplied>(w, from).Single();
            Check.Eq(50, hit.Amount); Check.Eq(120, hit.HpBefore!.Value); Check.Eq(70, hit.HpAfter!.Value);
            var payload = w.Events.GetLog().Skip(from).First(e => e.Type == nameof(DamageApplied)).Payload;
            Check.Eq(120, Convert.ToInt32(payload["hpBefore"])); Check.Eq(70, Convert.ToInt32(payload["hpAfter"]));
        });

        yield return ("a Knocking Out hit ends at 0 HP, and the Knockout says it was the Active, went to the discard pile, and which cards it was", () =>
        {
            CardInstance foe = null!;
            var w = Ready(w => { Real(w, "p1", "t:MomentHitter", "active"); foe = Real(w, "p2", "t:MomentFrail", "active"); Real(w, "p2", "t:MomentSturdy", "bench"); });
            int from = w.Events.Count;
            w.Engine.Act(new AttackAction("p1", "hit"));
            var hit = Events<DamageApplied>(w, from).Single();
            Check.Eq(40, hit.HpBefore!.Value); Check.Eq(0, hit.HpAfter!.Value);
            var ko = Events<PokemonKnockedOut>(w, from).Single();
            Check.Eq(foe.InstanceId, ko.InstanceId); Check.Eq("active", ko.Spot!); Check.Eq("discard", ko.Destination!);
            Check.Seq(new[] { foe.InstanceId }, ko.CardIds!);
            Check.True(w.P2.Discard.Any(c => c.InstanceId == foe.InstanceId), "the card is in the discard pile");
        });

        yield return ("a Benched Pokemon Knocked Out names its Bench slot, counted from 1, gaps included", () =>
        {
            CardInstance second = null!;
            var w = Ready(w =>
            {
                Real(w, "p1", "t:MomentHitter", "active"); Real(w, "p2", "t:MomentSturdy", "active");
                Real(w, "p2", "t:MomentSturdy", "bench"); second = Real(w, "p2", "t:MomentFrail", "bench");
            });
            w.P2.Bench.RemoveAt(0); // slot 0 is now a gap: the Frail one stays in slot 1
            w.Engine.RebaselineInvariants();
            int from = w.Events.Count;
            ((PocketEngine.Engine.IEffectHost)w.Engine).ApplyDamage("p2", second.InstanceId, 100, null, false, ModelReason.Other, 0);
            Check.Eq("bench 2", Events<PokemonKnockedOut>(w, from).Single().Spot!);
        });

        yield return ("coins flipped by an attack name the attacking Pokemon as their source", () =>
        {
            CardInstance flipper = null!;
            var w = Ready(w => { flipper = Real(w, "p1", "t:MomentFlipper", "active"); Real(w, "p2", "t:MomentSturdy", "active"); });
            int from = w.Events.Count;
            w.Engine.Act(new AttackAction("p1", "flip"));
            var coins = Events<CoinsFlipped>(w, from).Single();
            Check.Eq(flipper.InstanceId, coins.SourceInstanceId!); Check.Eq(3, coins.Coins);
        });

        yield return ("the App turns an update's hits, heals, Knockouts and coins into card moments, in event order", () =>
        {
            var moments = HistoryOf(
                new AttackDeclared("A", "hit", "att"),
                new CoinsFlipped("A", 2, 1, new List<bool> { true, false }, SourceInstanceId: "att"),
                new DamageApplied("B", "def", 60, "att", ModelReason.Attack, WeaknessBonus: 20, HpBefore: 60, HpAfter: 0),
                new PokemonKnockedOut("B", "def", "t:Visible", Spot: "bench 3", Destination: "hand", CardIds: ["def"]),
                new DamageHealed("A", "att", 20),
                new ConfusionCheck("A", false)).Snapshot().Moments;
            Check.Seq(new[] { CardMomentKind.Coins, CardMomentKind.Hit, CardMomentKind.Knockout, CardMomentKind.Heal, CardMomentKind.Coins }, moments.Select(m => m.Kind));
            Check.Seq(new[] { true, false }, moments[0].Coins); Check.Eq("att", moments[0].InstanceId!);
            Check.Eq(60, moments[1].Amount); Check.Eq(60, moments[1].HpBefore!.Value); Check.Eq(0, moments[1].HpAfter!.Value); Check.Eq(20, moments[1].WeaknessBonus!.Value);
            Check.Eq(3, moments[2].BenchNumber!.Value); Check.Eq(KnockoutDestination.Hand, moments[2].Destination!.Value); Check.Eq("t:Visible", moments[2].DefinitionKey!);
            Check.Eq(20, moments[3].Amount);
            Check.Eq("att", moments[4].InstanceId!); Check.Seq(new[] { false }, moments[4].Coins);
        });

        yield return ("recovery coins are shown on the Pokemon they are flipped for, with the condition and whether it ended, and the Battle Log says heads or tails in both languages", () =>
        {
            GameEventData[] events =
            [
                new PokemonPlayed("A", "mine", "t:Visible"), new PokemonPlayed("B", "theirs", "t:Visible"),
                new RecoveryCoinsFlipped("A", "mine", "burned", [true], true),
                new RecoveryCoinsFlipped("B", "theirs", "asleep", [false], false),
                new RecoveryCoinsFlipped("B", "theirs", "asleep", [true, false], false),
            ];
            var shown = HistoryOf(events).Snapshot();
            Check.Seq(new[] { "mine", "theirs", "theirs" }, shown.Moments.Select(m => m.InstanceId!)); Check.True(shown.Moments.All(m => m.Kind == CardMomentKind.Coins));
            Check.Eq(PocketEngine.Presentation.StatusCondition.Burned, shown.Moments[0].RecoveryFrom!.Value); Check.True(shown.Moments[0].Recovered); Check.Seq(new[] { true }, shown.Moments[0].Coins);
            Check.Eq(PocketEngine.Presentation.StatusCondition.Asleep, shown.Moments[2].RecoveryFrom!.Value); Check.False(shown.Moments[2].Recovered); Check.Seq(new[] { true, false }, shown.Moments[2].Coins);
            Check.Seq(new[] { "mine", "theirs", "theirs" }, shown.Table.Where(e => e.Kind == TableEventKind.Coins).Select(e => e.CardId!));
            Check.Seq(new[] { "A flipped heads for Visible, which was Burned.", "B flipped tails for Visible, which is still Asleep.", "B flipped 1 heads and 1 tails for Visible, which was Asleep." }, shown.History.TakeLast(3));
            Check.True(shown.Rows.TakeLast(3).All(r => r.Kind == MatchCueKind.Coin));
            var spanish = MatchHistory.Localize(shown, new EnglishTextResolver(CultureInfo.GetCultureInfo("es")));
            Check.Seq(new[] { "A sacó cara por Visible, que estaba Quemado.", "B sacó cruz por Visible, que sigue Dormido.", "B lanzó monedas por Visible, que estaba Dormido: caras 1, cruces 1." }, spanish.History.TakeLast(3));
        });

        yield return ("a Pokemon that avoids the Knockout shows the HP it was left with; an Active Knockout has no Bench number", () =>
        {
            var moments = HistoryOf(
                new DamageApplied("B", "def", 90, "att", ModelReason.Attack, HpBefore: 80, HpAfter: 0),
                new KnockoutAvoided("B", "def", 10),
                new PokemonKnockedOut("B", "other", "t:Visible", Spot: "active", Destination: "discard")).Snapshot().Moments;
            Check.Eq(10, moments[0].HpAfter!.Value);
            Check.True(moments[1].BenchNumber == null); Check.Eq(KnockoutDestination.Discard, moments[1].Destination!.Value);
        });

        yield return ("an update's moments are its own: the next update starts with none", () =>
        {
            var history = HistoryOf(new DamageApplied("B", "def", 10, null, ModelReason.Poison, HpBefore: 50, HpAfter: 40));
            Check.Eq(1, history.Snapshot().Moments.Length);
            var bus = new EventBus();
            bus.Emit(new DamageApplied("B", "def", 10, null, ModelReason.Poison));
            bus.Emit(new TurnEnded("A"));
            history.Add(new SeatUpdate(View(), bus.GetLogFor("A").Skip(1).Select(e => new GameEvent { Type = e.Type, Payload = e.Payload, Data = e.Data, Seq = e.Seq + 100 }).ToList(), bus.Count + 100, null), 2);
            Check.Eq(0, history.Snapshot().Moments.Length);
        });

        yield return ("the projector gives a Knocked Out Pokemon's moment its printed card, at 0 HP, in the projection's language", () =>
        {
            var cards = new CardDatabase().Add(World.Mon("Visible", "fire", 80));
            var history = new MatchHistory(cards, CultureInfo.GetCultureInfo("en"));
            var bus = new EventBus();
            bus.Emit(new PokemonKnockedOut("B", "def", "t:Visible", Spot: "active", Destination: "discard"));
            var update = new SeatUpdate(View(), bus.GetLogFor("A"), bus.Count, null);
            history.Add(update, 1);
            var frame = new BattlefieldProjector(cards, 3).Project(update, history.Snapshot(), 1);
            var card = frame.Events.Moments.Single().Card!;
            Check.Eq("def", card.InstanceId); Check.Eq(80, card.MaxHp!.Value); Check.Eq(80, card.Damage);
        });
    }
}
