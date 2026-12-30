using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using PocketEngine.Actions;
using PocketEngine.Engine;
using PocketEngine.Events;
using PocketEngine.Model;
using PocketEngine.Targeting;
using static PocketEngine.Tests.ReviewedCardTests;
using static PocketEngine.Tests.TestRunner;

namespace PocketEngine.Tests;

/// <summary>
/// Every card of <see cref="MissingVariantCards.Ids"/> (the other prints of Pokemon the game already has) played as its REAL file, one test per attack and Ability.
/// The expectation comes from the PRINTED text in data/reference/cards.json, not from the card file: each text matches exactly one row of <see cref="Rows"/>, the row reads the numbers, types and
/// Special Conditions out of the text, plays the case(s) the text distinguishes, and says what changed. <see cref="Table.Expect"/> then checks the WHOLE board, so anything the text does not say fails too.
/// </summary>
public static class PrintedTextCardTests
{
    /// <summary>One attack or Ability of one card, with its printed text (Energy symbols as [G]) and damage from the reference.</summary>
    internal sealed record Element(CardDefinition Card, bool Ability, string Id, string Text, int Damage, IReadOnlyList<string> Cost)
    {
        public string Key => Card.Key;
    }

    // ------------------------------------------------------------------ the board

    private const string Dummy = "t:Dummy";
    private static readonly string[] Conditions = { "Asleep", "Burned", "Confused", "Paralyzed", "Poisoned" };

    /// <summary>
    /// The card in the Active Spot (`me`) with exactly the Energy the attack costs, two Dummies on its Bench (`a`, `b`), and a Dummy (`foe`) in front of two more (`fa`, `fb`). A Dummy is a Basic
    /// Colorless Pokemon with 2000 HP, no Weakness, Retreat Cost 1 and a free attack "bash" for 100. p1 is to act on turn 5. `coins` is H and T in order; after them every flip is tails.
    /// </summary>
    internal sealed class Table
    {
        public readonly World W; public readonly Element E;
        public readonly CardInstance Me, A, B, Foe, Fa, Fb;
        private readonly List<GameEventData> _seen = new();
        private Dictionary<string, string>? _before;

        public Table(Element e, string coins = "", string zone = "active", params string[] extra)
        {
            E = e;
            W = NewWorld(db =>
            {
                db.Add(Mon("Dummy", "colorless", 2000)); db.Add(Mon("Heavy", "colorless", 2000, retreat: 3)); db.Add(Mon("Dummy ex", "colorless", 2000, points: 2));
                foreach (var t in new[] { "grass", "fire", "water", "lightning", "psychic", "fighting", "darkness", "metal" }) db.Add(Mon("Dummy " + t, t, 2000));
                db.Add(Mon("Stage1", "colorless", 2000, PokemonStage.Stage1, "Dummy"));
                db.Add(Mon("Stage2", "colorless", 2000, PokemonStage.Stage2, "Stage1"));
                db.Add(Mon("Next", "colorless", 2000, e.Card.Pokemon!.Stage == PokemonStage.Basic ? PokemonStage.Stage1 : PokemonStage.Stage2, e.Card.Name));
                db.Add(World.Mon("Stinger", "colorless", 2000, new() { Hit("bash", 100, new EffectData { Type = "ApplyStatus", Target = EffectTarget.OfKeyword("activeOpponent"), Status = StatusCondition.Poisoned }) }));
                foreach (var n in new[] { "Magmortar", "Zangoose", "Silcoon", "Cascoon" }) db.Add(Mon(n, "colorless", 2000, PokemonStage.Stage1, "Dummy"));
                db.Add(World.TrainerCard("Gadget")); db.Add(new CardDefinition { Id = "Charm", Name = "Charm", CardType = CardType.Trainer, Trainer = new TrainerDefinition { Kind = TrainerKind.Tool } });
                db.Add(new CardDefinition { Id = "Park", Name = "Park", CardType = CardType.Trainer, Trainer = new TrainerDefinition { Kind = TrainerKind.Stadium } });
                db.Add(new CardDefinition { Id = "Helper", Name = "Helper", CardType = CardType.Trainer, Trainer = new TrainerDefinition { Kind = TrainerKind.Supporter } });
            });
            Me = Put("p1", e.Key, zone, Pay(e).Concat(extra).ToArray());
            if (zone != "active") Put("p1", Dummy, "active");
            A = Put("p1", Dummy, "bench"); B = Put("p1", Dummy, "bench");
            Foe = Put("p2", Dummy, "active"); Fa = Put("p2", Dummy, "bench"); Fb = Put("p2", Dummy, "bench");
            W.P1.Deck.Clear(); W.P2.Deck.Clear();
            for (int i = 0; i < 6; i++) { Put("p1", Dummy, "deck"); Put("p2", Dummy, "deck"); }
            W.S.TurnNumber = 5; W.P1.TurnsTaken = 3; W.P2.TurnsTaken = 2;
            foreach (var c in coins) W.Rng.Coins.Enqueue(c == 'H');
            for (int i = 0; i < 40; i++) W.Rng.Coins.Enqueue(false);
            W.Events.OnAny(x => _seen.Add(x.Data!));
        }

        private static CardDefinition Mon(string name, string type, int hp, PokemonStage stage = PokemonStage.Basic, string? from = null, int retreat = 1, int? points = null) => new()
        {
            Id = name, Name = name, CardType = CardType.Pokemon,
            Pokemon = new PokemonDefinition { Hp = hp, Stage = stage, EvolvesFrom = from, Types = new() { type }, RetreatCost = retreat, KnockoutPoints = points, Attacks = new() { Hit("bash", 100) } },
        };

        /// <summary>The printed cost, each Colorless paid with a type the card and its text do not mention.</summary>
        private static IEnumerable<string> Pay(Element e)
        {
            var named = e.Cost.Concat(Regex.Matches(e.Text, @"\[(\w)\]").Select(m => TypeOf(m.Groups[1].Value))).ToHashSet();
            var filler = new[] { "metal", "grass", "fighting", "darkness" }.FirstOrDefault(t => !named.Contains(t)) ?? "metal";
            return e.Cost.Select(c => c == "colorless" ? filler : c);
        }

        public CardInstance Put(string player, string key, string where, params string[] energy) => Real(W, player, key, where, energy);
        /// <summary>Changes what a card IS while it keeps its place: a Dummy of another type, stage or name.</summary>
        public static void Become(CardInstance c, string key) => c.DefinitionKey = key;
        public void Tool(CardInstance c) => c.AttachTool("t:Charm");
        public void Stadium() => W.S.StadiumInPlay = new StadiumInPlay { InstanceId = "park", OwnerId = "p2", DefinitionKey = "t:Park" };

        public void Ready(string player = "p1") { W.S.ActivePlayerId = player; W.S.Phase = TurnPhase.Action; W.Engine.RebaselineInvariants(); }

        // ---------------- acting

        /// <summary>Uses the attack and answers its questions: `picks` in order (cards to choose), then the first legal answer.</summary>
        public Table Attack(params CardInstance[] picks) { Start(); W.Engine.Act(new AttackAction("p1", E.Id)); Answer(picks); return this; }
        public Table Use(params CardInstance[] picks) { Start(); W.Engine.Act(new UseAbilityAction("p1", Me.InstanceId, E.Id)); Answer(picks); return this; }
        public bool CanUse() { Ready(W.S.ActivePlayerId!); return W.Engine.WouldAdmit(new UseAbilityAction("p1", Me.InstanceId, E.Id), out _); }
        public bool CanRetreat(string player) => W.Engine.GenerateLegalActions(player).OfType<RetreatAction>().Any();
        public bool Can(PlayerAction a) => W.Engine.WouldAdmit(a, out _);
        public void Start() { Ready(W.S.ActivePlayerId!); _before = Snapshot(); _seen.Clear(); }

        public int Asked;
        private void Answer(CardInstance[] picks)
        {
            var left = new Queue<CardInstance>(picks);
            for (int i = 0; i < 40 && W.S.PendingChoice != null; i++)
            {
                Asked++;
                var answers = Answers();
                var answer = left.Count > 0 ? answers.Where(x => x.Response.GetInstanceIds().Contains(left.Peek().InstanceId)).MaxBy(x => x.Response.GetInstanceIds().Intersect(left.Select(c => c.InstanceId)).Count()) : null;
                if (left.Count > 0)
                {
                    if (answer == null) throw new Exception($"the {left.Peek().DefinitionKey} is not offered");
                    foreach (var id in answer.Response.GetInstanceIds()) if (left.Count > 0 && left.Peek().InstanceId == id) left.Dequeue();
                }
                W.Engine.Act(answer ?? answers.First());
            }
            Assert.Equal(null, W.S.PendingChoice, "every question was answered");
            Assert.Equal(0, left.Count, "every pick was asked for");
        }
        /// <summary>Answers the offer "Use this Ability?" that a card makes when it comes from the hand.</summary>
        public void Decide(bool yes)
        {
            Assert.Equal(RulesEngine.ConfirmKind, W.S.PendingChoice?.Kind, "the Ability is offered");
            W.Engine.Act(Answers().Single(a => a.Response.GetInstanceIds().First() == (yes ? RulesEngine.ConfirmYes : RulesEngine.ConfirmNo))); Answer(Array.Empty<CardInstance>());
        }
        public List<SubmitChoiceAction> Answers() => W.Engine.GenerateLegalActions(W.S.PendingChoice!.PlayerId).OfType<SubmitChoiceAction>().ToList();
        /// <summary>Declares the attack, and returns the Pokemon its first question offers.</summary>
        public HashSet<string> Offered(bool ability = false)
        {
            Start(); W.Engine.Act(ability ? new UseAbilityAction("p1", Me.InstanceId, E.Id) : new AttackAction("p1", E.Id));
            if (W.S.PendingChoice == null) return new();
            return Answers().SelectMany(x => x.Response.GetInstanceIds()).Select(id => Named().FirstOrDefault(n => n.Card.InstanceId == id).Name ?? id).ToHashSet();
        }

        /// <summary>Damage the opponent's "bash" does to `target` (me by default) in the opponent's turn, which it ends.</summary>
        public int Bash(CardInstance? target = null)
        {
            Ready("p2"); int from = _seen.Count;
            W.Engine.Act(new AttackAction("p2", "bash")); Answer(Array.Empty<CardInstance>());
            return Hits(target ?? Me, from);
        }
        public int Hits(CardInstance c, int from = 0) => _seen.Skip(from).OfType<DamageApplied>().Where(d => d.InstanceId == c.InstanceId && !IsCheckup(d)).Sum(d => d.Amount);
        private static bool IsCheckup(DamageApplied d) => d.Reason.ToString() is "Poison" or "Burn" or "Poisoned" or "Burned";
        public void End(string player) { Ready(player); W.Engine.Act(new EndTurnAction(player)); Answer(Array.Empty<CardInstance>()); }
        /// <summary>Passes the opponent's turn, and gives the board back to p1 to attack again.</summary>
        public void Pass() { End("p2"); Assert.Equal("p1", W.S.ActivePlayerId); }

        // ---------------- looking

        private IEnumerable<(string Name, CardInstance Card)> Named() => new[] { ("me", Me), ("a", A), ("b", B), ("foe", Foe), ("fa", Fa), ("fb", Fb) };
        private string Zone(CardInstance c)
        {
            foreach (var (p, n) in new[] { (W.P1, "own"), (W.P2, "opp") })
            {
                if (p.Active?.InstanceId == c.InstanceId) return n + "Active";
                if (p.Bench.Any(x => x?.InstanceId == c.InstanceId)) return n + "Bench";
                if (p.Hand.Any(x => x.InstanceId == c.InstanceId)) return n + "Hand";
                if (p.Deck.Any(x => x.InstanceId == c.InstanceId)) return n + "Deck";
                if (p.Discard.Any(x => x.InstanceId == c.InstanceId)) return n + "Discard";
            }
            return "gone";
        }
        private static string List(IEnumerable<string> l) => string.Join("+", l.OrderBy(x => x, StringComparer.Ordinal));

        private Dictionary<string, string> Snapshot()
        {
            var s = new Dictionary<string, string>();
            foreach (var (n, c) in Named())
            {
                s[n + ".at"] = Zone(c); s[n + ".is"] = c.DefinitionKey;
                s[n + ".dmg"] = _before == null ? "0" : Hits(c).ToString();
                s[n + ".healed"] = "0"; s[n + ".st"] = List(c.StatusConditions.Select(x => x.ToString())); s[n + ".en"] = List(c.AttachedEnergy); s[n + ".tools"] = c.AttachedTools.Count.ToString();
            }
            foreach (var (p, n) in new[] { (W.P1, "own"), (W.P2, "opp") })
            {
                s[n + ".hand"] = p.Hand.Count.ToString(); s[n + ".deck"] = p.Deck.Count.ToString(); s[n + ".discard"] = p.Discard.Count.ToString(); s[n + ".energy"] = List(p.EnergyDiscard);
                s[n + ".points"] = p.Points.ToString(); s[n + ".bench"] = p.Bench.Count(x => x != null).ToString();
            }
            s["stadium"] = W.S.StadiumInPlay?.DefinitionKey ?? ""; s["turn"] = W.S.ActivePlayerId ?? "";
            return s;
        }

