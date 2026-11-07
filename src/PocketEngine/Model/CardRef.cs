namespace PocketEngine.Model;

/// <summary>One physical card: which card it is (<see cref="InstanceId"/>, unique in a game) and what it is (<see cref="DefinitionKey"/>). The card register and the conservation check work on these, not on counts of definitions.</summary>
public sealed record CardRef(string InstanceId, string DefinitionKey)
{
    public override string ToString() => $"{InstanceId} ({DefinitionKey})";
}
