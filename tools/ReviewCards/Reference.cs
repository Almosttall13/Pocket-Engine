using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace ReviewCards;

/// <summary>
/// The reference the encoded cards are checked against: the public dataset chase-mew/pokemon-tcg-pocket-cards (data/v5/cards.gameplay.no-image.json), trimmed to the facts a card file repeats
/// (name, kind, stage, HP, type, weakness, retreat, knockout points, attacks with cost / damage / text, ability, trainer text) and kept in <c>data/reference/cards.json</c> for the cards the repo holds.
/// It is a second opinion on what the card says, typed by someone else: a disagreement is a question for the reviewer, not proof that the card file is wrong.
/// </summary>
public static class Reference
{
    public const string Url = "https://raw.githubusercontent.com/chase-mew/pokemon-tcg-pocket-cards/main/data/v5/cards.gameplay.no-image.json";

    /// <summary>The dataset's id for a card id of the repo: lower case, and promo ids without the inner dash ("P-A-001" is "pa-001", "P-C-002" is "pc-002").</summary>
    public static string DatasetId(string cardId)
    {
        var id = cardId.ToLowerInvariant();
        return id.Length > 4 && id[0] == 'p' && id[1] == '-' && char.IsLetter(id[2]) && id[3] == '-' ? "p" + id[2] + "-" + id[4..] : id;
    }

    /// <summary>The fields of a dataset card that are kept (everything else - images, deck-builder numbers - is dropped).</summary>
    public static JsonObject Trim(JsonNode card)
    {
        var o = new JsonObject();
        foreach (var key in new[] { "id", "name", "set_code", "type", "subtype", "subtype_2", "stage", "evolves_from", "health", "retreat", "weakness", "points", "ex", "mega", "card_text", "special_tags" })
            if (card[key] is { } v) o[key] = v.DeepClone();
        if (card["ability"] is JsonObject ab && ab["exists"]?.GetValue<bool>() == true)
            o["ability"] = new JsonObject { ["name"] = ab["name"]?.DeepClone(), ["effect"] = ab["effect"]?.DeepClone() };
        if (card["attacks"] is JsonObject attacks)
        {
            var list = new JsonArray();
            foreach (var (_, a) in attacks)
                if (a?["name"] is { } name && name.GetValue<string?>() != null)
                    list.Add(new JsonObject { ["name"] = name.DeepClone(), ["cost"] = a["cost"]?.DeepClone(), ["damage"] = a["damage"]?.DeepClone(), ["effect"] = a["effect"]?.DeepClone() });
            o["attacks"] = list;
        }
        return o;
    }

    public static JsonObject Load(string path) =>
        File.Exists(path) ? JsonNode.Parse(File.ReadAllText(path))!["cards"]!.AsObject() : new JsonObject();

    public static void Save(string path, JsonObject cards)
    {
        var sorted = new JsonObject();
        foreach (var (k, v) in cards.OrderBy(kv => kv.Key, StringComparer.Ordinal)) sorted[k] = v!.DeepClone();
        var root = new JsonObject
        {
            ["source"] = "chase-mew/pokemon-tcg-pocket-cards, data/v5/cards.gameplay.no-image.json (public dataset), trimmed to the fields a card file repeats",
            ["cards"] = sorted,
        };
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, root.ToJsonString(new JsonSerializerOptions { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }) + "\n");
    }

    private static readonly (string Pattern, string Word)[] EnergyWords =
    {
        (@"\[\s*g\s*\]|\bplant\b", "grass"), (@"\[\s*r\s*\]", "fire"), (@"\[\s*w\s*\]", "water"), (@"\[\s*l\s*\]", "lightning"), (@"\[\s*p\s*\]", "psychic"),
        (@"\[\s*f\s*\]", "fighting"), (@"\[\s*d\s*\]", "darkness"), (@"\[\s*m\s*\]", "metal"), (@"\[\s*c\s*\]", "colorless"), (@"\[\s*n\s*\]", "dragon"),
    };

    /// <summary>
    /// Text compared the way a person reads it: case, spacing, punctuation, line breaks, accents, curly quotes and dashes do not count; "[G]", "Plant" and "Grass" are one word, and so are "a", "an" and "1"
    /// ("Draw a card" and "Draw 1 card" say the same). Numbers, names and every other word do count.
    /// </summary>
    public static string Norm(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return "";
        var s = System.Text.RegularExpressions.Regex.Replace(text, "<[^>]+>", " ").ToLowerInvariant();
        var d = new StringBuilder();
        foreach (var ch in s.Normalize(NormalizationForm.FormD)) if (CharUnicodeInfo.GetUnicodeCategory(ch) != UnicodeCategory.NonSpacingMark) d.Append(ch);
        s = d.ToString();
        foreach (var (pattern, word) in EnergyWords) s = System.Text.RegularExpressions.Regex.Replace(s, pattern, " " + word + " ");
        s = System.Text.RegularExpressions.Regex.Replace(s, @"\b(a|an|one)\b", "1");
        return new string(s.Where(char.IsLetterOrDigit).ToArray());
    }
}
