using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;

namespace PocketEngine.Simulation;

/// <summary>Which pairs of decks a round robin or gauntlet plays.</summary>
public enum DeckPairs
{
    /// <summary>Each pair of decks once, mirrors included (21 for 6 decks). A pair of games swaps the seats, so each agent pilots each deck of the pair: nothing is lost by not also playing the pair the other way round.</summary>
    Unordered,
    /// <summary>Every ordered pair, mirrors included (36 for 6 decks): what `arena --matchups all` plays. Twice the games for the same coverage; kept so a run can be compared with the arena's.</summary>
    Ordered,
}

/// <summary>Two agents and the two decks they play. Agent A has seat A in the first game of every pair and seat B in the second; the decks stay with the seats.</summary>
public sealed record Matchup(string AgentA, string AgentB, string DeckA, string DeckB)
{
    /// <summary>A stable text id, `agentA|agentB|deckA|deckB`. Game seeds are derived from it, so it must not depend on what else is in the schedule.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public string Id => $"{AgentA}|{AgentB}|{DeckA}|{DeckB}";
}

/// <summary>One game to play. The two games of a pair share a seed (one coin flip, one set of shuffles) and swap the agents between the seats.</summary>
/// <param name="Game">0: agent A of the matchup plays seat A. 1: it plays seat B.</param>
public sealed record PlannedGame(string MatchupId, int Pair, int Game, long Seed, string SeatAAgent, string SeatBAgent, string DeckA, string DeckB)
{
    /// <summary>A stable id for the game within a run: `matchupId#pair.game`.</summary>
    public string Id => $"{MatchupId}#{Pair}.{Game}";
}

/// <summary>
/// What to play: a list of matchups, how many pairs of games each gets, and the master seed every game seed derives from.
/// The games are listed in a fixed order (matchups in order, then pairs, then the two games of a pair), and a game's seed depends on the master seed, its matchup id and its pair number only,
/// so adding a matchup, removing one or reordering them never changes another's games.
/// </summary>
public sealed class Schedule
{
    public IReadOnlyList<Matchup> Matchups { get; }
    public int PairsPerMatchup { get; }
    public long MasterSeed { get; }

    public Schedule(IReadOnlyList<Matchup> matchups, int pairsPerMatchup, long masterSeed)
    {
        if (matchups.Count == 0) throw new ArgumentException("A schedule needs at least one matchup", nameof(matchups));
        if (pairsPerMatchup < 1) throw new ArgumentOutOfRangeException(nameof(pairsPerMatchup), "At least one pair of games per matchup");
        foreach (var m in matchups)
            if (m.AgentA == m.AgentB) throw new ArgumentException($"Matchup {m.Id} puts an agent against itself: give the copy its own spec id", nameof(matchups));
        var dup = matchups.GroupBy(m => m.Id).FirstOrDefault(g => g.Count() > 1);
        if (dup != null) throw new ArgumentException($"Matchup {dup.Key} is listed twice", nameof(matchups));
        Matchups = matchups;
        PairsPerMatchup = pairsPerMatchup;
        MasterSeed = masterSeed;
    }

    public int GameCount => Matchups.Count * PairsPerMatchup * 2;

    /// <summary>Every game, in the fixed order.</summary>
    public IEnumerable<PlannedGame> Games()
    {
        foreach (var m in Matchups)
            for (int pair = 0; pair < PairsPerMatchup; pair++)
            {
                long seed = SeedDerivation.GameSeed(MasterSeed, m.Id, pair);
                yield return new PlannedGame(m.Id, pair, 0, seed, m.AgentA, m.AgentB, m.DeckA, m.DeckB);
                yield return new PlannedGame(m.Id, pair, 1, seed, m.AgentB, m.AgentA, m.DeckA, m.DeckB);
            }
    }

    /// <summary>Every pair of the agents (in list order) against each other, over the deck pairs.</summary>
    public static Schedule RoundRobin(IReadOnlyList<string> agentIds, IReadOnlyList<string> deckIds, DeckPairs deckPairs, int pairsPerMatchup, long masterSeed)
    {
        CheckNames(agentIds, "agent");
        if (agentIds.Count < 2) throw new ArgumentException("A round robin needs at least two agents", nameof(agentIds));
        var deckList = DeckMatchups(deckIds, deckPairs);
        var matchups = new List<Matchup>();
        for (int i = 0; i < agentIds.Count; i++)
            for (int j = i + 1; j < agentIds.Count; j++)
                foreach (var (a, b) in deckList) matchups.Add(new Matchup(agentIds[i], agentIds[j], a, b));
        return new Schedule(matchups, pairsPerMatchup, masterSeed);
    }

    /// <summary>One agent against each of a field, over the deck pairs.</summary>
    public static Schedule Gauntlet(string challengerId, IReadOnlyList<string> fieldIds, IReadOnlyList<string> deckIds, DeckPairs deckPairs, int pairsPerMatchup, long masterSeed)
    {
        CheckNames(fieldIds, "field agent");
        if (fieldIds.Count == 0) throw new ArgumentException("A gauntlet needs at least one opponent", nameof(fieldIds));
        if (fieldIds.Contains(challengerId)) throw new ArgumentException($"'{challengerId}' is both the challenger and in the field", nameof(fieldIds));
        var deckList = DeckMatchups(deckIds, deckPairs);
        var matchups = fieldIds.SelectMany(f => deckList.Select(d => new Matchup(challengerId, f, d.Item1, d.Item2))).ToList();
        return new Schedule(matchups, pairsPerMatchup, masterSeed);
    }

    private static void CheckNames(IReadOnlyList<string> names, string what)
    {
        var dup = names.GroupBy(n => n).FirstOrDefault(g => g.Count() > 1);
        if (dup != null) throw new ArgumentException($"The {what} '{dup.Key}' is listed twice");
    }

    private static List<(string, string)> DeckMatchups(IReadOnlyList<string> deckIds, DeckPairs deckPairs)
    {
        if (deckIds.Count == 0) throw new ArgumentException("At least one deck is needed", nameof(deckIds));
        CheckNames(deckIds, "deck");
        var list = new List<(string, string)>();
        for (int i = 0; i < deckIds.Count; i++)
            for (int j = deckPairs == DeckPairs.Ordered ? 0 : i; j < deckIds.Count; j++)
                list.Add((deckIds[i], deckIds[j]));
        return list;
    }
}

/// <summary>Game seeds that depend on what the game is, not on where it sits in a list.</summary>
public static class SeedDerivation
{
    /// <summary>
    /// A seed below 2^53 (so it survives a round trip through JSON read by tools that use doubles) from SHA-256 of `pocket-sim/1|master|matchupId|pair`.
    /// Part of the format of a run: changing it changes every game, so the `1` is its version.
    /// </summary>
    public static long GameSeed(long masterSeed, string matchupId, int pair)
    {
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes($"pocket-sim/1|{masterSeed}|{matchupId}|{pair}"));
        return BinaryPrimitives.ReadInt64LittleEndian(hash) & ((1L << 53) - 1);
    }
}