        /// <summary>
        /// Checks the whole board against the one before <see cref="Start"/>: each `changes` item is "what=value" or, for a number, "what+=n"/"what-=n"; everything else must be as it was. An attack ends the
        /// turn and the opponent draws a card, so those two are expected unless the text's row says otherwise (`same turn` for an Ability).
        /// </summary>
        public Table Expect(params string[] changes)
        {
            var before = _before!; var expected = new Dictionary<string, string>(before);
            if (!E.Ability) { expected["turn"] = "p2"; expected["opp.hand"] = (int.Parse(expected["opp.hand"]) + 1).ToString(); expected["opp.deck"] = (int.Parse(expected["opp.deck"]) - 1).ToString(); }
            foreach (var c in changes.Where(c => c.Length > 0).SelectMany(c => c.Split(' ', StringSplitOptions.RemoveEmptyEntries)))
            {
                var m = Regex.Match(c, @"^([\w.]+)([+-]?)=(.*)$"); if (!m.Success) throw new Exception("bad expectation " + c);
                string key = m.Groups[1].Value; if (!expected.ContainsKey(key)) throw new Exception("unknown " + key);
                expected[key] = m.Groups[2].Value switch { "+" => (int.Parse(expected[key]) + int.Parse(m.Groups[3].Value)).ToString(), "-" => (int.Parse(expected[key]) - int.Parse(m.Groups[3].Value)).ToString(), _ => m.Groups[3].Value };
            }
            var actual = Snapshot();
            var wrong = expected.Where(kv => actual[kv.Key] != kv.Value).Select(kv => $"{kv.Key}: expected '{kv.Value}' but was '{actual[kv.Key]}'").ToList();
            Assert.True(wrong.Count == 0, $"{E.Key} {E.Id}: {string.Join("; ", wrong)}. Text: {E.Text}");
            return this;
        }
        public Table Coins(int flipped) { Assert.Equal(flipped, _seen.OfType<CoinsFlipped>().Where(c => c.PlayerId == "p1").Take(1).Sum(c => c.Coins), "coins flipped"); return this; }
        public IReadOnlyList<GameEventData> Seen => _seen;
    }

    // ------------------------------------------------------------------ the printed texts

    private static readonly Dictionary<string, string> Types = new() { ["G"] = "grass", ["R"] = "fire", ["W"] = "water", ["L"] = "lightning", ["P"] = "psychic", ["F"] = "fighting", ["D"] = "darkness", ["M"] = "metal", ["C"] = "colorless", ["N"] = "dragon" };
    private static string TypeOf(string symbol) => Types[symbol];
    /// <summary>The text a row is matched against: straight quotes, a plain minus and [G] for Energy.</summary>
    private static string Plain(string text) => Regex.Replace(text.Replace('\u2019', '\'').Replace('\u201c', '"').Replace('\u201d', '"').Replace('\u2212', '-').Replace('\u00a0', ' '), @"\s+", " ").Trim();

    private delegate void Play(Element e, string[] g);
    private static readonly List<(bool Ability, Regex Text, Play Play)> Rows = new();
    /// <summary>An attack's row. In the pattern `#` is a number, `@` an Energy symbol and `%` a Special Condition; each is a group, in order.</summary>
    private static void On(string pattern, Play play) => Rows.Add((false, Pattern(pattern), play));
    private static void Always(string pattern, Play play) => Rows.Add((true, Pattern(pattern), play));
    private static Regex Pattern(string p) => new("^" + Regex.Escape(p).Replace("\\#", "(\\d+)").Replace("@", "\\[(\\w)\\]").Replace("%", "(" + string.Join("|", Conditions) + ")") + "$");

    private static int N(string s) => int.Parse(s);
    private static string Repeat(char c, int n) => new(c, n);
    private static string Foe(int damage) => damage == 0 ? "" : "foe.dmg+=" + damage;
    private static string[] Times(string type, int n) => Enumerable.Repeat(type, n).ToArray();
    private static string Join(params string[] energy) => string.Join("+", energy.OrderBy(x => x, StringComparer.Ordinal));
    private static string Without(CardInstance c, params string[] energy) { var l = c.AttachedEnergy.ToList(); foreach (var e in energy) l.Remove(e); return Join(l.ToArray()); }
    private static string With(CardInstance c, params string[] energy) => Join(c.AttachedEnergy.Concat(energy).ToArray());

    /// <summary>A bonus with a condition: without it the printed damage, with it the bonus on top.</summary>
    private static void Bonus(Element e, int bonus, Action<Table> with, Action<Table>? without = null, string extra = "")
    {
        var no = new Table(e); without?.Invoke(no); no.Attack().Expect(Foe(e.Damage));
        var yes = new Table(e); with(yes); yes.Attack().Expect(Foe(e.Damage + bonus), extra);
    }

    static PrintedTextCardTests() { Attacks(); CoinAttacks(); LastingAttacks(); RareAttacks(); Abilities(); }

