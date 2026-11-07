using System.Text.Json.Nodes;
using ReviewCards;

namespace PocketEngine.Tests;

/// <summary>
/// The review gate (docs/reviewing-cards.md): every released card has been reviewed at its current content (data/review-ledger.json), no review-needed card
/// claims to be reviewed, and the card agrees with the reference dataset on name, HP, cost, damage, text and the rest unless a reviewer waived the check with a reason.
/// </summary>
public static class ReviewLedgerTests
{
    public static IEnumerable<(string, Action)> All()
    {
        yield return ("Review gate: every released card is reviewed at its current content and agrees with the reference dataset (or has a waiver with a reason)", () =>
        {
            var problems = Commands.Problems(Repo.Find(World.RepoRoot()));
            Check.True(problems.Count == 0, "review problems:\n  " + string.Join("\n  ", problems.Take(20)));
        });

        yield return ("Review gate: editing a reviewed card changes its hash, so the gate notices", () =>
        {
            var repo = Repo.Find(World.RepoRoot());
            var card = repo.Cards().First(c => c.File.Status == CardStatus.Released);
            var h = Ledger.Hash(card.Card);
            var copy = card.Card.DeepClone().AsObject();
            copy["name"] = copy["name"]!.ToString() + "!";
            Check.True(h != Ledger.Hash(copy), "a changed name changes the hash");
            Check.Eq(h, Ledger.Hash(card.Card.DeepClone()), "the hash is stable");
        });
    }
}
