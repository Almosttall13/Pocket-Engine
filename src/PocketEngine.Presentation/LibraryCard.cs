namespace PocketEngine.Presentation;

/// <summary>A released card as the card browser lists it: its printed face, in one language, and where it was printed.</summary>
/// <param name="SetId">The set's id in one spelling (the card data writes both "A1a" and "A1A"): "A1a", "B", "P-A".</param>
/// <param name="Number">The card's number in its set, as printed: "033".</param>
public sealed record LibraryCard(CardPresentation Card, string SetId, string Number)
{
    /// <summary>The card's key in the card data, which is also what a deck names it by.</summary>
    public string Key => Card.DefinitionKey;
}