    private static void Attacks()
    {
        On("Your opponent's Active Pokémon is now %.", (e, g) => new Table(e).Attack().Expect(Foe(e.Damage + (g[0] == "Asleep" ? BadDreams(e) : 0)), "foe.st=" + g[0]));
        On("Your opponent's Active Pokémon is now % and %.", (e, g) => new Table(e).Attack().Expect(Foe(e.Damage), "foe.st=" + Join(g)));
        On("Both Active Pokémon are now Confused.", (e, g) => new Table(e).Attack().Expect(Foe(e.Damage), "foe.st=Confused me.st=Confused"));
        On("This Pokémon is now %.", (e, g) => new Table(e).Attack().Expect(Foe(e.Damage), "me.st=" + g[0]));
        On("This Pokémon is now Asleep. Heal # damage from it.", (e, g) =>
        {
            var t = new Table(e); t.Me.Damage = N(g[0]) + 10; t.Attack().Expect(Foe(e.Damage), "me.st=Asleep"); Assert.Equal(10, t.Me.Damage);
        });
        On("Your opponent's Active Pokémon is now Poisoned. Do # damage to this Pokémon instead of the usual amount for this Special Condition.", (e, g) =>
        {
            var t = new Table(e).Attack().Expect(Foe(e.Damage), "foe.st=Poisoned"); Assert.Equal(e.Damage + N(g[0]), t.Foe.Damage, "the first Checkup");
        });
        On("This Pokémon also does # damage to itself.", (e, g) => new Table(e).Attack().Expect(Foe(e.Damage), $"me.dmg={g[0]}"));
        On("This attack does # damage to 1 of your opponent's Pokémon.", (e, g) =>
        {
            new Table(e).Attack(new Table(e).Foe).Expect("foe.dmg=" + g[0]);
            var t = new Table(e); t.Attack(t.Fb).Expect("fb.dmg=" + g[0]);
            Check.Seq(new[] { "fa", "fb", "foe" }, new Table(e).Offered().Order());
        });
        On("This attack does # damage to 1 of your opponent's Benched Pokémon.", BenchHit);
        On("This attack also does # damage to 1 of your opponent's Benched Pokémon.", BenchHit);
        On("This attack also does # damage to 1 of your Benched Pokémon.", (e, g) =>
        {
            var t = new Table(e); t.Attack(t.B).Expect(Foe(e.Damage), "b.dmg=" + g[0]); Check.Seq(new[] { "a", "b" }, new Table(e).Offered().Order());
            AloneToo(e);
        });
        On("This attack also does # damage to 1 of your Pokémon.", (e, g) =>
        {
            var t = new Table(e); t.Attack(t.B).Expect(Foe(e.Damage), "b.dmg=" + g[0]); Check.Seq(new[] { "a", "b", "me" }, new Table(e).Offered().Order());
        });
        On("This attack also does # damage to each of your opponent's Benched Pokémon.", (e, g) => new Table(e).Attack().Expect(Foe(e.Damage), $"fa.dmg={g[0]} fb.dmg={g[0]}"));
        On("This attack also does # damage to each of your Benched Pokémon.", (e, g) => new Table(e).Attack().Expect(Foe(e.Damage), $"a.dmg={g[0]} b.dmg={g[0]}"));
        On("This attack does # damage to each of your opponent's Pokémon.", (e, g) => new Table(e).Attack().Expect($"foe.dmg={g[0]} fa.dmg={g[0]} fb.dmg={g[0]}"));
        On("This attack also does # damage to each of your opponent's Benched Pokémon that has any Energy attached.", (e, g) =>
        {
            var t = new Table(e); t.Foe.AttachedEnergy.Add("fire"); t.Fb.AttachedEnergy.Add("fire"); t.Attack().Expect(Foe(e.Damage), "fb.dmg=" + g[0]);
        });
        On("This attack also does # damage to 1 of your opponent's Benched Pokémon that has damage on it.", (e, g) =>
        {
            new Table(e).Attack().Expect(Foe(e.Damage));
            var t = new Table(e); t.Foe.Damage = 10; t.Fb.Damage = 10; t.Attack().Expect(Foe(e.Damage), "fb.dmg=" + g[0]);
        });
        On("This attack does # damage to 1 of your opponent's Pokémon that have damage on them.", (e, g) =>
        {
            new Table(e).Attack().Expect();
            var t = new Table(e); t.Foe.Damage = 10; t.Fb.Damage = 10; t.Attack(t.Fb).Expect("fb.dmg=" + g[0]);
            var o = new Table(e); o.Foe.Damage = 10; o.Fb.Damage = 10; Check.Seq(new[] { "fb", "foe" }, o.Offered().Order());
        });
        On("# of your opponent's Pokémon is chosen at random. Do # damage to it.", (e, g) =>
        {
            foreach (var (pick, name) in new[] { (0, "foe"), (1, "fa"), (2, "fb") }) { var t = new Table(e); t.W.Rng.Picks.Enqueue(pick); t.Attack().Expect($"{name}.dmg={g[1]}"); Assert.Equal(0, t.Asked); }
        });

        On("Switch this Pokémon with 1 of your Benched Pokémon.", (e, g) => { var t = new Table(e); t.Attack(t.B).Expect(Foe(e.Damage), "me.at=ownBench b.at=ownActive"); AloneToo(e); });
        On("Switch this Pokémon with 1 of your Benched @ Pokémon.", (e, g) =>
        {
            new Table(e).Attack().Expect(Foe(e.Damage));
            var t = new Table(e); Table.Become(t.B, "t:Dummy " + TypeOf(g[0])); t.Attack().Expect(Foe(e.Damage), "me.at=ownBench b.at=ownActive");
        });
        On("Switch out your opponent's Active Pokémon to the Bench. (Your opponent chooses the new Active Pokémon.)", (e, g) =>
        {
            var t = new Table(e); t.Offered(); Assert.Equal("p2", t.W.S.PendingChoice!.PlayerId, "the opponent chooses");
            t = new Table(e); t.Attack(t.Fb).Expect(Foe(e.Damage), "foe.at=oppBench fb.at=oppActive");
        });
        On("Switch in 1 of your opponent's Benched Pokémon to the Active Spot. If you do, this attack does # damage to the new Active Pokémon.", (e, g) =>
        {
            var t = new Table(e); t.Offered(); Assert.Equal("p1", t.W.S.PendingChoice!.PlayerId, "you choose");
            t = new Table(e); t.Attack(t.Fb).Expect($"foe.at=oppBench fb.at=oppActive fb.dmg={g[0]}");
            t = new Table(e); t.W.P2.Bench.Clear(); t.Attack(); Assert.Equal(0, t.Foe.Damage, "no switch, no damage");
        });

        On("Heal # damage from this Pokémon.", (e, g) =>
        {
            foreach (var more in new[] { 10, -10 }) { var t = new Table(e); t.Me.Damage = N(g[0]) + more; t.A.Damage = 50; t.Attack().Expect(Foe(e.Damage)); Assert.Equal(Math.Max(0, more), t.Me.Damage); Assert.Equal(50, t.A.Damage); }
        });
        On("Heal # damage from 1 of your Pokémon.", (e, g) =>
        {
            var t = new Table(e); t.Me.Damage = 10; t.A.Damage = 100; t.B.Damage = 100; t.Attack(t.B).Expect(Foe(e.Damage)); Assert.Equal(100 - N(g[0]), t.B.Damage); Assert.Equal(100, t.A.Damage); Assert.Equal(10, t.Me.Damage);
        });
        On("Heal # damage from each of your Benched Basic Pokémon.", (e, g) =>
        {
            var t = new Table(e); t.Me.Damage = 10; t.A.Damage = 100; t.B.Damage = 100; Table.Become(t.B, "t:Stage1"); t.Attack().Expect(Foe(e.Damage));
            Assert.Equal(100 - N(g[0]), t.A.Damage); Assert.Equal(100, t.B.Damage, "a Stage 1"); Assert.Equal(10, t.Me.Damage, "the Active");
        });

        On("Draw a card.", (e, g) => new Table(e).Attack().Expect(Foe(e.Damage), "own.hand+=1 own.deck-=1"));
        On("Discard the top card of your opponent's deck.", (e, g) => new Table(e).Attack().Expect(Foe(e.Damage), "opp.deck-=1 opp.discard+=1"));
        On("Put 1 random @ Pokémon from your deck into your hand.", (e, g) =>
        {
            new Table(e).Attack().Expect(Foe(e.Damage));
            var t = new Table(e); var card = t.Put("p1", "t:Dummy " + TypeOf(g[0]), "deck"); t.Attack().Expect(Foe(e.Damage), "own.hand+=1 own.deck-=1"); Assert.Equal(card.InstanceId, t.W.P1.Hand.Single().InstanceId);
        });
        On("Put a random Supporter card from your deck into your hand.", (e, g) => FromDeck(e, "t:Helper"));
        On("Put a random Pokémon from your deck into your hand.", (e, g) => { var t = new Table(e); t.W.P1.Deck.Insert(0, new CardInstance("t:Helper", "p1")); t.Attack().Expect(Foe(e.Damage), "own.hand+=1 own.deck-=1"); Assert.Equal(Dummy, t.W.P1.Hand.Single().DefinitionKey); });
        On("Put a random Item card from your discard pile into your hand.", (e, g) =>
        {
            var t = new Table(e); t.Put("p1", Dummy, "discard"); t.Put("p1", "t:Helper", "discard"); t.Attack().Expect(Foe(e.Damage));
            t = new Table(e); t.Put("p1", Dummy, "discard"); t.Put("p1", "t:Gadget", "discard"); t.Attack().Expect(Foe(e.Damage), "own.hand+=1 own.discard-=1"); Assert.Equal("t:Gadget", t.W.P1.Hand.Single().DefinitionKey);
        });
        On("Put # random Basic Pokémon from your deck onto your Bench.", (e, g) =>
        {
            var t = new Table(e); t.W.P1.Bench.RemoveAt(1); t.W.P1.Deck.Insert(0, new CardInstance("t:Stage1", "p1")); t.Attack();
            Assert.Equal(Math.Min(3, 1 + N(g[0])), t.W.P1.Bench.Count); Assert.True(t.W.P1.Bench.All(c => c.DefinitionKey == Dummy), "only Basic Pokemon"); Assert.Equal(e.Damage, t.Foe.Damage);
        });
        foreach (var name in new[] { "Poliwag", "Weedle" }) On($"Put 1 random {name} from your deck onto your Bench.", (e, g) => OntoBench(e, 1, name));
        On("Put 1 random Wishiwashi or Wishiwashi ex from your deck onto your Bench.", (e, g) => { OntoBench(e, 1, "Wishiwashi"); OntoBench(e, 1, "Wishiwashi ex"); });
        On("Put 3 random cards from among Silcoon and Cascoon from your deck onto your Bench.", (e, g) => OntoBench(e, 3, "Silcoon", "Cascoon", "Silcoon", "Cascoon"));
        On("Put a random card from your deck that evolves from this Pokémon onto this Pokémon to evolve it.", (e, g) =>
        {
            new Table(e).Attack().Expect(Foe(e.Damage));
            var t = new Table(e); t.Put("p1", "t:Next", "deck"); t.Attack().Expect(Foe(e.Damage), "me.is=t:Next own.deck-=1");
        });

        // ---------------- Energy
        On("Discard a @ Energy from this Pokémon.", (e, g) => Discards(e, TypeOf(g[0])));
        On("Discard # @ Energy from this Pokémon.", (e, g) => Discards(e, Times(TypeOf(g[1]), N(g[0]))));
        On("Discard a @ and a @ Energy from this Pokémon.", (e, g) => Discards(e, g.Select(TypeOf).ToArray()));
        On("Discard a @, @, and @ Energy from this Pokémon.", (e, g) => Discards(e, g.Select(TypeOf).ToArray()));
        On("Discard a @ Energy from this Pokémon. Your opponent's Active Pokémon is now %.", (e, g) => Discards(e, new[] { TypeOf(g[0]) }, "foe.st=" + g[1]));
        On("Discard # @ Energy from this Pokémon. During your opponent's next turn, this Pokémon takes -# damage from attacks.", (e, g) =>
        {
            Discards(e, Times(TypeOf(g[1]), N(g[0]))); Assert.Equal(100 - N(g[2]), new Table(e).Attack().Bash());
        });
        On("Discard # @ Energy from this Pokémon. This attack also does # damage to each of your opponent's Benched Pokémon.", (e, g) => Discards(e, Times(TypeOf(g[1]), N(g[0])), $"fa.dmg={g[2]} fb.dmg={g[2]}"));
        On("Discard # @ Energy from this Pokémon. This attack does # damage to 1 of your opponent's Pokémon.", (e, g) =>
        {
            var gone = Times(TypeOf(g[1]), N(g[0])); var t = new Table(e, "", "active", "darkness"); var left = Without(t.Me, gone); t.Attack(t.Fb).Expect($"fb.dmg={g[2]} me.en={left} own.energy={Join(gone)}");
        });
        On("Discard all Energy from this Pokémon.", (e, g) => DiscardsAll(e));
        On("Discard all Energy attached to this Pokémon. Your opponent's Active Pokémon is now %.", (e, g) => DiscardsAll(e, "foe.st=" + g[0]));
        On("Discard all @ Energy from this Pokémon. This attack does # damage to 1 of your opponent's Pokémon.", (e, g) =>
        {
            var type = TypeOf(g[0]); var t = new Table(e, "", "active", type, "darkness"); var gone = t.Me.AttachedEnergy.Where(x => x == type).ToArray(); t.Attack(t.Fb).Expect($"fb.dmg={g[1]} me.en={Without(t.Me, gone)} own.energy={Join(gone)}");
        });
        On("Discard # random Energy from this Pokémon.", (e, g) => { var t = new Table(e); int n = t.Me.AttachedEnergy.Count; t.Attack(); Assert.Equal(n - N(g[0]), t.Me.AttachedEnergy.Count); Assert.Equal(N(g[0]), t.W.P1.EnergyDiscard.Count); Assert.Equal(e.Damage, t.Foe.Damage); Assert.Equal(0, t.Asked, "at random"); });
        On("Discard a random Energy from your opponent's Active Pokémon.", (e, g) =>
        {
            new Table(e).Attack().Expect(Foe(e.Damage));
            var t = new Table(e); t.Foe.AttachedEnergy.Add("fire"); t.Fa.AttachedEnergy.Add("fire"); t.Attack().Expect(Foe(e.Damage), "foe.en= opp.energy=fire");
        });
        On("Discard a @ Energy from your opponent's Active Pokémon.", (e, g) => { var t = new Table(e); t.Foe.AttachedEnergy.AddRange(new[] { "metal", TypeOf(g[0]), TypeOf(g[0]) }); t.Attack().Expect(Foe(e.Damage), $"foe.en={Join("metal", TypeOf(g[0]))} opp.energy={TypeOf(g[0])}"); });
        On("Discard a random Energy from both Active Pokémon.", (e, g) =>
        {
            var t = new Table(e); t.Foe.AttachedEnergy.Add("water"); t.A.AttachedEnergy.Add("water"); var one = t.Me.AttachedEnergy[0]; var left = Without(t.Me, one); t.Attack().Expect(Foe(e.Damage), $"foe.en= opp.energy=water me.en={left} own.energy={one}");
        });
        On("Discard a random Energy from among the Energy attached to all Pokémon (both yours and your opponent's).", (e, g) =>
        {
            var homes = new HashSet<string>();
            for (int pick = 0; pick < 8; pick++)
            {
                var t = new Table(e); foreach (var c in new[] { t.A, t.Foe, t.Fb }) c.AttachedEnergy.Add("grass"); int all = t.Me.AttachedEnergy.Count + 3;
                t.W.Rng.Picks.Enqueue(pick); t.W.Rng.Ints.Enqueue(pick); int mine = t.Me.AttachedEnergy.Count; t.Attack();
                Assert.Equal(all - 1, new[] { t.Me, t.A, t.Foe, t.Fb }.Sum(c => c.AttachedEnergy.Count), "exactly one"); Assert.Equal(1, t.W.P1.EnergyDiscard.Count + t.W.P2.EnergyDiscard.Count);
                homes.Add(t.Me.AttachedEnergy.Count < mine ? "me" : t.A.AttachedEnergy.Count == 0 ? "a" : t.Foe.AttachedEnergy.Count == 0 ? "foe" : "fb"); Assert.Equal(e.Damage, t.Foe.Damage); Assert.Equal(0, t.Asked);
            }
            Assert.Equal(4, homes.Count, "any of the Pokemon with Energy can lose it: " + string.Join(",", homes));
        });
        On("Take a @ Energy from your Energy Zone and attach it to this Pokémon.", (e, g) => { var t = new Table(e); var en = With(t.Me, TypeOf(g[0])); t.Attack().Expect(Foe(e.Damage), "me.en=" + en); });
        On("Take # @ Energy from your Energy Zone and attach it to this Pokémon.", (e, g) => { var t = new Table(e); var en = With(t.Me, Times(TypeOf(g[1]), N(g[0]))); t.Attack().Expect(Foe(e.Damage), "me.en=" + en); });
        On("Take a @ and a @ Energy from your Energy Zone and attach them to this Pokémon.", (e, g) => { var t = new Table(e); var en = With(t.Me, g.Select(TypeOf).ToArray()); t.Attack().Expect(Foe(e.Damage), "me.en=" + en); });
        On("Take a @ Energy from your Energy Zone and attach it to 1 of your Benched Pokémon.", (e, g) => { var t = new Table(e); t.Attack(t.B).Expect(Foe(e.Damage), "b.en=" + TypeOf(g[0])); AloneToo(e); });
        On("Take a @ Energy from your Energy Zone and attach it to 1 of your Benched @ Pokémon.", (e, g) => ToBench(e, 1, TypeOf(g[0]), TypeOf(g[1])));
        On("Take # @ Energy from your Energy Zone and attach it to 1 of your Benched @ Pokémon.", (e, g) => ToBench(e, N(g[0]), TypeOf(g[1]), TypeOf(g[2])));
        On("Take # @ Energy from your Energy Zone and attach it to your @ Pokémon in any way you like.", (e, g) =>
        {
            var type = TypeOf(g[1]); var t = new Table(e); Table.Become(t.B, "t:Dummy " + TypeOf(g[2])); int all = t.Me.AttachedEnergy.Count + N(g[0]); var shares = new HashSet<int>();
            t.Offered(); var ask = t.W.S.PendingChoice!; Check.Seq(new[] { t.Me.InstanceId, t.B.InstanceId }.Order(), ask.Candidates!.Select(c => CandidateIds.ToRaw(c.Id)).Order(), "only the Pokemon of that type");
            for (int n = 0; n <= N(g[0]); n++) // the engine lists one division as an example; a player may send any
            {
                var c = t.W.Engine.Fork(); c.Act(new SubmitChoiceAction("p1", ChoiceResponse.ForAllocations(ask.ContextId, new[] { new Candidate(CandidateIds.Pokemon(t.Me.InstanceId), N(g[0]) - n), new Candidate(CandidateIds.Pokemon(t.B.InstanceId), n) }.Where(x => x.Count > 0).ToList())));
                var p = c.State.Player("p1"); Assert.Equal(all, p.Active!.AttachedEnergy.Count + p.Bench[1]!.AttachedEnergy.Count); Assert.Equal(0, p.Bench[0]!.AttachedEnergy.Count); shares.Add(p.Bench[1]!.AttachedEnergy.Count);
            }
            Check.Seq(Enumerable.Range(0, N(g[0]) + 1), shares.Order(), "every division");
        });
        On("Choose # of your Benched Pokémon. For each of those Pokémon, take a @ Energy from your Energy Zone and attach it to that Pokémon.", (e, g) =>
        {
            var type = TypeOf(g[1]); var t = new Table(e); t.Attack().Expect(Foe(e.Damage), $"a.en={type} b.en={type}");
            t = new Table(e); t.W.P1.Bench.RemoveAt(1); t.Attack(); Check.Seq(new[] { type }, t.A.AttachedEnergy, "one Benched Pokemon gets one");
        });
        On("Move # random Energy from this Pokémon to 1 of your Benched Pokémon.", (e, g) => { var t = new Table(e); int n = t.Me.AttachedEnergy.Count; t.Attack(t.B); Assert.Equal(n - N(g[0]), t.Me.AttachedEnergy.Count); Assert.Equal(N(g[0]), t.B.AttachedEnergy.Count); Assert.Equal(0, t.A.AttachedEnergy.Count); Assert.Equal(e.Damage, t.Foe.Damage); });
        On("Move # @ Energy from this Pokémon to 1 of your Benched Pokémon.", (e, g) => { var type = Times(TypeOf(g[1]), N(g[0])); var t = new Table(e, "", "active", "fire"); var left = Without(t.Me, type); t.Attack(t.B).Expect(Foe(e.Damage), $"b.en={Join(type)} me.en={left}"); AloneToo(e); });

        // ---------------- counting
        On("This attack does # more damage for each Energy attached to your opponent's Active Pokémon.", (e, g) => { var t = new Table(e); t.Foe.AttachedEnergy.AddRange(Times("fire", 3)); t.Fa.AttachedEnergy.Add("fire"); t.Attack().Expect(Foe(e.Damage + 3 * N(g[0]))); new Table(e).Attack().Expect(Foe(e.Damage)); });
        On("This attack does # more damage for each @ Energy attached to this Pokémon.", (e, g) => { var type = TypeOf(g[1]); var t = new Table(e, "", "active", type, type, "darkness"); int n = t.Me.AttachedEnergy.Count(x => x == type); t.Attack().Expect(Foe(e.Damage + n * N(g[0]))); });
        On("This attack does # more damage for each of your opponent's Benched Pokémon.", (e, g) => { new Table(e).Attack().Expect(Foe(e.Damage + 2 * N(g[0]))); var t = new Table(e); t.W.P2.Bench.Clear(); t.Attack(); Assert.Equal(e.Damage, t.Foe.Damage); });
        On("This attack does # more damage for each of your Benched Pokémon.", (e, g) => { new Table(e).Attack().Expect(Foe(e.Damage + 2 * N(g[0]))); var t = new Table(e); t.W.P1.Bench.Clear(); t.Attack(); Assert.Equal(e.Damage, t.Foe.Damage); });
        On("This attack does # damage for each of your Benched @ Pokémon.", (e, g) => { new Table(e).Attack().Expect(); var t = new Table(e); Table.Become(t.B, "t:Dummy " + TypeOf(g[1])); t.Put("p1", "t:Dummy " + TypeOf(g[1]), "bench"); t.Attack().Expect(Foe(2 * N(g[0]))); });
        On("This attack does # more damage for each of your Benched Wishiwashi or Wishiwashi ex.", (e, g) => { new Table(e).Attack().Expect(Foe(e.Damage)); var t = new Table(e); Table.Become(t.A, Named("Wishiwashi")); Table.Become(t.B, Named("Wishiwashi ex")); t.Attack().Expect(Foe(e.Damage + 2 * N(g[0]))); });
        On("This attack does # more damage for each Energy in your opponent's Active Pokémon's Retreat Cost.", (e, g) => { new Table(e).Attack().Expect(Foe(e.Damage + N(g[0]))); var t = new Table(e); Table.Become(t.Foe, "t:Heavy"); t.Attack().Expect(Foe(e.Damage + 3 * N(g[0]))); });
        On("This attack does # more damage for each Pokémon in your discard pile.", (e, g) => { var t = new Table(e); t.Put("p1", Dummy, "discard"); t.Put("p1", "t:Dummy fire", "discard"); t.Put("p1", "t:Gadget", "discard"); t.Put("p2", Dummy, "discard"); t.Attack().Expect(Foe(e.Damage + 2 * N(g[0]))); });
        On("This attack does # more damage for each @ Pokémon in your discard pile.", (e, g) => { var t = new Table(e); t.Put("p1", Dummy, "discard"); t.Put("p1", "t:Dummy " + TypeOf(g[1]), "discard"); t.Put("p1", "t:Gadget", "discard"); t.Put("p2", "t:Dummy " + TypeOf(g[1]), "discard"); t.Attack().Expect(Foe(e.Damage + N(g[0]))); });
        On("This attack does # more damage for each Special Condition affecting your opponent's Active Pokémon.", (e, g) => { new Table(e).Attack().Expect(Foe(e.Damage)); var t = new Table(e); t.Foe.StatusConditions.Add(StatusCondition.Poisoned); t.Foe.StatusConditions.Add(StatusCondition.Asleep); t.Attack().Expect(Foe(e.Damage + 2 * N(g[0]))); });
        On("This attack does # more damage for each point your opponent has gotten.", (e, g) => { new Table(e).Attack().Expect(Foe(e.Damage)); var t = new Table(e); Points(t, 1, 2); t.Attack().Expect(Foe(e.Damage + 2 * N(g[0]))); });
        On("This attack does damage to your opponent's Active Pokémon equal to the damage this Pokémon has on it.", (e, g) => { new Table(e).Attack().Expect(); var t = new Table(e); t.Me.Damage = 30; t.Attack().Expect(Foe(30)); });
        On("This attack does more damage equal to the damage this Pokémon has on it.", (e, g) => { new Table(e).Attack().Expect(Foe(e.Damage)); var t = new Table(e); t.Me.Damage = 30; t.Attack().Expect(Foe(e.Damage + 30)); });

        // ---------------- conditions
        On("If your opponent's Active Pokémon is a Pokémon ex, this attack does # more damage.", (e, g) => Bonus(e, N(g[0]), t => Table.Become(t.Foe, "t:Dummy ex"), t => Table.Become(t.Fa, "t:Dummy ex")));
        On("If your opponent's Active Pokémon is %, this attack does # more damage.", (e, g) => { var st = Enum.Parse<StatusCondition>(g[0]); Bonus(e, N(g[1]), t => t.Foe.StatusConditions.Add(st), t => t.Foe.StatusConditions.Add(st == StatusCondition.Poisoned ? StatusCondition.Burned : StatusCondition.Poisoned)); });
        On("If your opponent's Active Pokémon has damage on it, this attack does # more damage.", (e, g) => Bonus(e, N(g[0]), t => t.Foe.Damage = 10, t => t.Me.Damage = 10));
        On("If this Pokémon has damage on it, this attack does # more damage.", (e, g) => Bonus(e, N(g[0]), t => t.Me.Damage = 10, t => t.Foe.Damage = 10));
        On("If this Pokémon has no damage on it, this attack does # more damage.", (e, g) => Bonus(e, N(g[0]), t => t.Foe.Damage = 10, t => t.Me.Damage = 10));
        On("If your opponent's Active Pokémon is a @ Pokémon, this attack does # more damage.", (e, g) => Bonus(e, N(g[1]), t => Table.Become(t.Foe, "t:Dummy " + TypeOf(g[0])), t => Table.Become(t.Fa, "t:Dummy " + TypeOf(g[0]))));
        On("If your opponent's Active Pokémon is an Evolution Pokémon, this attack does # more damage.", (e, g) => { Bonus(e, N(g[0]), t => Table.Become(t.Foe, "t:Stage1")); Bonus(e, N(g[0]), t => Table.Become(t.Foe, "t:Stage2")); });
        On("If your opponent's Active Pokémon is a Basic Pokémon, this attack does # more damage.", (e, g) => Bonus(e, N(g[0]), t => { }, t => Table.Become(t.Foe, "t:Stage1")));
        On("If your opponent's Active Pokémon has a Pokémon Tool attached, this attack does # more damage.", (e, g) => Bonus(e, N(g[0]), t => t.Tool(t.Foe), t => { t.Tool(t.Me); t.Tool(t.Fa); }));
        On("If this Pokémon has a Pokémon Tool attached, this attack does # more damage.", (e, g) => Bonus(e, N(g[0]), t => t.Tool(t.Me), t => { t.Tool(t.Foe); t.Tool(t.A); }));
        On("If this Pokémon has at least # extra @ Energy attached, this attack does # more damage.", (e, g) => Extra(e, N(g[0]), TypeOf(g[1]), Foe(N(g[2]))));
        On("If this Pokémon has at least # extra @ Energy attached, this attack also does # damage to 1 of your opponent's Benched Pokémon.", (e, g) => Extra(e, N(g[0]), TypeOf(g[1]), "fa.dmg=" + g[2]));
        On("If this Pokémon has at least # extra @ Energy attached, this attack also does # damage to 2 of your opponent's Benched Pokémon.", (e, g) =>
        {
            Extra(e, N(g[0]), TypeOf(g[1]), $"fa.dmg={g[2]} fb.dmg={g[2]}");
            var t = new Table(e, "", "active", Times(TypeOf(g[1]), N(g[0]))); var third = t.Put("p2", Dummy, "bench"); t.Offered(); t.W.Engine.Act(new SubmitChoiceAction("p1", ChoiceResponse.ForSelected(t.W.S.PendingChoice!.ContextId, new[] { new Candidate(CandidateIds.Pokemon(t.Fb.InstanceId), 1), new Candidate(CandidateIds.Pokemon(third.InstanceId), 1) }))); Assert.Equal(0, t.Fa.Damage, "2 of 3"); Assert.Equal(N(g[2]), t.Fb.Damage); Assert.Equal(N(g[2]), third.Damage);
        });
        On("If this Pokémon has any @ Energy attached, this attack does # more damage.", (e, g) => { new Table(e).Attack().Expect(Foe(e.Damage)); new Table(e, "", "active", TypeOf(g[0])).Attack().Expect(Foe(e.Damage + N(g[1]))); });
        On("If this Pokémon has any @ Energy attached, this attack does # more damage. This attack's damage isn't affected by any effects on your opponent's Active Pokémon.", (e, g) =>
        {
            new Table(e).Attack().Expect(Foe(e.Damage)); new Table(e, "", "active", TypeOf(g[0])).Attack().Expect(Foe(e.Damage + N(g[1])));
            var t = new Table(e); t.Foe.IncomingDamageModifiers.Add(new ModifierTag { Amount = -30, Permanent = true }); t.Foe.IncomingDamageImmunities.Add(new ModifierTag { Amount = 0, Permanent = true }); t.Attack().Expect(Foe(e.Damage));
        });
        On("If any of your Pokémon were Knocked Out by damage from an attack during your opponent's last turn, this attack does # more damage.", (e, g) => Bonus(e, N(g[0]), t => t.W.P1.KnockedOutByAttackOnTurn = 4, t => t.W.P1.KnockedOutByAttackOnTurn = 2));
        On("If any of your Pokémon were Knocked Out by damage from an attack during your opponent's last turn, your opponent's Active Pokémon is now %.", (e, g) => Bonus(e, 0, t => t.W.P1.KnockedOutByAttackOnTurn = 4, t => t.W.P1.KnockedOutByAttackOnTurn = 2, "foe.st=" + g[0]));
        On("If this Pokémon was damaged by an attack during your opponent's last turn while it was in the Active Spot, this attack does # more damage.", (e, g) => Bonus(e, N(g[0]), t => t.Me.DamagedByAttackOnTurn = 4, t => t.Me.DamagedByAttackOnTurn = 2));
        On("If this Pokémon moved from your Bench to the Active Spot this turn, this attack does # more damage.", (e, g) => Bonus(e, N(g[0]), t => t.Me.MovedToActiveOnTurn = 5, t => t.Me.MovedToActiveOnTurn = 3));
        On("If this Pokémon evolved during this turn, this attack does # more damage.", (e, g) => Bonus(e, N(g[0]), t => t.Me.TurnEvolved = 5, t => t.Me.TurnEvolved = 3));
        On("If Magmortar is on your Bench, this attack does # more damage.", (e, g) => Bonus(e, N(g[0]), t => Table.Become(t.B, "t:Magmortar"), t => Table.Become(t.Fb, "t:Magmortar")));
        On("If you have any Stage 2 Pokémon on your Bench, this attack does # more damage.", (e, g) => Bonus(e, N(g[0]), t => Table.Become(t.B, "t:Stage2"), t => { Table.Become(t.B, "t:Stage1"); Table.Become(t.Fb, "t:Stage2"); }));
        On("If your opponent's Active Pokémon is Zangoose, this attack does # more damage.", (e, g) => Bonus(e, N(g[0]), t => Table.Become(t.Foe, "t:Zangoose"), t => Table.Become(t.Fa, "t:Zangoose")));
        On("If your opponent's Active Pokémon has \"Team Rocket\" in its name, this attack does # more damage.", (e, g) =>
        {
            foreach (var d in TestData.All.All().Where(d => d.Pokemon != null && d.Name.Contains("Team Rocket")).DistinctBy(d => d.Name)) { var t = new Table(e); Table.Become(t.Foe, d.Key); t.Attack(); Assert.Equal(e.Damage + N(g[0]) + (d.Pokemon!.Weakness == e.Card.Pokemon!.Types[0] ? 20 : 0), t.Hits(t.Foe), d.Name); }
            new Table(e).Attack().Expect(Foe(e.Damage));
        });
        On("If your opponent's Active Pokémon has more remaining HP than this Pokémon, this attack does # more damage.", (e, g) => Bonus(e, N(g[0]), t => { }, t => t.Foe.Damage = 2000 - e.Card.Pokemon!.Hp));
        On("If this Pokémon and your opponent's Active Pokémon have the same amount of Energy attached, this attack does # more damage.", (e, g) => Bonus(e, N(g[0]), t => t.Foe.AttachedEnergy.AddRange(Times("fire", t.Me.AttachedEnergy.Count)), t => t.Foe.AttachedEnergy.AddRange(Times("fire", t.Me.AttachedEnergy.Count + 1))));
        On("If this Pokémon has more Energy attached than your opponent's Active Pokémon, this attack does # more damage.", (e, g) => Bonus(e, N(g[0]), t => t.Foe.AttachedEnergy.AddRange(Times("fire", t.Me.AttachedEnergy.Count - 1)), t => t.Foe.AttachedEnergy.AddRange(Times("fire", t.Me.AttachedEnergy.Count))));
        On("If this Pokémon has 2 or more different types of Energy attached, this attack does # more damage.", (e, g) => { new Table(e).Attack().Expect(Foe(e.Damage)); new Table(e, "", "active", "fire").Attack().Expect(Foe(e.Damage + N(g[0]))); new Table(e, "", "active", "fire", "water").Attack().Expect(Foe(e.Damage + N(g[0]))); });
        On("If your Pokémon in play have 3 or more different types of Energy attached, this attack does # more damage.", (e, g) => Bonus(e, N(g[0]), t => { t.A.AttachedEnergy.Add("fire"); t.B.AttachedEnergy.Add("water"); }, t => { t.A.AttachedEnergy.Add("fire"); t.B.AttachedEnergy.Add("fire"); t.Foe.AttachedEnergy.Add("water"); }));
        On("If this Pokémon's remaining HP is # or less, this attack does # more damage.", (e, g) => Bonus(e, N(g[1]), t => t.Me.Damage = e.Card.Pokemon!.Hp - N(g[0]), t => t.Me.Damage = e.Card.Pokemon!.Hp - N(g[0]) - 10));
        On("If you haven't gotten any points, this attack does # more damage.", (e, g) => Bonus(e, N(g[0]), t => Points(t, 1, 1), t => Points(t, 1, 0)));
        On("If your opponent has gotten exactly 1 point, this attack does # more damage.", (e, g) => { Bonus(e, N(g[0]), t => Points(t, 1, 1), t => Points(t, 1, 2)); new Table(e).Attack().Expect(Foe(e.Damage)); });
        On("If your opponent's Active Pokémon is Poisoned, heal # damage from this Pokémon.", (e, g) =>
        {
            var t = new Table(e); t.Me.Damage = N(g[0]) + 10; t.Attack().Expect(Foe(e.Damage)); Assert.Equal(N(g[0]) + 10, t.Me.Damage);
            t = new Table(e); t.Me.Damage = N(g[0]) + 10; t.Foe.StatusConditions.Add(StatusCondition.Poisoned); t.Attack().Expect(Foe(e.Damage)); Assert.Equal(10, t.Me.Damage);
        });
    }

