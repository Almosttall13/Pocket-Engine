using PocketEngine.Actions;
using PocketEngine.Engine;
using PocketEngine.Model;
using static PocketEngine.Tests.ReviewedCardTests;
using static PocketEngine.Tests.TestRunner;

namespace PocketEngine.Tests;

/// <summary>Electric Generator (G8): "Flip a coin. If heads, take a [L] Energy from your Energy Zone and attach it to 1 of your Benched [L] Pokemon."</summary>
public static class TrainerGeneratorTests
{
    private static readonly string[] Generators = { "B2a:B2a-086", "B4B:B4B-199", "B4B:B4B-365" };

    private static CardDefinition Mon(string name, string type, int hp = 100) => new()
    {
        Id = name, Name = name, CardType = CardType.Pokemon,
        Pokemon = new PokemonDefinition { Hp = hp, Stage = PokemonStage.Basic, Types = new() { type }, Attacks = new(), RetreatCost = 0 },
    };

    private static World Ready(Action<World> setup)
    {
        var w = new World(db => { LoadRealCards(db); foreach (var m in new[] { Mon("Dummy", "colorless", 1000), Mon("Sparky", "lightning"), Mon("Zappy", "lightning"), Mon("Leafy", "grass"), Mon("Large", "colorless") }) db.Add(m); });
        setup(w);
        for (int i = 0; i < 4; i++) { Real(w, "p1", "t:Dummy", "deck"); Real(w, "p2", "t:Dummy", "deck"); }
        w.Engine.RebaselineInvariants(); w.S.ActivePlayerId = "p1"; w.S.Phase = TurnPhase.Action;
        return w;
    }

    private static CardInstance Play(World w, string player, string key)
    {
        var card = Real(w, player, key, "hand"); w.Engine.RebaselineInvariants();
        w.Engine.Act(new PlayTrainerAction(player, card.InstanceId, null));
        return card;
    }

    private static void Answer(World w, string player, CardInstance chosen) =>
        w.Engine.Act(new SubmitChoiceAction(player, ChoiceResponse.ForInstance(w.S.PendingChoice!.ContextId, chosen.InstanceId)));

    public static IEnumerable<(string, Action)> All()
    {
        foreach (var key in Generators)
            foreach (var (name, run) in ForPrint(key))
                yield return ($"{key} {name}", run);
    }

