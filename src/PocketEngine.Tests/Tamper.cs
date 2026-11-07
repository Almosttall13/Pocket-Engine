namespace PocketEngine.Tests;

/// <summary>Definitions are init-only (a loaded card cannot change). A test that must prove the engine NOTICES a tampered card edits one anyway, through reflection, and says so here.</summary>
internal static class Tamper
{
    public static void Set(object definition, string property, object value) =>
        definition.GetType().GetProperty(property)!.GetSetMethod(nonPublic: true)!.Invoke(definition, new[] { value });
}