    private static void CoinAttacks()
    {
        On("Flip a coin. If heads, this attack does # more damage.", (e, g) => HeadsTails(e, Foe(e.Damage + N(g[0])), Foe(e.Damage)));
        On("Flip # coins. This attack does # damage for each heads.", (e, g) => PerHeads(e, N(g[0]), N(g[1]), 0));
        On("Flip # coins. This attack does # more damage for each heads.", (e, g) => PerHeads(e, N(g[0]), N(g[1]), e.Damage));
        On("Flip a coin. If tails, this attack does nothing.", (e, g) => HeadsTails(e, Foe(e.Damage), ""));
        On("Flip a coin. If heads, your opponent's Active Pokémon is now %.", (e, g) => HeadsTails(e, Foe(e.Damage) + " foe.st=" + g[0], Foe(e.Damage)));
        On("Flip a coin. If heads, your opponent's Active Pokémon is now % and %.", (e, g) => HeadsTails(e, Foe(e.Damage) + " foe.st=" + Join(g), Foe(e.Damage)));
        On("Flip a coin. If heads, your opponent's Active Pokémon is now Confused. If tails, this Pokémon is now Confused.", (e, g) => HeadsTails(e, Foe(e.Damage) + " foe.st=Confused", Foe(e.Damage) + " me.st=Confused"));
        On("Flip a coin. If heads, your opponent's Active Pokémon is now %. If tails, your opponent's Active Pokémon is now %.", (e, g) => HeadsTails(e, Foe(e.Damage) + " foe.st=" + g[0], Foe(e.Damage) + " foe.st=" + g[1]));
        On("Flip a coin. If tails, this attack does nothing. If heads, your opponent's Active Pokémon is now %.", (e, g) => HeadsTails(e, Foe(e.Damage) + " foe.st=" + g[0], ""));
        On("Flip a coin. If heads, this attack does # more damage. If tails, this Pokémon also does # damage to itself.", (e, g) => HeadsTails(e, Foe(e.Damage + N(g[0])), Foe(e.Damage) + " me.dmg=" + g[1]));
        On("Flip a coin. If tails, this Pokémon also does # damage to itself.", (e, g) => HeadsTails(e, Foe(e.Damage), Foe(e.Damage) + " me.dmg=" + g[0]));
        On("Flip a coin. If heads, discard a random Energy from your opponent's Active Pokémon.", (e, g) => HeadsTails(e, Foe(e.Damage) + " foe.en=fire opp.energy=fire", Foe(e.Damage), t => t.Foe.AttachedEnergy.AddRange(Times("fire", 2))));
        On("Flip a coin. If tails, discard # random Energy from this Pokémon.", (e, g) =>
        {
            new Table(e, "H").Attack().Expect(Foe(e.Damage)); var t = new Table(e, "T"); int n = t.Me.AttachedEnergy.Count; t.Attack(); Assert.Equal(n - N(g[0]), t.Me.AttachedEnergy.Count); Assert.Equal(e.Damage, t.Foe.Damage);
        });
        On("Flip a coin. If heads, discard your opponent's Active Pokémon.", (e, g) =>
        {
            new Table(e, "T").Attack().Expect(Foe(e.Damage));
            var t = new Table(e, "H"); t.Foe.AttachedEnergy.Add("fire"); t.Attack(); Assert.True(t.W.P2.Discard.Any(c => c.InstanceId == t.Foe.InstanceId), "in the discard pile"); Assert.True(t.W.P2.Active != null && t.W.P2.Active.InstanceId != t.Foe.InstanceId, "another is Active"); Assert.Equal(0, t.W.P1.Points, "discarded, not Knocked Out");
        });
        On("Flip a coin. If heads, put your opponent's Active Pokémon into their hand.", (e, g) =>
        {
            new Table(e, "T").Attack().Expect(Foe(e.Damage));
            var t = new Table(e, "H"); t.Attack(); Assert.True(t.W.P2.Hand.Any(c => c.InstanceId == t.Foe.InstanceId), "in the hand"); Assert.True(t.W.P2.Active != null && t.W.P2.Active.InstanceId != t.Foe.InstanceId, "another is Active"); Assert.Equal(0, t.W.P1.Points);
        });
        On("Flip a coin. If heads, look at a random card from your opponent's hand and shuffle it into their deck.", (e, g) => HeadsTails(e, Foe(e.Damage) + " opp.hand-=1 opp.deck+=1", Foe(e.Damage), t => { t.Put("p2", Dummy, "hand"); t.Put("p2", Dummy, "hand"); }));
        On("Flip a coin. If heads, your opponent reveals a random card from their hand and shuffles it into their deck.", (e, g) => HeadsTails(e, Foe(e.Damage) + " opp.hand-=1 opp.deck+=1", Foe(e.Damage), t => { t.Put("p2", Dummy, "hand"); t.Put("p2", Dummy, "hand"); }));
        On("Flip a coin. If heads, choose 1 of your opponent's Active Pokémon's attacks and use it as this attack.", (e, g) => HeadsTails(e, "foe.dmg=100", ""));
        On("Flip a coin. If heads, during your opponent's next turn, prevent all damage from\u2014and effects of\u2014attacks done to this Pokémon.", (e, g) =>
        {
            foreach (var heads in new[] { true, false })
            {
                var t = new Table(e, heads ? "H" : "T"); Table.Become(t.Foe, "t:Stinger"); t.Attack().Expect(Foe(e.Damage)); Assert.Equal(heads ? 0 : 100, t.Bash()); if (heads) Assert.Equal(0, t.Me.StatusConditions.Count, "effects are prevented too");
            }
            OnlyNextTurn(e, "H", Array.Empty<string>());
        });
        On("Flip a coin. If heads, during your opponent's next turn, prevent all damage done to this Pokémon by attacks.", (e, g) =>
        {
            foreach (var heads in new[] { true, false })
            {
                var t = new Table(e, heads ? "H" : "T"); Table.Become(t.Foe, "t:Stinger"); t.Attack().Expect(Foe(e.Damage)); Assert.Equal(heads ? 0 : 100, t.Bash()); if (heads) Assert.True(t.Me.StatusConditions.Contains(StatusCondition.Poisoned), "only damage is prevented");
            }
            OnlyNextTurn(e, "H", Array.Empty<string>());
        });
        On("Flip a coin. If heads, the Defending Pokémon can't attack during your opponent's next turn.", (e, g) =>
        {
            foreach (var heads in new[] { true, false }) { var t = new Table(e, heads ? "H" : "T").Attack().Expect(Foe(e.Damage)); Assert.Equal(!heads, t.Can(new AttackAction("p2", "bash"))); }
        });
        On("Flip a coin. If tails, during your next turn, this Pokémon can't attack.", (e, g) =>
        {
            foreach (var heads in new[] { true, false }) { var t = new Table(e, heads ? "H" : "T").Attack().Expect(Foe(e.Damage)); t.Pass(); Assert.Equal(heads, t.Can(new AttackAction("p1", e.Id))); }
        });
        On("Flip a coin until you get tails. This attack does # damage for each heads.", (e, g) => { foreach (int n in new[] { 0, 1, 3 }) new Table(e, Repeat('H', n) + "T").Attack().Expect(Foe(n * N(g[0]))); });
        On("Flip a coin until you get tails. This attack does # more damage for each heads.", (e, g) => { foreach (int n in new[] { 0, 1, 3 }) new Table(e, Repeat('H', n) + "T").Attack().Expect(Foe(e.Damage + n * N(g[0]))); });
        On("Flip a coin until you get tails. For each heads, discard a random Energy from your opponent's Active Pokémon.", (e, g) => { foreach (int n in new[] { 0, 1, 3 }) { var t = new Table(e, Repeat('H', n) + "T"); t.Foe.AttachedEnergy.AddRange(Times("fire", 4)); t.Attack().Expect(Foe(e.Damage), "foe.en=" + Join(Times("fire", 4 - n)), "opp.energy=" + Join(Times("fire", n))); } });
        On("Flip # coins. If both of them are heads, this attack does # more damage.", (e, g) => { new Table(e, "HH").Attack().Expect(Foe(e.Damage + N(g[1]))); new Table(e, "HT").Attack().Expect(Foe(e.Damage)); new Table(e, "TT").Attack().Expect(Foe(e.Damage)); });
        On("Flip # coins. If both of them are tails, this attack does nothing.", (e, g) => { new Table(e, "HH").Attack().Expect(Foe(e.Damage)); new Table(e, "TH").Attack().Expect(Foe(e.Damage)); new Table(e, "TT").Attack().Expect(); });
        foreach (var none in new[] { "both", "all" }) On($"Flip # coins. For each heads, discard a random Energy from your opponent's Active Pokémon. If {none} of them are tails, this attack does nothing.", (e, g) =>
        {
            for (int n = 0; n <= N(g[0]); n++) { var t = new Table(e, Repeat('H', n)); t.Foe.AttachedEnergy.AddRange(Times("fire", 4)); t.Attack().Expect(n == 0 ? "" : Foe(e.Damage), "foe.en=" + Join(Times("fire", 4 - n)), "opp.energy=" + Join(Times("fire", n))); }
        });
        On("Flip # coins. This attack does # damage for each heads. If at least 1 of them is heads, your opponent's Active Pokémon is now %.", (e, g) => { for (int n = 0; n <= N(g[0]); n++) new Table(e, Repeat('H', n)).Attack().Expect(Foe(n * N(g[1])), n > 0 ? "foe.st=" + g[2] : ""); });
        On("Flip # coins. This attack does # damage for each heads. Your opponent's Active Pokémon is now %.", (e, g) => { for (int n = 0; n <= N(g[0]); n++) new Table(e, Repeat('H', n)).Attack().Expect(Foe(n * N(g[1])), "foe.st=" + g[2]); });
        On("Flip # coins. This attack does # damage for each heads. This Pokémon is now %.", (e, g) => { for (int n = 0; n <= N(g[0]); n++) new Table(e, Repeat('H', n)).Attack().Expect(Foe(n * N(g[1])), "me.st=" + g[2]); });
        On("Flip # coins. For each heads, produce a @ Energy from your Energy Zone and attach it to this Pokémon.", (e, g) => { for (int n = 0; n <= N(g[0]); n++) { var t = new Table(e, Repeat('H', n)); var en = With(t.Me, Times(TypeOf(g[1]), n)); t.Attack().Expect(Foe(e.Damage), "me.en=" + en); } });
        On("Flip # coins. This attack also does # damage for each heads to each of your opponent's Benched Pokémon.", (e, g) => { for (int n = 0; n <= N(g[0]); n++) new Table(e, Repeat('H', n)).Attack().Expect(Foe(e.Damage), $"fa.dmg={n * N(g[1])} fb.dmg={n * N(g[1])}"); });
        On("Flip a coin for each Energy attached to this Pokémon. This attack does # damage for each heads.", (e, g) => PerFlip(e, N(g[0]), new Table(e).Me.AttachedEnergy.Count));
        On("Flip a coin for each @ Energy attached to this Pokémon. This attack does # damage for each heads.", (e, g) => PerFlip(e, N(g[1]), new Table(e).Me.AttachedEnergy.Count(x => x == TypeOf(g[0]))));
        On("Flip a coin for each Pokémon you have in play. This attack does # damage for each heads.", (e, g) => PerFlip(e, N(g[0]), 3));
    }