    private static IEnumerable<(string, Action)> ForPrint(string Generator)
    {
        yield return ("Electric Generator: heads with ONE Benched [L] Pokemon attaches a [L] Energy from the Energy Zone to it, no question; the Item is discarded", () =>
        {
            CardInstance sparky = null!, active = null!;
            var w = Ready(w => { active = Real(w, "p1", "t:Large", "active"); sparky = Real(w, "p1", "t:Sparky", "bench"); Real(w, "p2", "t:Large", "active"); });
            int hand = w.P1.Hand.Count, discard = w.P1.EnergyDiscard.Count; w.Rng.Coins.Enqueue(true);
            var card = Play(w, "p1", Generator);
            Check.Eq(null, w.S.PendingChoice); Check.Seq(new[] { "lightning" }, sparky.AttachedEnergy); Check.Eq(0, active.AttachedEnergy.Count);
            Check.Eq(hand, w.P1.Hand.Count, "the Energy came from the Energy Zone, not from the hand (the Item left it)"); Check.Eq(discard, w.P1.EnergyDiscard.Count);
            Check.True(w.P1.Discard.Any(c => c.InstanceId == card.InstanceId), "the Item is discarded"); Check.Eq(1, w.Log("CoinsFlipped").Count(), "one coin");
        });
        yield return ("Electric Generator: heads with several Benched [L] Pokemon asks AFTER the flip which one; the Item is discarded only once it is answered", () =>
        {
            CardInstance sparky = null!, zappy = null!, leafy = null!, active = null!;
            var w = Ready(w => { active = Real(w, "p1", "t:Sparky", "active"); sparky = Real(w, "p1", "t:Sparky", "bench"); zappy = Real(w, "p1", "t:Zappy", "bench"); leafy = Real(w, "p1", "t:Leafy", "bench"); Real(w, "p2", "t:Large", "active"); });
            w.Rng.Coins.Enqueue(true); var card = Play(w, "p1", Generator);
            var pc = w.S.PendingChoice!; Check.Eq("p1", pc.PlayerId);
            Check.Eq(1, w.Log("CoinsFlipped").Count(), "the coin is already flipped when the question is on screen");
            Check.Seq(new[] { "pokemon:" + sparky.InstanceId, "pokemon:" + zappy.InstanceId }.OrderBy(x => x), pc.Candidates.Select(c => c.Id).OrderBy(x => x), "only Benched [L] Pokemon: not the Active [L], not the Benched [G]");
            Check.False(w.P1.Discard.Any(c => c.InstanceId == card.InstanceId), "still being played");
            Check.Throws<RuleViolation>(() => Answer(w, "p1", active));
            Check.Throws<RuleViolation>(() => Answer(w, "p2", zappy));
            Check.Eq(pc.ContextId, w.S.PendingChoice!.ContextId, "invalid answers preserve the question");
            Answer(w, "p1", zappy);
            Check.Seq(new[] { "lightning" }, zappy.AttachedEnergy); Check.Eq(0, sparky.AttachedEnergy.Count + leafy.AttachedEnergy.Count + active.AttachedEnergy.Count, "nobody else got one");
            Check.Eq(null, w.S.PendingChoice); Check.True(w.P1.Discard.Any(c => c.InstanceId == card.InstanceId)); Check.Eq(1, w.Log("CoinsFlipped").Count(), "no second flip");
        });
        yield return ("Electric Generator: tails attaches nothing and asks nothing, whatever is on the Bench; the Item is still discarded", () =>
        {
            CardInstance sparky = null!, zappy = null!;
            var w = Ready(w => { Real(w, "p1", "t:Large", "active"); sparky = Real(w, "p1", "t:Sparky", "bench"); zappy = Real(w, "p1", "t:Zappy", "bench"); Real(w, "p2", "t:Large", "active"); });
            w.Rng.Coins.Enqueue(false); var card = Play(w, "p1", Generator);
            Check.Eq(null, w.S.PendingChoice); Check.Eq(0, sparky.AttachedEnergy.Count + zappy.AttachedEnergy.Count); Check.True(w.P1.Discard.Any(c => c.InstanceId == card.InstanceId)); Check.Eq(1, w.Log("CoinsFlipped").Count());
        });
        yield return ("Electric Generator: with no Benched [L] Pokemon it cannot be played (owner's ruling) - the coin is not flipped and the card stays in the hand", () =>
        {
            var w = Ready(w => { Real(w, "p1", "t:Sparky", "active"); Real(w, "p1", "t:Leafy", "bench"); Real(w, "p2", "t:Large", "active"); });
            var card = Real(w, "p1", Generator, "hand"); w.Engine.RebaselineInvariants(); w.Rng.Coins.Enqueue(true);
            Check.Throws<RuleViolation>(() => w.Engine.Act(new PlayTrainerAction("p1", card.InstanceId, null)));
            Check.Eq(0, w.Log("CoinsFlipped").Count()); Check.True(w.P1.Hand.Any(c => c.InstanceId == card.InstanceId));
        });
        yield return ("Electric Generator: a game saved while the question is open, loaded and answered, ends exactly as one that never paused (the flip is not repeated)", () =>
        {
            CardInstance zappy = null!;
            var w = Ready(w => { Real(w, "p1", "t:Large", "active"); Real(w, "p1", "t:Sparky", "bench"); zappy = Real(w, "p1", "t:Zappy", "bench"); Real(w, "p2", "t:Large", "active"); });
            w.Rng.Coins.Enqueue(true); Play(w, "p1", Generator);
            string saved = w.Engine.Save(); Answer(w, "p1", zappy); string direct = w.Engine.Save(); int flips = w.Log("CoinsFlipped").Count();
            w.Engine.Load(saved); Check.True(w.S.PendingChoice != null, "the loaded game asks the same question"); Answer(w, "p1", zappy);
            Check.Eq(direct, w.Engine.Save(), "the same game"); Check.Eq(flips, w.Log("CoinsFlipped").Count(), "no extra coin");
        });
    }
}
