using System.Text.Json.Nodes;

namespace ReviewCards;

public enum Severity { Error, Warning }

public sealed record Finding(string CardId, string Check, Severity Severity, string Message)
{
    public override string ToString() => $"{CardId} [{Check}] {Message}";
}

/// <summary>The mechanical half of a review: does the card file agree with the reference on everything that can be compared by machine?</summary>
public static class Checks
{
    private static readonly Dictionary<char, string> EnergyLetters = new()
    {
        ['G'] = "grass", ['R'] = "fire", ['W'] = "water", ['L'] = "lightning", ['P'] = "psychic", ['F'] = "fighting", ['D'] = "darkness", ['M'] = "metal", ['C'] = "colorless", ['N'] = "dragon",
    };

    private static string? S(JsonNode? n) => n is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;
    private static string En(JsonNode? text) => text is JsonObject o ? S(o["en"]) ?? "" : S(text) ?? "";

    /// <summary>Findings for one card object (an element of a card file's "cards") against its reference entry (null: there is none).</summary>
    public static List<Finding> Check(JsonNode card, JsonNode? reference)
    {
        var id = S(card["id"]) ?? "?";
        var found = new List<Finding>();
        void Error(string check, string message) => found.Add(new(id, check, Severity.Error, message));
        void Same<T>(string check, T encoded, T official) { if (!EqualityComparer<T>.Default.Equals(encoded, official)) Error(check, $"the card file says {Show(encoded)}, the reference says {Show(official)}"); }
        void Text(string check, string? encoded, string? official)
        {
            if (Reference.Norm(encoded) != Reference.Norm(official))
                Error(check, $"text differs.\n      card file: {encoded}\n      reference: {official}");
        }

        if (reference == null) { found.Add(new(id, "reference", Severity.Warning, $"no reference entry (dataset id {Reference.DatasetId(id)}): nothing to compare it with")); return found; }

        Text("name", S(card["name"]), S(reference["name"]));
        var cardType = S(card["cardType"]);
        if (cardType == "pokemon" && card["pokemon"] is { } mon)
        {
            if (S(reference["type"]) != "Pokémon") { Error("kind", "the card file is a Pokémon, the reference is a Trainer"); return found; }
            Same("stage", S(mon["stage"]), (S(reference["stage"]) ?? "").ToLowerInvariant().Replace(" ", ""));
            Same("evolvesFrom", S(mon["evolvesFrom"]), S(reference["evolves_from"]));
            Same("hp", (int?)mon["hp"], (int?)reference["health"]);
            // A dual-type Pokemon (Dual Fusion) has a second type in `subtype_2`; the card file lists both, in the dataset's order.
            var refTypes = new[] { S(reference["subtype"]), S(reference["subtype_2"]) }.Where(t => !string.IsNullOrEmpty(t)).Select(t => t!.ToLowerInvariant()).ToList();
            var types = (mon["types"] as JsonArray)?.Select(S).ToList() ?? new();
            if (!types.SequenceEqual(refTypes)) Error("type", $"the card file says [{string.Join(", ", types)}], the reference says [{string.Join(", ", refTypes)}]");
            var weak = S(reference["weakness"]); weak = weak == null || weak == "none" ? null : weak.ToLowerInvariant();
            Same("weakness", S(mon["weakness"]), weak);
            Same("retreatCost", (int?)mon["retreatCost"] ?? 0, (int?)reference["retreat"] ?? 0);
            // Card tags: the dataset's `special_tags` (ancient, future, ultra_beasts, dual_type) must be the card file's `tags`, in any order. A missing tag is an error: an effect that reads it would not see this card.
            var refTags = (reference["special_tags"] as JsonArray)?.Select(S).Where(t => t != null).Select(t => t!).OrderBy(t => t, StringComparer.Ordinal).ToList() ?? new();
            var cardTags = (mon["tags"] as JsonArray)?.Select(S).Where(t => t != null).Select(t => t!).OrderBy(t => t, StringComparer.Ordinal).ToList() ?? new();
            if (!cardTags.SequenceEqual(refTags)) Error("tags", $"the card file says [{string.Join(", ", cardTags)}], the reference says [{string.Join(", ", refTags)}]");
            Same("knockoutPoints", (int?)mon["knockoutPoints"] ?? 1, (int?)reference["points"] ?? 1);

            var attacks = (mon["attacks"] as JsonArray)?.ToList() ?? new();
            var official = (reference["attacks"] as JsonArray)?.ToList() ?? new();
            if (attacks.Count != official.Count) Error("attacks", $"the card file has {attacks.Count} attack(s), the reference {official.Count}");
            for (int i = 0; i < Math.Min(attacks.Count, official.Count); i++)
            {
                var (a, r) = (attacks[i]!, official[i]!);
                var label = $"attack {i + 1} ({En(a["name"])})";
                Text($"{label} name", En(a["name"]), S(r["name"]));
                var cost = (a["cost"] as JsonArray)?.Select(S).OrderBy(x => x, StringComparer.Ordinal).ToList() ?? new();
                var officialCost = (S(r["cost"]) ?? "").Where(c => c != '0').Select(c => EnergyLetters.GetValueOrDefault(c, "?" + c)).OrderBy(x => x, StringComparer.Ordinal).ToList();
                if (!cost.SequenceEqual(officialCost)) Error($"{label} cost", $"the card file says [{string.Join(", ", cost)}], the reference says [{string.Join(", ", officialCost)}]");
                int encodedDamage = (int?)a["damage"] ?? 0, officialDamage = (int?)r["damage"] ?? 0;
                if (encodedDamage != officialDamage)
                {
                    // "Flip 4 coins: 40 damage for each heads" prints 40 on the card and is played by an effect (base damage 0): a note for the reviewer, not a disagreement.
                    bool inEffects = encodedDamage == 0 && (a["effects"] as JsonArray)?.Count > 0;
                    found.Add(new(id, $"{label} damage", inEffects ? Severity.Warning : Severity.Error,
                        $"the card file says {encodedDamage}{(inEffects ? " base damage (the effects must produce it)" : "")}, the reference says {officialDamage}"));
                }
                Text($"{label} text", En(a["text"]), S(r["effect"]));
            }

            var abilities = (mon["abilities"] as JsonArray)?.ToList() ?? new();
            var ability = reference["ability"];
            if (abilities.Count != (ability == null ? 0 : 1)) Error("abilities", $"the card file has {abilities.Count} abilit(ies), the reference {(ability == null ? 0 : 1)}");
            else if (ability != null) { Text("ability name", En(abilities[0]!["name"]), S(ability["name"])); Text("ability text", En(abilities[0]!["text"]), S(ability["effect"])); }
        }
        else if (cardType == "trainer" && card["trainer"] is { } trainer)
        {
            if (S(reference["type"]) != "Trainer") { Error("kind", "the card file is a Trainer, the reference is a Pokémon"); return found; }
            var kind = (S(trainer["kind"]) ?? "").ToLowerInvariant();
            Same("trainer kind", kind, (S(reference["subtype"]) ?? "").ToLowerInvariant());
            Text("text", En(trainer["text"]), S(reference["card_text"]));
            // "You can use this card only if ..." is a rule about PLAYING the card: without a `playCondition` the card stays a legal play while it cannot work (a Supporter spent for nothing).
            if (En(trainer["text"]).Contains("You can use this card only if", StringComparison.OrdinalIgnoreCase) && trainer["playCondition"] is null)
                found.Add(new(id, "playCondition", Severity.Warning, "the text says \"You can use this card only if ...\" but the card has no `playCondition`, so it can be played while the condition fails (put the condition in `trainer.playCondition`, not on an effect)"));
        }
        else Error("shape", $"cardType '{cardType}' has no matching body");
        return found;
    }

    private static string Show<T>(T v) => v == null ? "nothing" : v is string s ? $"'{s}'" : v.ToString()!;
}