    private static void LastingAttacks()
    {
        On("During your opponent's next turn, this Pokémon takes -# damage from attacks.", (e, g) => { var t = new Table(e).Attack().Expect(Foe(e.Damage)); Assert.Equal(Math.Max(0, 100 - N(g[0])), t.Bash()); OnlyNextTurn(e, "", Array.Empty<string>()); });
        On("During your opponent's next turn, this Pokémon takes +# damage from attacks.", (e, g) => { var t = new Table(e).Attack().Expect(Foe(e.Damage)); Assert.Equal(100 + N(g[0]), t.Bash()); OnlyNextTurn(e, "", Array.Empty<string>()); });
        On("During your opponent's next turn, attacks used by the Defending Pokémon do -# damage.", (e, g) =>
        {
            var t = new Table(e).Attack().Expect(Foe(e.Damage)); Assert.Equal(100 - N(g[0]), t.Bash());
            t = new Table(e).Attack(); (t.W.P2.Active, t.W.P2.Bench[0]) = (t.Fa, t.Foe); Assert.Equal(100, t.Bash(), "another Pokemon is not affected"); OnlyNextTurn(e, "", Array.Empty<string>());
        });
        On("During your opponent's next turn, the Defending Pokémon can't retreat.", (e, g) =>
        {
            var t = new Table(e); t.Foe.AttachedEnergy.Add("fire"); t.Attack().Expect(Foe(e.Damage)); Assert.False(t.CanRetreat("p2"), "in the next turn");
            t.Pass(); t.End("p1"); Assert.True(t.CanRetreat("p2"), "only in that turn");
        });
        On("During your next turn, this Pokémon can't attack.", CannotAttack);
        On("This attack does # damage to 1 of your opponent's Pokémon. During your next turn, this Pokémon can't attack.", (e, g) => { var t = new Table(e); t.Attack(t.Fb).Expect("fb.dmg=" + g[0]); CannotAttack(e, g); });
        On("During your opponent's next turn, if the Defending Pokémon tries to use an attack, your opponent flips a coin. If tails, that attack doesn't happen.", (e, g) =>
        {
            foreach (var heads in new[] { true, false }) { var t = new Table(e); t.Attack().Expect(Foe(e.Damage)); t.W.Rng.Coins.Clear(); t.W.Rng.Coins.Enqueue(heads); Assert.Equal(heads ? 100 : 0, t.Bash()); }
        });
        On("During your opponent's next turn, attacks used by the Defending Pokémon cost # @ more.", (e, g) =>
        {
            var t = new Table(e).Attack().Expect(Foe(e.Damage)); Assert.False(t.Can(new AttackAction("p2", "bash")), "a free attack now costs Energy"); t.Foe.AttachedEnergy.AddRange(Times("fire", N(g[0]))); Assert.True(t.Can(new AttackAction("p2", "bash")));
        });
        On("During your opponent's next turn, attacks used by the Defending Pokémon cost 1 [C] more, and its Retreat Cost is 1 [C] more.", (e, g) =>
        {
            var t = new Table(e).Attack().Expect(Foe(e.Damage)); Assert.False(t.Can(new AttackAction("p2", "bash"))); t.Foe.AttachedEnergy.Add("fire"); Assert.True(t.Can(new AttackAction("p2", "bash")));
            Assert.False(t.CanRetreat("p2"), "Retreat Cost 2 now"); t.Foe.AttachedEnergy.Add("fire"); Assert.True(t.CanRetreat("p2"));
        });
        On("During your opponent's next turn, if this Pokémon is damaged by an attack, do # damage to the Attacking Pokémon.", (e, g) =>
        {
            var t = new Table(e).Attack().Expect(Foe(e.Damage)); int had = t.Foe.Damage; t.Bash(); Assert.Equal(had + N(g[0]), t.Foe.Damage);
        });
        On("During your next turn, this Pokémon's Overdrive Smash attack does +# damage.", NextTurnBonus);
        On("During your next turn, this Pokémon's Rolling Spin attack does +# damage.", NextTurnBonus);
        On("During your next turn, attacks used by your Pokémon do +# damage to your opponent's Active Pokémon.", (e, g) =>
        {
            var t = new Table(e).Attack().Expect(Foe(e.Damage)); t.Pass(); int had = t.Foe.Damage; (t.W.P1.Active, t.W.P1.Bench[0]) = (t.A, t.Me); t.Ready(); t.W.Engine.Act(new AttackAction("p1", "bash")); Assert.Equal(had + 100 + N(g[0]), t.Foe.Damage, "another of your Pokemon");
        });
        On("If the Defending Pokémon is a Basic Pokémon, it can't attack during your opponent's next turn.", (e, g) =>
        {
            var t = new Table(e).Attack().Expect(Foe(e.Damage)); Assert.False(t.Can(new AttackAction("p2", "bash")));
            t = new Table(e); Table.Become(t.Foe, "t:Stage1"); t.Attack().Expect(Foe(e.Damage)); Assert.True(t.Can(new AttackAction("p2", "bash")), "a Stage 1 can");
        });
        On("During your opponent's next turn, they can't play any Pokémon from their hand to evolve their Pokémon.", (e, g) =>
        {
            var t = new Table(e); var next = t.Put("p2", "t:Stage1", "hand"); t.Foe.TurnPlayed = 1; t.Fa.TurnPlayed = 1; t.Attack().Expect(Foe(e.Damage)); var evolve = new EvolvePokemonAction("p2", t.Fa.InstanceId, next.InstanceId); Assert.False(t.Can(evolve));
            t.Pass(); t.End("p1"); Assert.True(t.Can(evolve), "only in that turn");
        });
        On("During your opponent's next turn, they can't play any Trainer cards from their hand.", (e, g) =>
        {
            var t = new Table(e); var cards = new[] { "t:Gadget", "t:Helper", "t:Charm", "t:Park" }.Select(k => t.Put("p2", k, "hand")).ToList(); t.Attack().Expect(Foe(e.Damage));
            foreach (var c in cards) Assert.False(t.W.Engine.GenerateLegalActions("p2").OfType<PlayTrainerAction>().Any(a => a.HandCardInstanceId == c.InstanceId), c.DefinitionKey);
        });
        On("At the end of your opponent's next turn, do # damage to the Defending Pokémon.", (e, g) =>
        {
            var t = new Table(e).Attack().Expect(Foe(e.Damage)); int had = t.Foe.Damage; t.Pass(); Assert.Equal(had + N(g[0]), t.Foe.Damage); t.End("p1"); t.Pass(); Assert.Equal(had + N(g[0]), t.Foe.Damage, "once");
        });
    }

