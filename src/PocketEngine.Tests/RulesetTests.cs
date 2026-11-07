using System.Text.Json.Nodes;
using PocketEngine.Actions;
using PocketEngine.Effects;
using PocketEngine.Engine;
using PocketEngine.Model;
using static PocketEngine.Tests.ReviewedCardTests;
using static PocketEngine.Tests.World;

namespace PocketEngine.Tests;

/// <summary>The ruleset file is a contract: every rule in it is either played by the engine or refused at load - none is accepted and ignored.</summary>
public static class RulesetTests
{
    private static string Path_() => System.IO.Path.Combine(RepoRoot(), "data", "rulesets", "pocket-v1.json");

    private static string Temp(Action<JsonNode> edit)
    {
        var root = JsonNode.Parse(File.ReadAllText(Path_()))!;
        edit(root);
        var path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"ruleset-{Guid.NewGuid():N}.json");
        File.WriteAllText(path, root.ToJsonString());
        return path;
    }

    private static World Mons(Action<Ruleset>? rules = null)
    {
        var w = new World(rules: rules);
        w.Put("p1", "Fire", "active"); w.Put("p1", "Water", "bench"); w.Put("p1", "Grass", "bench"); w.Put("p1", "Big", "bench");
        w.Put("p2", "Fire", "active");
        w.Engine.RebaselineInvariants();
        return w;
    }

    public static IEnumerable<(string Name, Action Body)> All()
    {
        yield return ("Ruleset: the shipped ruleset has nothing wrong with it", () => Check.Seq(new List<string>(), Ruleset.LoadFromFile(Path_()).Validate()));

        yield return ("Ruleset: rules the engine does not play are refused at load, each with a reason", () =>
        {
            var edits = new (string Name, Action<JsonNode> Edit)[]
            {
                ("energyPerTurn", r => r["turn"]!["energyPerTurn"] = 0), ("resistance", r => r["resistance"]!["enabled"] = true),
                ("weakness mode", r => r["weakness"]!["defaultMode"] = "multiplier"), ("promote", r => r["win"]!["noPokemonToPromoteIsLoss"] = false),
                ("points", r => r["win"]!["pointsToWin"] = 0),
                ("hand", r => r["deck"]!["startingHandSize"] = 99), ("chance", r => r["statusConditions"]!["recoveryCoinChance"] = 1.5), ("always heads (until-tails would never end)", r => r["coin"] = new JsonObject { ["headsChance"] = 1.0 }),
            };
            foreach (var (name, edit) in edits)
            {
                var path = Temp(edit);
                try { var e = Check.Throws<InvalidDataException>(() => Ruleset.LoadFromFile(path)); Check.True(e.Message.Contains("not valid"), name + ": " + e.Message); }
                finally { File.Delete(path); }
            }
        });

        yield return ("Ruleset: the removed vocabulary fields (turn.phases, statusConditions.list) are refused as unknown, and the ruleset's identity is what it was before they went", () =>
        {
            foreach (var edit in new Action<JsonNode>[] { r => r["turn"]!["phases"] = new JsonArray("draw", "action", "attack"), r => r["statusConditions"]!["list"] = new JsonArray("asleep") })
            {
                var path = Temp(edit);
                try { Check.Throws<InvalidDataException>(() => Ruleset.LoadFromFile(path)); } finally { File.Delete(path); }
            }
            Check.Eq("e73a9b1e296cf20f2ed7d8534eb817ec86fb8b3feecede50bfb37a85b057e286", Ruleset.LoadFromFile(Path_()).Identity.Hash);
        });

        yield return ("Ruleset: turn.maxTurns must be at least 1, is part of the identity once set, and pocket-v2 is pocket-v1 plus a limit of 30, a hand limit and a rental ruling", () =>
        {
            foreach (var bad in new[] { 0, -5 })
            {
                var path = Temp(r => r["turn"]!["maxTurns"] = bad);
                try { Check.Throws<InvalidDataException>(() => Ruleset.LoadFromFile(path)); } finally { File.Delete(path); }
            }
            var v1 = Ruleset.LoadFromFile(Path_());
            Check.True(v1.Turn.MaxTurns == null, "pocket-v1 has no turn limit (its hash is pinned: saves were written under it)");
            var v2 = Ruleset.LoadFromFile(System.IO.Path.Combine(RepoRoot(), "data", "rulesets", "pocket-v2.json"));
            Check.Eq(30, v2.Turn.MaxTurns ?? 0);
            Check.True(v2.Identity.Hash != v1.Identity.Hash && v2.Identity.Id == "pocket-v2", "the limit is a rule, so it is part of the identity");
            Check.True(v2.Hand is { MaxSize: 10, DrawAtLimit: "stop" } && v2.Rental is { HandToDeck: "deck" }, "pocket-v2 states the hand limit and the rental ruling explicitly");
            v2.Turn.MaxTurns = null; v2.Hand = null; v2.Rental = null; v2.RulesetId = "pocket-v1";
            Check.Eq(v1.Identity.Hash, v2.Identity.Hash, "v2 differs from v1 in the turn limit, the hand limit and the rental ruling alone");
        });

        yield return ("Ruleset: a misspelt or unknown rule is an error, not a silent default", () =>
        {
            var path = Temp(r => r["turn"]!["retreatPerTurn"] = 2);
            try { Check.Throws<InvalidDataException>(() => Ruleset.LoadFromFile(path)); } finally { File.Delete(path); }
        });

        yield return ("Energy per turn: the Zone makes that many Energy a turn and a player attaches up to that many, never more, and the count resets each turn", () =>
        {
            var w = Mons(r => r.Turn.EnergyPerTurn = 2);
            w.Engine.Act(new EndTurnAction("p1"));
            Check.Eq("p2", w.S.ActivePlayerId);
            Check.True(w.P2.NextEnergy != null && w.P2.QueuedEnergy.Count == 1, "two Energy this turn: one ready, one queued");
            Check.Eq(2, ((List<string>)w.Log("TurnStarted").Last().Payload["extraEnergyGenerated"]!).Count + 1);
            for (int i = 0; i < 2; i++)
            {
                Check.True(w.Engine.GenerateLegalActions(w.S, "p2").OfType<AttachEnergyAction>().Any(), "attach " + (i + 1) + " is offered");
                w.Engine.Act(new AttachEnergyAction("p2", w.P2.Active!.InstanceId));
            }
            Check.Eq(2, w.P2.EnergyAttachedThisTurn);
            Check.True(w.P2.NextEnergy == null && w.P2.QueuedEnergy.Count == 0);
            Check.False(w.Engine.GenerateLegalActions(w.S, "p2").OfType<AttachEnergyAction>().Any());
            Check.Throws<RuleViolation>(() => w.Engine.Act(new AttachEnergyAction("p2", w.P2.Active!.InstanceId)));
            Check.Eq(2, w.P2.Active!.AttachedEnergy.Count);
        });

        yield return ("Energy per turn: the default of one leaves the turn-start event exactly as it was (no extra Energy key) and offers one attach", () =>
        {
            var w = Mons();
            w.Engine.Act(new EndTurnAction("p1"));
            Check.True(!w.Log("TurnStarted").Last().Payload.ContainsKey("extraEnergyGenerated"));
            Check.Eq(0, w.P2.QueuedEnergy.Count);
            w.Engine.Act(new AttachEnergyAction("p2", w.P2.Active!.InstanceId));
            Check.False(w.Engine.GenerateLegalActions(w.S, "p2").OfType<AttachEnergyAction>().Any());
        });

        yield return ("Energy per turn: a save written before the counter (a bool) loads, reading true as one Energy attached", () =>
        {
            var p = new PlayerState("p1", new() { "fire" });
            p.HasAttachedEnergyThisTurn = true; Check.Eq(1, p.EnergyAttachedThisTurn);
            p.HasAttachedEnergyThisTurn = false; Check.Eq(0, p.EnergyAttachedThisTurn);
        });

        yield return ("Tools per Pokemon: one by default - a second Tool has nowhere to go and is not offered; a ruleset that allows two takes two, never three", () =>
        {
            CardDefinition Cape(string n) => new() { Id = n, Name = n, CardType = CardType.Trainer, Trainer = new TrainerDefinition { Kind = TrainerKind.Tool, Effects = new() } };
            foreach (var (limit, expected) in new[] { (1, 1), (2, 2) })
            {
                var w = new World(db => { db.Add(Cape("CapeA")); db.Add(Cape("CapeB")); db.Add(Cape("CapeC")); }, rules: limit == 2 ? r => r.Board.ToolsPerPokemon = 2 : null);
                var host = w.Put("p1", "Fire", "active"); w.Put("p2", "Fire", "active");
                foreach (var n in new[] { "CapeA", "CapeB", "CapeC" }) w.Put("p1", n, "hand");
                w.Engine.RebaselineInvariants();
                int played = 0;
                while (true)
                {
                    var offer = w.Engine.GenerateLegalActions(w.S, "p1").OfType<PlayTrainerAction>().FirstOrDefault();
                    if (offer == null) break;
                    w.Engine.Act(offer);
                    if (w.S.PendingChoice != null) w.Engine.Act(new SubmitChoiceAction("p1", ChoiceResponse.ForInstance(w.S.PendingChoice!.ContextId, w.S.PendingChoice.Options[0])));
                    played++;
                }
                Check.Eq(expected, played, $"limit {limit}: Tools played");
                Check.Eq(expected, host.AttachedTools.Count);
                Check.Throws<RuleViolation>(() => w.Engine.Act(new PlayTrainerAction("p1", w.P1.Hand[0].InstanceId)));
            }
        });

        yield return ("Tools per Pokemon: the ruleset hash is unchanged while the field is unset, and changes when it is set", () =>
        {
            var baseline = Ruleset.LoadFromFile(Path_()).Identity.Hash;
            Check.Eq("e73a9b1e296cf20f2ed7d8534eb817ec86fb8b3feecede50bfb37a85b057e286", baseline);
            var r = Ruleset.LoadFromFile(Path_()); r.Board.ToolsPerPokemon = 2; Check.True(r.Identity.Hash != baseline);
            var c = Ruleset.LoadFromFile(Path_()); c.Coin = new CoinConfig { HeadsChance = 0.5 }; Check.True(c.Identity.Hash != baseline, "a coin block is part of the identity once present");
            var bad = Ruleset.LoadFromFile(Path_()); bad.Coin = new CoinConfig { HeadsChance = 1.5 };
            Check.True(bad.Validate().Any(m => m.Contains("coin.headsChance")));
        });

        yield return ("Coin odds: the ruleset's heads chance is the odds of every coin an attack flips (all heads at 1, all tails at 0)", () =>
        {
            foreach (var (chance, wantHeads) in new[] { (1.0, 20), (0.0, 0) })
            {
                var flip = new AttackDefinition { Id = "flip", Cost = new(), Damage = 0, Effects = new() { new EffectData { Type = "FlipCoins", Coins = NumberOrKeyword.OfNumber(20) } } };
                var w = new World(db => db.Add(Mon("Flipper", "fire", 100, new() { flip })), rng: new PocketEngine.Util.Rng(5), rules: r => r.Coin = new CoinConfig { HeadsChance = chance });
                w.Put("p1", "Flipper", "active"); w.Put("p2", "Fire", "active");
                w.Engine.Act(new AttackAction("p1", "flip"));
                Check.Eq(wantHeads, ((List<bool>)w.Log("CoinsFlipped").Last().Payload["results"]!).Count(h => h), $"heads at chance {chance}");
            }
        });

        yield return ("Retreats per turn: the limit is the ruleset's - one by default, a second is refused and not offered", () =>
        {
            var w = Mons();
            w.Engine.Act(new RetreatAction("p1", w.P1.Bench[0].InstanceId, Array.Empty<string>()));
            Check.False(w.Engine.GenerateLegalActions(w.S, "p1").OfType<RetreatAction>().Any());
            Check.Throws<RuleViolation>(() => w.Engine.Act(new RetreatAction("p1", w.P1.Bench[0].InstanceId, Array.Empty<string>())));
            Check.Eq(1, w.P1.RetreatsThisTurn);
        });

        yield return ("Retreats per turn: a ruleset that allows two lets a player retreat twice, never a third time, and the count resets each turn", () =>
        {
            var w = Mons(r => r.Turn.RetreatsPerTurn = 2);
            w.Engine.Act(new RetreatAction("p1", w.P1.Bench[0].InstanceId, Array.Empty<string>()));
            Check.True(w.Engine.GenerateLegalActions(w.S, "p1").OfType<RetreatAction>().Any(), "still offered");
            w.Engine.Act(new RetreatAction("p1", w.P1.Bench[0].InstanceId, Array.Empty<string>()));
            Check.False(w.Engine.GenerateLegalActions(w.S, "p1").OfType<RetreatAction>().Any());
            Check.Throws<RuleViolation>(() => w.Engine.Act(new RetreatAction("p1", w.P1.Bench[0].InstanceId, Array.Empty<string>())));
            w.Engine.Act(new EndTurnAction("p1")); w.Engine.Act(new EndTurnAction("p2"));
            Check.Eq(0, w.P1.RetreatsThisTurn);
        });

        yield return ("Retreats per turn: a ruleset that allows none offers and admits no retreat", () =>
        {
            var w = Mons(r => r.Turn.RetreatsPerTurn = 0);
            Check.False(w.Engine.GenerateLegalActions(w.S, "p1").OfType<RetreatAction>().Any());
            Check.Throws<RuleViolation>(() => w.Engine.Act(new RetreatAction("p1", w.P1.Bench[0].InstanceId, Array.Empty<string>())));
        });

        yield return ("Retreats per turn: a save written with the old 'hasRetreatedThisTurn' flag still reads as one retreat", () =>
        {
            var p = new PlayerState("p", new List<string>());
            p.HasRetreatedThisTurn = true; Check.Eq(1, p.RetreatsThisTurn);
            p.RetreatsThisTurn = 2; p.HasRetreatedThisTurn = true; Check.Eq(2, p.RetreatsThisTurn, "the flag does not shrink a real count");
            p.HasRetreatedThisTurn = false; Check.Eq(0, p.RetreatsThisTurn);
        });

        yield return ("Empty deck: attempting to draw from one loses only when the ruleset says so (millingIsLoss, or its older alias drawingFromEmptyDeckIsLoss)", () =>
        {
            var setters = new Action<Ruleset, bool>[] { (r, v) => r.Win.MillingIsLoss = v, (r, v) => r.Win.DrawingFromEmptyDeckIsLoss = v };
            foreach (var set in setters)
                foreach (var loses in new[] { false, true })
                {
                    var w = Mons(r => set(r, loses));
                    w.P2.Deck.Clear(); w.Engine.RebaselineInvariants();
                    w.Engine.Act(new EndTurnAction("p1")); // p2's turn starts with a draw from an empty deck
                    if (loses) { Check.Eq(GameStatus.Finished, w.S.Status); Check.Eq("p1", w.S.WinnerId); Check.Eq(WinReason.DeckEmpty, w.S.WinReason); Check.Eq(0, w.Engine.CheckInvariants().Count); }
                    else { Check.Eq(GameStatus.InProgress, w.S.Status); Check.Eq("p2", w.S.ActivePlayerId); }
                }
        });

        yield return ("Empty deck: drawing the LAST card is not a loss - only the attempt to draw from nothing is", () =>
        {
            var w = Mons(r => r.Win.MillingIsLoss = true);
            var last = w.P2.Deck[0]; w.P2.Deck.Clear(); w.P2.Deck.Add(last); w.Engine.RebaselineInvariants();
            w.Engine.Act(new EndTurnAction("p1"));
            Check.Eq(GameStatus.InProgress, w.S.Status); Check.Eq(0, w.P2.Deck.Count);
        });

        yield return ("WouldAdmit: says yes to a legal action and why not to an illegal one, and touches nothing", () =>
        {
            var w = Mons();
            var before = w.Engine.Save();
            Check.True(w.Engine.WouldAdmit(new EndTurnAction("p1"), out var none)); Check.True(none == null);
            Check.False(w.Engine.WouldAdmit(new EndTurnAction("p2"), out var why)); Check.True(why!.Contains("turn"), why);
            Check.False(w.Engine.WouldAdmit(new AttackAction("p1", "no-such-attack"), out _));
            Check.Eq(before, w.Engine.Save(), "asking changed the game");
        });
    }
}
