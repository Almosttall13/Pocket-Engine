using PocketEngine.Engine;
using PocketEngine.Model;
using PocketEngine.App.Presentation;

namespace PocketEngine.App;

/// <summary>A client content handle. Engine definitions stay behind the App boundary.</summary>
public sealed class ContentCatalog(CardDatabase cards, Ruleset ruleset, IReadOnlyList<DeckList> decks)
{
    public int BenchSize => ruleset.Board.BenchSize;
    public IReadOnlyList<DeckHandle> Decks { get; } = Array.AsReadOnly(decks.Select(deck => new DeckHandle(deck)).ToArray());
    public MatchController CreateController(Func<long> nextSeed) => new(cards, ruleset, nextSeed);
}

public sealed class DeckHandle
{
    internal DeckList Definition { get; }
    public string DisplayName => Definition.DisplayName;
    internal DeckHandle(DeckList definition) => Definition = definition;
    public override string ToString() => DisplayName;
}

/// <summary>Verified replay inputs, owned by App rather than interpreted by the Windows view.</summary>
public sealed class ReplayContent(RecordedGame recording, Ruleset ruleset, CardDatabase cards, string viewer)
{
    public string Viewer => viewer;
    public int BenchSize => ruleset.Board.BenchSize;
    public LocalMatchReplay Begin() => new(recording, ruleset, cards, viewer);
    public BattlefieldProjector CreateProjector() => new(cards, ruleset.Board.BenchSize);
    public MatchHistory CreateHistory() => new(cards);
    public static int? DivergenceAction(Exception error) => error is ReplayDivergedException divergence ? divergence.ActionIndex : null;
}