    private static void RareAttacks()
    {
        On("1 Special Condition from among Asleep, Burned, Confused, Paralyzed, and Poisoned is chosen at random, and your opponent's Active Pokémon is now affected by that Special Condition. Any Special Conditions already affecting that Pokémon will not be chosen.", (e, g) => RandomCondition(e, false, Conditions));
        On("1 attack from among the Pokémon in your opponent's hand and deck is chosen at random, and you use the chosen attack as this attack.", (e, g) => { var t = new Table(e); t.Put("p2", Dummy, "hand"); t.Attack().Expect("foe.dmg=100"); });
        On("1 of your opponent's Benched Pokémon is chosen at random # times. For each time a Pokémon was chosen, also do # damage to it.", (e, g) =>
        {
            var t = new Table(e); foreach (var p in new[] { 1, 0, 1 }) t.W.Rng.Picks.Enqueue(p); t.Attack();
            Assert.Equal(N(g[0]) * N(g[1]), t.Hits(t.Fa) + t.Hits(t.Fb)); Assert.Equal(0, t.Asked);
        });
        On("1 other Pokémon (either yours or your opponent's) is chosen at random 1 time. Do # damage to the chosen Pokémon.", (e, g) =>
        {
            var hit = new HashSet<string>(); for (int i = 0; i < 6; i++) { var t = new Table(e); t.W.Rng.Picks.Enqueue(i); t.Attack(); Assert.Equal(0, t.Hits(t.Me), "never itself"); foreach (var (n, c) in new[] { ("a", t.A), ("b", t.B), ("foe", t.Foe), ("fa", t.Fa), ("fb", t.Fb) }) if (t.Hits(c) == N(g[0])) hit.Add(n); }
            Assert.Equal(5, hit.Count, string.Join(",", hit));
        });
        On("Before doing damage, discard all Pokémon Tools from your opponent's Active Pokémon.", ToolsOff);
        On("Discard all Pokémon Tools from your opponent's Active Pokémon.", ToolsOff);
        On("Change the type of the next Energy that will be generated for your opponent to 1 of the following at random: @,@,@,@,@,@,@, or @.", (e, g) =>
        {
            var made = new HashSet<string>(); for (int i = 0; i < 8; i++) { var t = new Table(e); t.W.Rng.Picks.Enqueue(i); t.W.Rng.Ints.Enqueue(i); t.Attack().Expect(Foe(e.Damage)); made.Add(t.W.P2.NextEnergy!); }
            Assert.True(made.Count == 8 && made.SetEquals(g.Select(TypeOf)), "made: " + string.Join(",", made));
        });
        On("Discard a Stadium in play.", (e, g) => { new Table(e).Attack().Expect(Foe(e.Damage)); var t = new Table(e); var card = t.Put("p2", "t:Park", "hand"); t.W.P2.Hand.Remove(card); t.W.S.StadiumInPlay = new StadiumInPlay { InstanceId = card.InstanceId, OwnerId = "p2", DefinitionKey = card.DefinitionKey }; t.Attack().Expect(Foe(e.Damage), "stadium= opp.discard+=1"); });
        On("Discard a card from your hand. If you can't, this attack does nothing.", (e, g) =>
        {
            new Table(e).Attack().Expect(); var t = new Table(e); t.Put("p1", Dummy, "hand"); var mine = t.Put("p1", "t:Gadget", "hand"); t.Attack(mine).Expect(Foe(e.Damage), "own.hand-=1 own.discard+=1"); Assert.Equal(mine.InstanceId, t.W.P1.Discard.Single().InstanceId);
        });
        On("Discard a random Item card from your opponent's hand.", (e, g) =>
        {
            var t = new Table(e); t.Put("p2", Dummy, "hand"); t.Put("p2", "t:Helper", "hand"); t.Attack().Expect(Foe(e.Damage));
            t = new Table(e); t.Put("p2", Dummy, "hand"); t.Put("p2", "t:Gadget", "hand"); t.Attack().Expect(Foe(e.Damage), "opp.hand-=1 opp.discard+=1"); Assert.Equal("t:Gadget", t.W.P2.Discard.Single().DefinitionKey);
        });
        On("You may discard 1 of your Benched Basic @ Pokémon. If you do, this attack does # more damage.", (e, g) =>
        {
            new Table(e).Attack().Expect(Foe(e.Damage));
            Table New() { var t = new Table(e); Table.Become(t.B, "t:Dummy " + TypeOf(g[0])); return t; }
            var yes = New(); yes.Attack(yes.B).Expect(Foe(e.Damage + N(g[1])), "b.at=ownDiscard own.bench-=1 own.discard+=1");
            var o = New(); o.Offered(); var no = o.Answers().Single(a => !a.Response.GetInstanceIds().Any()); o.W.Engine.Act(no); o.Expect(Foe(e.Damage));
        });
        On("You may discard any number of your Benched @ Pokémon. This attack does # more damage for each Benched Pokémon you discarded in this way.", (e, g) =>
        {
            new Table(e).Attack().Expect(Foe(e.Damage)); var t = new Table(e); foreach (var c in new[] { t.A, t.B }) Table.Become(c, "t:Dummy " + TypeOf(g[0])); t.Offered(); var totals = new HashSet<int>();
            foreach (var a in t.Answers()) { var c = t.W.Engine.Fork(); c.Act(a); int gone = 2 - c.State.Player("p1").Bench.Count(x => x != null); Assert.Equal(e.Damage + gone * N(g[1]), c.State.Player("p2").Active!.Damage); totals.Add(gone); }
            Check.Seq(new[] { 0, 1, 2 }, totals.Order(), "none, one or both");
        });
        On("You may shuffle this Pokémon and all attached cards into your deck.", (e, g) =>
        {
            var t = new Table(e); t.Offered(); int asked = t.Answers().Count; Assert.Equal(2, asked, "yes or no"); var ends = new HashSet<string>();
            foreach (var a in t.Answers()) { var c = t.W.Engine.Fork(); c.Act(a); while (c.State.PendingChoice != null) c.Act(c.GenerateLegalActions(c.State.PendingChoice.PlayerId).OfType<SubmitChoiceAction>().First()); var p = c.State.Player("p1"); Assert.Equal(e.Damage, c.State.Player("p2").Active!.Damage); ends.Add(p.Deck.Any(x => x.InstanceId == t.Me.InstanceId) ? "deck" : p.Active!.InstanceId == t.Me.InstanceId ? "stays" : "?"); }
            Check.Seq(new[] { "deck", "stays" }, ends.Order());
        });
        On("Your opponent reveals a random card from their hand and shuffles it into their deck. Shuffle this Pokémon into your deck.", (e, g) => { var t = new Table(e); t.Put("p2", Dummy, "hand"); t.Attack(); Assert.Equal(e.Damage, t.Foe.Damage); Assert.Equal(1, t.W.P2.Hand.Count, "one in, one drawn"); Assert.Equal(6, t.W.P2.Deck.Count); Assert.True(t.W.P1.Deck.Any(c => c.InstanceId == t.Me.InstanceId)); Assert.True(t.W.P1.Active != null); });
    }

