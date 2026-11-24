using System.Text.Json;
using System.Text.Json.Nodes;
using PocketEngine.Model;
using PocketEngine.Util;

namespace PocketEngine.Tests;

public static class CardLocalizationTests
{
    public static IEnumerable<(string, Action)> All()
    {
        yield return ("localized display names round-trip without changing canonical gameplay lookup", () =>
        {
            var options = new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase, PropertyNameCaseInsensitive = true };
            var card = JsonSerializer.Deserialize<CardDefinition>("""
                {"id":"C1-001","name":"Bulbasaur","displayName":{"en":"Bulbasaur","es":"Bulbasaur","fr":"Bulbizarre"}}
                """, options)!;
            var db = new CardDatabase().LoadSet(new CardSetFile { SetId = "C1", Cards = new() { card } });
            Check.Eq("Bulbasaur", db.Get("C1:C1-001").Name);
            Check.Eq("Bulbizarre", card.DisplayName!.Values["fr"]);
            Check.Eq(1, db.FindByName("Bulbasaur").Count());
            Check.Eq(0, db.FindByName("Bulbizarre").Count());
            var serialized = JsonNode.Parse(JsonSerializer.Serialize(card, options))!;
            Check.Eq("Bulbizarre", serialized["displayName"]!["fr"]!.GetValue<string>());
            Check.Eq(0, CardMemberCheck.Problems(serialized.ToJsonString()).Count);
        });

        yield return ("an omitted display name does not add a null field to legacy card serialization", () =>
        {
            var options = new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };
            var card = new CardDefinition { Id = "C1-001", Name = "Bulbasaur" };
            var serialized = JsonNode.Parse(JsonSerializer.Serialize(card, options))!.AsObject();
            Check.False(serialized.ContainsKey("displayName"), "untranslated definitions retain their previous serialized shape");
            Check.True(card.DisplayName == null);
        });
    }
}
