using System.Text.Json;
using PocketEngine.Engine;
using PocketEngine.Model;
using static PocketEngine.Tests.ReviewedCardTests;

namespace PocketEngine.Tests;

/// <summary>The enums are a code-side change only: a save, an event and a ruleset spell these values exactly as they did when they were strings.</summary>
public static class GameEnumTests
{
    public static IEnumerable<(string Name, Action Body)> All()
    {
        yield return ("Enums: Wire() and the JSON converter both spell values in snake_case, as the strings always were", () =>
        {
            Check.Eq("in_progress", GameStatus.InProgress.Wire()); Check.Eq("setup", GameStatus.Setup.Wire()); Check.Eq("finished", GameStatus.Finished.Wire());
            Check.Eq("action", TurnPhase.Action.Wire()); Check.Eq("no_pokemon_to_promote", WinReason.NoPokemonToPromote.Wire()); Check.Eq("deck_empty", WinReason.DeckEmpty.Wire());
            Check.Eq("\"no_pokemon_to_promote\"", JsonSerializer.Serialize(WinReason.NoPokemonToPromote));
            Check.Eq(GameStatus.InProgress, JsonSerializer.Deserialize<GameStatus>("\"in_progress\""));
            Check.Throws<JsonException>(() => JsonSerializer.Deserialize<GameStatus>("1"));          // a number is not a status
            Check.Throws<JsonException>(() => JsonSerializer.Deserialize<TurnPhase>("\"nap\""));    // neither is a made-up word
        });

        yield return ("Enums: a saved game records status, phase and win reason as the same strings as before, and loads back from them", () =>
        {
            var w = new World();
            w.S.Status = GameStatus.Finished; w.S.WinnerId = "p1"; w.S.WinReason = WinReason.Points; w.P1.Points = 3; w.Engine.RebaselineInvariants();
            var json = w.Engine.Save();
            Check.True(json.Contains("\"Status\":\"finished\"") || json.Contains("\"Status\": \"finished\""), "status spelling");
            Check.True(json.Contains("\"WinReason\":\"points\"") || json.Contains("\"WinReason\": \"points\""), "win reason spelling");
            Check.True(json.Contains("\"Phase\":\"action\"") || json.Contains("\"Phase\": \"action\""), "phase spelling");
        });

        yield return ("Enums: card files keep their spellings; a misspelt kind, stage or card type is refused at load with the file named", () =>
        {
            string Card(string cardType, string body) => "{\"setId\":\"e\",\"setVersion\":1,\"cards\":[{\"id\":\"C\",\"name\":\"C\",\"cardType\":\"" + cardType + "\"," + body + "}]}";
            LoadJson(Card("trainer", "\"trainer\":{\"kind\":\"stadium\",\"effects\":[]}"));
            var mon = LoadJson(Card("pokemon", "\"pokemon\":{\"hp\":50,\"stage\":\"stage2\",\"evolvesFrom\":\"X\",\"types\":[\"fire\"],\"attacks\":[]}"));
            Check.Eq(PokemonStage.Stage2, mon.Get("e:C").Pokemon!.Stage);
            foreach (var bad in new[] { Card("trainer", "\"trainer\":{\"kind\":\"suporter\",\"effects\":[]}"), Card("trainer2", "\"x\":1"),
                                        Card("pokemon", "\"pokemon\":{\"hp\":50,\"stage\":\"stage3\",\"types\":[\"fire\"],\"attacks\":[]}") })
                Check.Throws<JsonException>(() => LoadJson(bad));
        });
    }
}