    private static void Abilities()
    {
        Always("This Pokémon takes -# damage from attacks.", (e, g) => { Assert.Equal(100 - N(g[0]), Bashed(e)); var t = new Table(e, "", "bench"); Assert.Equal(100, t.Bash(t.W.P1.Active!), "only itself"); });
        Always("This Pokémon takes -# damage from attacks from @ or @ Pokémon.", (e, g) => { Assert.Equal(100, Bashed(e)); foreach (var s in g.Skip(1)) Assert.Equal(100 - N(g[0]) + (e.Card.Pokemon!.Weakness == TypeOf(s) ? 20 : 0), Bashed(e, t => Table.Become(t.Foe, "t:Dummy " + TypeOf(s)))); });
        Always("If this Pokémon is in the Active Spot and is damaged by an attack from your opponent's Pokémon, do # damage to the Attacking Pokémon.", (e, g) => { var t = new Table(e); t.Bash(); Assert.Equal(N(g[0]), t.Foe.Damage); });
        Always("If this Pokémon is in the Active Spot and is damaged by an attack from your opponent's Pokémon, the Attacking Pokémon is now %.", (e, g) => { var t = new Table(e); t.Bash(); Assert.Equal(g[0], t.Foe.StatusConditions.Single().ToString()); });
        Always("If this Pokémon is in the Active Spot and is Knocked Out by damage from an attack from your opponent's Pokémon, do # damage to the Attacking Pokémon.", (e, g) => { var t = new Table(e); t.Me.Damage = e.Card.Pokemon!.Hp - 10; t.Bash(); Assert.Equal(N(g[0]), t.Foe.Damage); if (e.Card.Pokemon!.Hp > 100) { t = new Table(e); t.Bash(); Assert.Equal(0, t.Foe.Damage, "not Knocked Out"); } });
        Always("If you have Arceus or Arceus ex in play, this Pokémon has no Retreat Cost.", (e, g) => Arceus(e, (t, on) => { t.Me.AttachedEnergy.Clear(); t.Ready(); Assert.Equal(on, t.CanRetreat("p1")); }));
        Always("If you have Arceus or Arceus ex in play, attacks used by this Pokémon do +# damage to your opponent's Active Pokémon.", (e, g) => Arceus(e, (t, on) => { var a = t.Me; var attack = e.Card.Pokemon!.Attacks[0]; a.AttachedEnergy.AddRange(attack.Cost.SelectMany(c => Times(c == "colorless" ? "fire" : c, 1))); t.Ready(); t.W.Rng.Coins.Clear(); t.W.Engine.Act(new AttackAction("p1", attack.Id)); Assert.Equal((attack.Damage ?? 0) + (on ? N(g[0]) : 0), t.Hits(t.Foe)); }));
        Always("If you have Arceus or Arceus ex in play, this Pokémon takes -# damage from attacks.", (e, g) => Arceus(e, (t, on) => Assert.Equal(on ? 100 - N(g[0]) : 100, t.Bash())));
        Always("This Pokémon can't be affected by any Special Conditions.", (e, g) => { var t = new Table(e); Table.Become(t.Foe, "t:Stinger"); t.Bash(); Assert.Equal(0, t.Me.StatusConditions.Count); });
        Always("Once during your turn, you may flip a coin. If heads, your opponent's Active Pokémon is now %.", (e, g) => { var t = new Table(e, "H").Use().Expect("foe.st=" + g[0]); Assert.False(t.CanUse(), "once"); new Table(e, "T").Use().Expect(); new Table(e, "H", "bench").Use().Expect("foe.st=" + g[0]); });
        Always("Once during your turn, you may heal # damage from your Active Pokémon.", (e, g) => { var t = new Table(e, "", "bench"); var act = t.W.P1.Active!; act.Damage = 100; t.A.Damage = 100; t.Use().Expect(); Assert.Equal(100 - N(g[0]), act.Damage); Assert.Equal(100, t.A.Damage); Assert.False(t.CanUse(), "once"); });
        Always("When this Pokémon is Knocked Out, flip a coin. If heads, your opponent can't get any points for it.", (e, g) => { foreach (var heads in new[] { true, false }) { var t = new Table(e, heads ? "H" : "T"); t.Me.Damage = e.Card.Pokemon!.Hp - 10; t.Bash(); Assert.Equal(heads ? 0 : e.Card.Pokemon!.KnockoutPoints ?? 1, t.W.P2.Points); } });
        Always("As long as this Pokémon is in the Active Spot, your opponent can't play any Stadium cards from their hand.", (e, g) =>
        {
            foreach (var zone in new[] { "active", "bench" }) { var t = new Table(e, "", zone); var card = t.Put("p2", "t:Park", "hand"); t.Ready("p2"); Assert.Equal(zone == "bench", t.W.Engine.GenerateLegalActions("p2").OfType<PlayTrainerAction>().Any(a => a.HandCardInstanceId == card.InstanceId), zone); }
        });
        Always("As long as this Pokémon is on your Bench, prevent all damage done to this Pokémon by attacks.", (e, g) =>
        {
            Assert.Equal(100, Bashed(e));
            var t = new Table(e, "", "bench"); t.W.Db.Get(Dummy).Pokemon!.Attacks.Add(new AttackDefinition { Id = "sweep", Cost = new(), Damage = 0, Effects = { new EffectData { Type = "Damage", Target = EffectTarget.OfKeyword("benchOpponent"), Amount = NumberOrKeyword.OfNumber(40) } } });
            t.Ready("p2"); t.W.Engine.Act(new AttackAction("p2", "sweep")); Assert.Equal(0, t.Me.Damage); Assert.Equal(40, t.A.Damage);
        });
        Always("At the end of each turn, if your opponent's Active Pokémon is Asleep, do # damage to that Pokémon.", (e, g) =>
        {
            foreach (var zone in new[] { "active", "bench" }) foreach (var player in new[] { "p1", "p2" }) { var t = new Table(e, "", zone); t.Foe.StatusConditions.Add(StatusCondition.Asleep); t.Fa.Damage = 0; t.End(player); Assert.Equal(N(g[0]), t.Foe.Damage, zone + " " + player); Assert.Equal(0, t.Fa.Damage); }
            var awake = new Table(e); awake.End("p1"); Assert.Equal(0, awake.Foe.Damage);
        });
        Always("At the end of your opponent's turn, if this Pokémon is in the Active Spot, put a random card from your deck that evolves from this Pokémon onto this Pokémon to evolve it.", (e, g) =>
        {
            foreach (var (zone, player) in new[] { ("active", "p2"), ("active", "p1"), ("bench", "p2") }) { var t = new Table(e, "", zone); t.Put("p1", "t:Next", "deck"); t.End(player); Assert.Equal(zone == "active" && player == "p2" ? "t:Next" : e.Key, t.Me.DefinitionKey, zone + " " + player); }
        });
        Always("At the end of your turn, if this Pokémon is in the Active Spot, heal # damage from it.", (e, g) =>
        {
            foreach (var (zone, player) in new[] { ("active", "p1"), ("active", "p2"), ("bench", "p1") }) { var t = new Table(e, "", zone); t.Me.Damage = 50; t.End(player); Assert.Equal(zone == "active" && player == "p1" ? 50 - N(g[0]) : 50, t.Me.Damage, zone + " " + player); }
        });
        Always("If a Stadium is in play, this Pokémon has no Retreat Cost.", (e, g) => { foreach (var on in new[] { true, false }) { var t = new Table(e); if (on) t.Stadium(); t.Ready(); Assert.Equal(on, t.CanRetreat("p1")); } });
        Always("If any damage is done to this Pokémon by attacks, flip a coin. If heads, prevent that damage.", (e, g) => { Assert.Equal(0, Bashed(e, null, "H")); Assert.Equal(100, Bashed(e, null, "T")); });
        Always("If your opponent's Pokémon is Knocked Out by damage from this Pokémon's attacks, during your opponent's next turn, prevent all damage from\u2014and effects of\u2014attacks done to this Pokémon.", (e, g) =>
        {
            foreach (var ko in new[] { true, false })
            {
                var t = new Table(e); var attack = e.Card.Pokemon!.Attacks[0]; t.Me.AttachedEnergy.AddRange(attack.Cost.Select(c => c == "colorless" ? "fire" : c)); if (ko) t.Foe.Damage = 1990; Table.Become(t.Fa, "t:Stinger"); Table.Become(t.Fb, "t:Stinger"); t.Start(); t.W.Engine.Act(new AttackAction("p1", attack.Id));
                while (t.W.S.PendingChoice != null) t.W.Engine.Act(t.Answers().First());
                Assert.Equal(ko ? 1 : 0, t.W.P1.Points); Assert.Equal(ko ? 0 : 100, t.Bash()); if (ko) Assert.Equal(0, t.Me.StatusConditions.Count);
            }
        });
        Always("Once during your turn, if this Pokémon is in the Active Spot, you may heal # damage from 1 of your Pokémon.", (e, g) => { var t = new Table(e); t.A.Damage = 100; t.B.Damage = 100; t.Use(t.B).Expect(); Assert.Equal(100 - N(g[0]), t.B.Damage); Assert.Equal(100, t.A.Damage); Assert.False(t.CanUse(), "once"); var b = new Table(e, "", "bench"); b.A.Damage = 100; Assert.False(b.CanUse(), "not from the Bench"); });
        Always("Once during your turn, if this Pokémon is in the Active Spot, you may switch in 1 of your opponent's Benched Pokémon that has damage on it to the Active Spot.", (e, g) =>
        {
            var t = new Table(e); t.Fb.Damage = 10; t.Use().Expect("foe.at=oppBench fb.at=oppActive"); Assert.False(t.CanUse(), "once"); Assert.False(new Table(e).CanUse(), "nobody is damaged");
            t = new Table(e); t.Fa.Damage = 10; t.Fb.Damage = 10; Check.Seq(new[] { "fa", "fb" }, t.Offered(true).Order()); Assert.Equal("p1", t.W.S.PendingChoice!.PlayerId); t = new Table(e, "", "bench"); t.Fb.Damage = 10; Assert.False(t.CanUse(), "not from the Bench");
        });
        Always("Once during your turn, if this Pokémon is in the Active Spot, you may switch out your opponent's Active Pokémon to the Bench. (Your opponent chooses the new Active Pokémon.)", (e, g) => { var t = new Table(e); t.Use(t.Fb).Expect("foe.at=oppBench fb.at=oppActive"); Assert.False(t.CanUse(), "once"); t = new Table(e); t.Offered(true); Assert.Equal("p2", t.W.S.PendingChoice!.PlayerId); Assert.False(new Table(e, "", "bench").CanUse(), "not from the Bench"); });
        Always("Once during your turn, if this Pokémon is on your Bench, you may switch it with your Active Pokémon.", (e, g) => { var t = new Table(e, "", "bench"); var act = t.W.P1.Active!; t.Use().Expect("me.at=ownActive"); Assert.True(t.W.P1.Bench.Any(c => c.InstanceId == act.InstanceId)); Assert.False(new Table(e).CanUse(), "not from the Active Spot"); });
        Always("Once during your turn, when you play this Pokémon from your hand to evolve 1 of your Pokémon, you may flip a coin. If heads, your opponent's Active Pokémon is now %.", (e, g) => { OnEvolve(e, "H", t => Assert.Equal(g[0], t.Foe.StatusConditions.Single().ToString())); OnEvolve(e, "T", t => Assert.Equal(0, t.Foe.StatusConditions.Count)); });
        Always("Once during your turn, when you play this Pokémon from your hand to evolve 1 of your Pokémon, you may have your opponent shuffle their hand into their deck. For each remaining point that your opponent needs to win, they draw a card.", (e, g) => { foreach (int points in new[] { 0, 2 }) OnEvolve(e, "", t => Assert.Equal(3 - points, t.W.P2.Hand.Count), t => { for (int i = 0; i < 5; i++) t.Put("p2", Dummy, "hand"); Points(t, 1, points); }); });
        Always("Once during your turn, when you play this Pokémon from your hand to evolve 1 of your Pokémon, you may look at the top # cards of your deck and put all Item cards you find there into your hand. Shuffle the other cards back into your deck.", (e, g) =>
            OnEvolve(e, "", t => { Assert.Equal(2, t.W.P1.Hand.Count(c => c.DefinitionKey == "t:Gadget")); Assert.Equal(2, t.W.P1.Hand.Count); Assert.Equal(7, t.W.P1.Deck.Count); }, t => { var d = t.W.P1.Deck; foreach (var (at, key) in new[] { (0, "t:Gadget"), (1, "t:Helper"), (N(g[0]) - 1, "t:Gadget") }) d.Insert(at, new CardInstance(key, "p1")); }));
        Always("Once during your turn, when you play this Pokémon from your hand to evolve 1 of your Pokémon, you may make your opponent's Active Pokémon % and %.", (e, g) => OnEvolve(e, "", t => Check.Seq(g.Order(), t.Foe.StatusConditions.Select(s => s.ToString()).Order())));
        Always("Once during your turn, when you play this Pokémon from your hand to evolve 1 of your Pokémon, you may take a @ Energy from your Energy Zone and attach it to your Active @ Pokémon.", (e, g) =>
        {
            OnEvolve(e, "", t => Check.Seq(new[] { TypeOf(g[0]) }, t.W.P1.Active!.AttachedEnergy)); OnEvolve(e, "", t => Assert.Equal(0, t.W.P1.AllBoardPokemon().Sum(c => c.AttachedEnergy.Count), "the Active Pokemon is of another type"), null, bench: true, maybe: true);
        });
        Always("Once during your turn, when you put this Pokémon from your hand onto your Bench, you may have your opponent reveal their hand.", (e, g) =>
        {
            var t = new Table(e); t.W.P1.Bench.Clear(); (t.W.P1.Active) = t.A; t.Put("p2", Dummy, "hand"); var card = t.Put("p1", e.Key, "hand"); t.Start(); t.W.Engine.Act(new PlayBasicPokemonAction("p1", card.InstanceId)); Assert.False(t.Seen.OfType<HandRevealed>().Any(), "you may");
            t.Decide(true); Assert.True(t.Seen.OfType<HandRevealed>().Any(h => h.PlayerId == "p2" && h.ViewerId == "p1")); Assert.False(new Table(e).CanUse(), "only when it is put onto the Bench");
        });
        Always("Once during your turn, you may attach a @ Energy from your discard pile to this Pokémon. If you do, do # damage to this Pokémon.", (e, g) => { var t = new Table(e); t.W.P1.EnergyDiscard.AddRange(new[] { "water", TypeOf(g[0]) }); t.Use().Expect($"me.en={TypeOf(g[0])} me.dmg={g[1]} own.energy=water"); Assert.False(t.CanUse(), "once"); t = new Table(e); t.W.P1.EnergyDiscard.Add("water"); Assert.False(t.CanUse(), "no such Energy in the discard pile"); });
        Always("Once during your turn, you may move all @ Energy from 1 of your Benched @ Pokémon to your Active Pokémon.", (e, g) =>
        {
            var type = TypeOf(g[0]); var t = new Table(e); foreach (var c in new[] { t.A, t.B }) { Table.Become(c, "t:Dummy " + type); c.AttachedEnergy.AddRange(new[] { type, "fire", type }); } t.Use(t.B).Expect($"b.en=fire me.en={Join(type, type)}"); Assert.False(t.CanUse(), "once");
            t = new Table(e); t.B.AttachedEnergy.Add(type); Assert.False(t.CanUse(), "not a Pokemon of that type");
        });
        Always("Once during your turn, you may switch your Active @ Pokémon with 1 of your Benched Pokémon.", (e, g) => { var t = new Table(e, "", "bench"); Assert.False(t.CanUse(), "the Active Pokemon is of another type"); t = new Table(e, "", "bench"); var act = t.W.P1.Active!; Table.Become(act, "t:Dummy " + TypeOf(g[0])); t.Use(t.B).Expect("b.at=ownActive"); Assert.False(t.CanUse(), "once"); });
        Always("Once during your turn, you may use this Ability. 1 Special Condition from among Burned, Confused, and Poisoned is chosen at random, and your opponent's Active Pokémon is now affected by that Special Condition. Any Special Conditions already affecting that Pokémon will not be chosen.", (e, g) => RandomCondition(e, true, "Burned", "Confused", "Poisoned"));
        Always("When this Pokémon is first damaged by an attack after coming into play, prevent that damage.", (e, g) => { var t = new Table(e); Assert.Equal(0, t.Bash()); t.End("p1"); Assert.Equal(100, t.Bash(), "only the first time"); });
        Always("Whenever you attach an Energy from your Energy Zone to this Pokémon, put a random card from your deck that evolves from this Pokémon onto this Pokémon to evolve it.", (e, g) =>
        {
            var t = new Table(e); t.Put("p1", "t:Next", "deck"); t.W.P1.NextEnergy = "fire"; t.Ready(); t.W.Engine.Act(new AttachEnergyAction("p1", t.A.InstanceId)); Assert.Equal(e.Key, t.Me.DefinitionKey, "another Pokemon got it");
            t = new Table(e); t.Put("p1", "t:Next", "deck"); t.W.P1.NextEnergy = "fire"; t.Ready(); t.W.Engine.Act(new AttachEnergyAction("p1", t.Me.InstanceId)); Assert.Equal("t:Next", t.Me.DefinitionKey); Check.Seq(new[] { "fire" }, t.Me.AttachedEnergy);
        });
    }

