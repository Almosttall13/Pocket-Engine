using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace PocketEngine.Model;

/// <summary>A name for a piece of game data (the ruleset, the card database) and a SHA-256 of its content: equal hashes mean equal content.</summary>
public sealed record ContentIdentity(string Id, string Hash);

/// <summary>The hash behind <see cref="ContentIdentity"/>: SHA-256 over the compact camelCase JSON of the content, so it depends on what the data says and not on file layout.</summary>
public static class ContentHash
{
    // The content types' compile-time contracts (ContentJson.Contracts) write the same members, names and converters as reflection would,
    // so the hash is unchanged; they spare the card database's identity the reflection set-up that cost most of a match's start on a phone.
    private static readonly JsonSerializerOptions Options = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase, WriteIndented = false, Converters = { new PocketEngine.Engine.DefaultableJsonElementConverter() },
        TypeInfoResolver = ContentJson.Contracts };

    /// <summary>The same JSON form <see cref="OfJson{T}"/> hashes, as a tree, for a caller that has to assemble the hashed shape by hand.</summary>
    public static System.Text.Json.Nodes.JsonNode? ToNode<T>(T content) => JsonSerializer.SerializeToNode(content, Options);

    public static string OfText(System.Text.Json.Nodes.JsonNode root) => OfText(root.ToJsonString(Options));

    public static string OfJson<T>(T content) => OfText(JsonSerializer.Serialize(content, Options));

    public static string OfText(string text) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text))).ToLowerInvariant();
}
