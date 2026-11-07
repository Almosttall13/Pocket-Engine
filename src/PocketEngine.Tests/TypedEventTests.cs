using System.Reflection;
using PocketEngine.Actions;
using PocketEngine.Events;
using PocketEngine.Model;

namespace PocketEngine.Tests;

public static class TypedEventTests
{
    private static IEnumerable<Type> EventTypes() =>
        typeof(GameEventData).Assembly.GetTypes().Where(t => t.IsSubclassOf(typeof(GameEventData)) && !t.IsAbstract).OrderBy(t => t.Name, StringComparer.Ordinal);

    public static IEnumerable<(string Name, Action Body)> All()
    {
        yield return ("Typed events: the payload is the record's properties in declaration order, camelCase; enums as their wire name; a plain null stays, an OmitWhenNull null goes", () =>
        {
            Check.Seq(new[] { "playerId", "turnNumber", "energyGenerated" }, new TurnStarted("p1", 3, null).ToPayload().Keys);
            Check.True(new TurnStarted("p1", 3, null).ToPayload().ContainsKey("energyGenerated"), "a null that is not marked OmitWhenNull is still in the payload");
            Check.Eq("action", (string)new PhaseChanged("p1", TurnPhase.Action).ToPayload()["phase"]!);
            Check.Eq("no_pokemon_to_promote", (string)new GameEnded("p1", WinReason.NoPokemonToPromote).ToPayload()["reason"]!);
            Check.Eq("supporter", (string)new TrainerPlayed("p1", "k", TrainerKind.Supporter).ToPayload()["kind"]!);
            Check.Seq(new[] { "playerId", "instanceId", "definitionKey" }, new PokemonPlayed("p1", "i", "k").ToPayload().Keys);
            Check.Seq(new[] { "playerId", "instanceId", "definitionKey", "fromEffect" }, new PokemonPlayed("p1", "i", "k", FromEffect: true).ToPayload().Keys);
            Check.Seq(new[] { "gameId", "players", "firstPlayer", "scenario" }, new GameStarted("g", new() { "a" }, "a", Scenario: true).ToPayload().Keys);
            Check.Eq(0, new BoardRevealed().ToPayload().Count);
            Check.Eq("TurnEnded", new TurnEnded("p1").EventType());
        });

        yield return ("Typed events: every event record has unique camelCase keys, no property is ever missing from its payload, and none is named like another's", () =>
        {
            var types = EventTypes().ToList();
            Check.True(types.Count >= 40, $"only {types.Count} event records found");
            Check.Eq(types.Count, types.Select(t => t.Name).Distinct().Count());
            foreach (var t in types)
            {
                var props = t.GetProperties(BindingFlags.Public | BindingFlags.Instance).Where(p => p.DeclaringType != typeof(GameEventData)).ToList();
                var keys = props.Select(p => char.ToLowerInvariant(p.Name[0]) + p.Name[1..]).ToList();
                Check.Eq(keys.Count, keys.Distinct().Count(), t.Name + " has a duplicate key");
                var required = props.Where(p => p.GetCustomAttribute<OmitWhenNullAttribute>() == null).Select(p => char.ToLowerInvariant(p.Name[0]) + p.Name[1..]).ToList();
                // Build an instance with every constructor argument at its default (null/0/false) and check the always-present keys are all there.
                var ctor = t.GetConstructors().Single();
                var args = ctor.GetParameters().Select(p => p.ParameterType.IsValueType ? Activator.CreateInstance(p.ParameterType) : null).ToArray();
                var payload = ((GameEventData)ctor.Invoke(args)).ToPayload();
                foreach (var k in required) Check.True(payload.ContainsKey(k), $"{t.Name} payload lacks '{k}'");
                foreach (var k in payload.Keys) Check.True(keys.Contains(k), $"{t.Name} payload has an unexpected '{k}'");
            }
        });

        yield return ("Typed events: in real games every logged event's typed Data and loose Payload agree, and its Type is the record's name", () =>
        {
            var w = new World();
            w.Put("p1", "Fire", "active"); w.Put("p2", "Fire", "active"); w.Engine.RebaselineInvariants();
            w.Engine.Act(new EndTurnAction("p1"));
            var log = w.Events.GetLog();
            Check.True(log.Count > 0);
            foreach (var e in log)
            {
                Check.True(e.Data != null, e.Type + " has no typed data");
                Check.Eq(e.Type, e.Data!.EventType());
                Check.Eq(System.Text.Json.JsonSerializer.Serialize(e.Data.ToPayload()), System.Text.Json.JsonSerializer.Serialize(e.Payload));
            }
            Check.True(log.Any(e => e.Data is TurnEnded { PlayerId: "p1" }), "pattern matching on the typed event works");
        });

        yield return ("Typed events: a viewer's redacted projection has no typed Data (it would leak what the payload hides); an unredacted one keeps it", () =>
        {
            var secret = new TargetsSelected("c1", null, "exactly", "supplied", "p1", 3, new object[] { "x" }, Audience: new[] { "p1" }, Redact: new() { "selected", "candidateCount" });
            var bus = new EventBus(); var evt = bus.Emit(secret);
            var mine = evt.ProjectFor("p1"); var theirs = evt.ProjectFor("p2");
            Check.True(mine.Data != null && mine.Payload.ContainsKey("selected"));
            Check.True(theirs.Data == null, "the other player's view must not carry the record");
            Check.False(theirs.Payload.ContainsKey("selected"));
            var open = bus.Emit(new TurnEnded("p1")).ProjectFor("p2");
            Check.True(open.Data is TurnEnded);
        });
    }
}