    // ------------------------------------------------------------------ cases several texts share

    private static string Named(string name) => TestData.All.FindByName(name).FirstOrDefault()?.Key ?? "t:" + name;

    /// <summary>What the card's own Ability adds at the end of the turn once the opponent's Active Pokemon is Asleep (Darkrai).</summary>
    private static int BadDreams(Element e) => e.Card.Pokemon!.Abilities.Select(a => Regex.Match(Plain(a.Text?.English ?? ""), @"^At the end of each turn, if your opponent's Active Pokémon is Asleep, do (\d+) damage")).Where(m => m.Success).Sum(m => N(m.Groups[1].Value));
    private static void Points(Table t, int own, int opponent)
    {
        (t.W.P1.Points, t.W.P2.PointsConceded) = (0, 0); if (own == 1 && opponent == 0) { t.W.P1.Points = 1; t.W.P2.PointsConceded = 1; }
        t.W.P2.Points = opponent; t.W.P1.PointsConceded = opponent;
    }

    private static void BenchHit(Element e, string[] g)
    {
        var t = new Table(e); t.Attack(t.Fb).Expect(Foe(e.Damage), "fb.dmg=" + g[0]); Check.Seq(new[] { "fa", "fb" }, new Table(e).Offered().Order());
        t = new Table(e); t.W.P2.Bench.Clear(); t.Attack(); Assert.Equal(e.Damage, t.Foe.Damage, "nobody on the Bench");
    }
    /// <summary>With nobody on its own Bench the attack still does its damage.</summary>
    private static void AloneToo(Element e) { var t = new Table(e); t.W.P1.Bench.Clear(); t.Attack(); Assert.Equal(e.Damage, t.Foe.Damage, "nobody on your Bench"); }
    private static void HeadsTails(Element e, string heads, string tails, Action<Table>? arrange = null)
    {
        foreach (var (coin, expect) in new[] { ("H", heads), ("T", tails) }) { var t = new Table(e, coin); arrange?.Invoke(t); t.Attack().Coins(1).Expect(expect); }
    }
    private static void PerHeads(Element e, int coins, int each, int damage) { for (int n = 0; n <= coins; n++) new Table(e, Repeat('H', n)).Attack().Coins(coins).Expect(Foe(damage + n * each)); }
    private static void PerFlip(Element e, int each, int coins) => PerHeads(e, coins, each, 0);
    private static void Discards(Element e, params string[] energy) => Discards(e, energy, "");
    private static void Discards(Element e, string[] energy, string also)
    {
        var t = new Table(e, "", "active", energy.Concat(new[] { "darkness" }).ToArray()); var left = Without(t.Me, energy); t.Foe.AttachedEnergy.AddRange(energy); t.Attack().Expect(Foe(e.Damage), $"me.en={left} own.energy={Join(energy)}", also);
    }
    private static void DiscardsAll(Element e, string also = "") { var t = new Table(e, "", "active", "fire"); var all = With(t.Me); t.A.AttachedEnergy.Add("fire"); t.Attack().Expect(Foe(e.Damage), $"me.en= own.energy={all}", also); }
    private static void ToBench(Element e, int n, string energy, string type)
    {
        new Table(e).Attack().Expect(Foe(e.Damage)); var t = new Table(e); Table.Become(t.B, "t:Dummy " + type); t.Attack().Expect(Foe(e.Damage), "b.en=" + Join(Times(energy, n)));
        t = new Table(e); foreach (var c in new[] { t.A, t.B }) Table.Become(c, "t:Dummy " + type); t.Attack(t.B).Expect(Foe(e.Damage), "b.en=" + Join(Times(energy, n)));
    }
    private static void Extra(Element e, int n, string type, string bonus)
    {
        new Table(e, "", "active", Times(type, n - 1).Append("darkness").ToArray()).Attack().Expect(Foe(e.Damage)); new Table(e, "", "active", Times(type, n)).Attack().Expect(Foe(e.Damage), bonus);
    }
    private static void FromDeck(Element e, string key)
    {
        new Table(e).Attack().Expect(Foe(e.Damage)); var t = new Table(e); t.Put("p1", key, "deck"); t.Attack().Expect(Foe(e.Damage), "own.hand+=1 own.deck-=1"); Assert.Equal(key, t.W.P1.Hand.Single().DefinitionKey);
    }
    private static void OntoBench(Element e, int most, params string[] deck)
    {
        new Table(e).Attack().Expect(Foe(e.Damage)); var t = new Table(e); t.W.P1.Bench.Clear(); foreach (var n in deck) t.Put("p1", Named(n), "deck"); t.Attack();
        Assert.Equal(Math.Min(most, deck.Length), t.W.P1.Bench.Count); Assert.True(t.W.P1.Bench.All(c => deck.Contains(t.W.Db.Get(c.DefinitionKey).Name))); Assert.Equal(6 + deck.Length - t.W.P1.Bench.Count, t.W.P1.Deck.Count); Assert.Equal(e.Damage, t.Foe.Damage);
        t = new Table(e); t.Put("p1", Dummy, "bench"); foreach (var n in deck) t.Put("p1", Named(n), "deck"); t.Attack(); Assert.Equal(3, t.W.P1.Bench.Count, "a full Bench");
    }
    private static void ToolsOff(Element e, string[] g) { var t = new Table(e); t.Tool(t.Foe); t.Tool(t.Fa); t.Tool(t.Me); t.Attack().Expect(Foe(e.Damage), "foe.tools=0 opp.discard+=1"); }
    /// <summary>What an attack leaves on the board for the opponent's next turn is gone in the turn after that one.</summary>
    private static void OnlyNextTurn(Element e, string coins, string[] extra) { var t = new Table(e, coins, "active", extra).Attack(); t.Pass(); t.End("p1"); Assert.Equal(100, t.Bash(), "only during the opponent's next turn"); }
    private static void CannotAttack(Element e, string[] g)
    {
        var t = new Table(e).Attack(); t.Pass(); foreach (var a in e.Card.Pokemon!.Attacks) { t.Me.AttachedEnergy.AddRange(a.Cost.Select(c => c == "colorless" ? "fire" : c)); t.Ready(); Assert.False(t.Can(new AttackAction("p1", a.Id)), a.Id); }
        t.End("p1"); t.Pass(); t.Ready(); Assert.True(t.Can(new AttackAction("p1", e.Id)), "the turn after that it can");
    }
    private static void NextTurnBonus(Element e, string[] g)
    {
        var name = Regex.Match(e.Text, "this Pokémon's (.*) attack does").Groups[1].Value; var named = e.Card.Pokemon!.Attacks.Single(a => a.Name.ToString() == name || a.Id == name.ToLowerInvariant().Replace(' ', '-'));
        var t = new Table(e).Attack().Expect(Foe(e.Damage)); t.Pass(); t.Me.AttachedEnergy.AddRange(named.Cost.Select(c => c == "colorless" ? "fire" : c)); t.Ready(); int had = t.Foe.Damage; t.W.Engine.Act(new AttackAction("p1", named.Id)); while (t.W.S.PendingChoice != null) t.W.Engine.Act(t.Answers().First());
        Assert.Equal(had + named.Damage!.Value + N(g[0]), t.Foe.Damage, "next turn");
    }
    private static int Bashed(Element e, Action<Table>? arrange = null, string coins = "") { var t = new Table(e, coins); arrange?.Invoke(t); return t.Bash(); }
    private static void Arceus(Element e, Action<Table, bool> check)
    {
        check(new Table(e), false); foreach (var name in new[] { "Arceus", "Arceus ex" }) { var t = new Table(e); Table.Become(t.B, Named(name)); check(t, true); }
        var other = new Table(e); Table.Become(other.Fb, Named("Arceus")); check(other, false);
    }
    private static void RandomCondition(Element e, bool ability, params string[] among)
    {
        var got = new HashSet<string>(); for (int i = 0; i < among.Length; i++) { var t = new Table(e); t.W.Rng.Picks.Enqueue(i); t.W.Rng.Ints.Enqueue(i); if (ability) t.Use(); else t.Attack(); got.Add(t.Foe.StatusConditions.Single().ToString()); Assert.Equal(e.Damage, t.Hits(t.Foe)); }
        Check.Seq(among.Order(), got.Order());
        var had = new Table(e); had.Foe.StatusConditions.Add(StatusCondition.Burned); if (ability) had.Use(); else had.Attack(); Assert.Equal(2, had.Foe.StatusConditions.Count, "one it does not have yet");
    }
    /// <summary>Plays the card from the hand onto the Pokemon it evolves from (in the Active Spot, or on the Bench), then uses the Ability that this allows.</summary>
    private static void OnEvolve(Element e, string coins, Action<Table> check, Action<Table>? arrange = null, bool bench = false, bool maybe = false)
    {
        var t = new Table(e, coins); Assert.False(t.CanUse(), "only when it evolves from the hand");
        foreach (var yes in new[] { true, false })
        {
            t = new Table(e, coins); var before = bench ? t.B : t.Me; Table.Become(before, Named(e.Card.Pokemon!.EvolvesFrom!)); before.TurnPlayed = 1; before.AttachedEnergy.Clear(); if (bench) { t.W.P1.Active = t.A; t.W.P1.Bench.RemoveAt(0); }
            arrange?.Invoke(t); var card = t.Put("p1", e.Key, "hand"); t.Start(); t.W.Engine.Act(new EvolvePokemonAction("p1", before.InstanceId, card.InstanceId));
            if (maybe) { Assert.Equal(null, t.W.S.PendingChoice, "nothing to offer"); check(t); return; }
            t.Decide(yes); if (yes) check(t); else t.Expect("own.hand-=1", (bench ? "b" : "me") + ".is=" + e.Key);
        }
    }

    // ------------------------------------------------------------------ the tests

    /// <summary>The attacks (without text too) and Abilities of a card, with the printed facts of the reference.</summary>
    private static IEnumerable<Element> Elements(string key, JsonObject reference)
    {
        var card = TestData.All.Get(key); var id = card.Id.ToLowerInvariant();
        var printed = reference[Regex.IsMatch(id, "^p-[abc]-") ? "p" + id[2..] : id]?.AsObject() ?? throw new Exception(key + " is not in data/reference/cards.json");
        foreach (var a in card.Pokemon!.Attacks)
        {
            var p = printed["attacks"]!.AsArray().Single(x => Slug(x!["name"]!.GetValue<string>()) == a.Id)!;
            var text = Plain(p["effect"]?.GetValue<string?>() ?? "");
            bool per = Regex.IsMatch(text, @"[Tt]his attack does \d+ damage for each");
            yield return new Element(card, false, a.Id, text, per ? 0 : p["damage"] is { } d && int.TryParse(d.ToString(), out var n) ? n : 0, (p["cost"]?.GetValue<string?>() ?? "").Select(c => TypeOf(c.ToString())).ToList());
        }
        foreach (var a in card.Pokemon!.Abilities) yield return new Element(card, true, a.Id, Plain(printed["ability"]!["effect"]!.GetValue<string>()), 0, Array.Empty<string>());
    }
    private static string Slug(string name) => Regex.Replace(Plain(name).ToLowerInvariant().Replace("'", "").Replace('é', 'e'), "[^a-z0-9]+", "-").Trim('-');

    public static void RegisterAll()
    {
        var reference = new Lazy<JsonObject>(() => JsonNode.Parse(File.ReadAllText(Path.Combine(World.RepoRoot(), "data", "reference", "cards.json")))!["cards"]!.AsObject());
        foreach (var key in MissingVariantCards.Ids)
        {
            var card = TestData.All.Get(key);
            foreach (var (id, ability) in card.Pokemon!.Attacks.Select(a => (a.Id, false)).Concat(card.Pokemon!.Abilities.Select(a => (a.Id, true))))
                Test($"printed text: {card.Id} {card.Name} {id} does what its card says{(ability ? " (Ability)" : "")}", () =>
                {
                    var e = Elements(key, reference.Value).Single(x => x.Id == id && x.Ability == ability);
                    if (!ability)
                    {
                        var short1 = new Table(e);
                        if (e.Cost.Count > 0) { short1.Me.AttachedEnergy.RemoveAt(0); short1.Ready(); Assert.False(short1.Can(new AttackAction("p1", id)), "one Energy fewer does not pay for it"); }
                    }
                    if (e.Text == "") { new Table(e).Attack().Expect(Foe(e.Damage)); return; }
                    var rows = Rows.Where(r => r.Ability == ability && r.Text.IsMatch(e.Text)).ToList();
                    Assert.Equal(1, rows.Count, $"rows for the text: {e.Text}");
                    rows[0].Play(e, rows[0].Text.Match(e.Text).Groups.Cast<Group>().Skip(1).Select(x => x.Value).ToArray());
                });
        }
    }
}
