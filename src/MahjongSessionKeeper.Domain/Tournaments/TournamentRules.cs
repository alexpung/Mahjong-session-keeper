using System.Text.Json.Serialization;
using MahjongSessionKeeper.Domain.Rules;
using MahjongSessionKeeper.Domain.Sessions;

namespace MahjongSessionKeeper.Domain.Tournaments;

public enum TournamentFormat
{
    /// <summary>Everyone plays every round; opponents repeat as little as possible.</summary>
    RoundRobin,
    /// <summary>Round-robin rounds, then the best play elimination rounds down to a final table.</summary>
    RoundRobinThenElimination,
    /// <summary>Players go out after every round until one table is left.</summary>
    Elimination,
}

/// <summary>Who goes out after an elimination round.</summary>
public enum EliminationRule
{
    /// <summary>The players with the lowest points over the whole tournament.</summary>
    LowestTotals,
    /// <summary>Those who didn't place high enough at their table in the round just played.</summary>
    RoundPlacing,
}

public enum RankingRule
{
    /// <summary>By points over all rounds.</summary>
    TotalScore,
    /// <summary>By how far a player got, and at the final table by their place there.</summary>
    Elimination,
}

/// <summary>How players get their entry.</summary>
public enum EntryMode
{
    /// <summary>One code for everyone, shown on the big screen: players enter it with their nickname.</summary>
    SharedCode,
    /// <summary>The organizer enters the names; each player enters the code made for them.</summary>
    NameList,
}

/// <summary>What the organizer chose: the game played at each table, the pairings and the ranking.</summary>
public sealed record TournamentRules
{
    public const int MaxRounds = 30;
    public const int MaxRoundMinutes = 300;

    /// <summary>The rules of each game, with a length in rounds of play: the clock is the tournament's.</summary>
    public SettingsSnapshot Game { get; init; } = new();

    public TournamentFormat Format { get; init; }

    /// <summary>The number of round-robin rounds.</summary>
    public int Rounds { get; init; } = 4;

    /// <summary>How many go on from the round robin to the elimination rounds: a multiple of 4.</summary>
    public int Qualifiers { get; init; } = 8;

    public EliminationRule Elimination { get; init; }

    /// <summary>With <see cref="EliminationRule.LowestTotals"/>: at least this many go out after each round.</summary>
    public int OutPerRound { get; init; } = 4;

    /// <summary>With <see cref="EliminationRule.RoundPlacing"/>: the first this many at each table go on.</summary>
    public int AdvancePerTable { get; init; } = 2;

    public RankingRule Ranking { get; init; }

    public const int MaxPlacePoints = 1000;

    /// <summary>
    /// What 1st to 4th place at a table count for, in tenths: they take the place of the score, which then only breaks
    /// ties. Null when the score itself counts.
    /// </summary>
    public IReadOnlyList<int>? PlacePoints { get; init; }

    /// <summary>The length of a round on the tournament clock; null for no clock.</summary>
    public int? RoundMinutes { get; init; }

    /// <summary>Hands played after the one in progress when the clock runs out.</summary>
    public int ExtraHands { get; init; }

    /// <summary>The planned times and breaks.</summary>
    public TournamentSchedule Schedule { get; init; } = new();

    /// <summary>The biggest hands on the big screen.</summary>
    public HandShowcase Showcase { get; init; } = new();

    public bool HasRoundRobin => Format != TournamentFormat.Elimination;
    public bool HasElimination => Format != TournamentFormat.RoundRobin;

    /// <summary>How long a round is: its own length if it has one, by its number first, else that of every round.</summary>
    public RoundLength LengthOf(int round, bool elimination, bool final) =>
        (Schedule.Rounds.FirstOrDefault(p => p.For == PlannedRounds.One && p.Round == round)
            ?? (final ? Schedule.Rounds.FirstOrDefault(p => p.For == PlannedRounds.Final) : null)
            ?? (elimination ? Schedule.Rounds.FirstOrDefault(p => p.For == PlannedRounds.Elimination) : null))?.Length
        ?? UsualLength;

    /// <summary>The carry-overs that can happen, with the round each comes after: not after the last round of a round robin.</summary>
    [JsonIgnore] public IReadOnlyList<(int AfterRound, int Percent)> CarryOvers =>
    [
        .. Schedule.CarryOvers.Where(c => c.AfterRound is not null || Format == TournamentFormat.RoundRobinThenElimination)
            .Select(c => (AfterRound: c.AfterRound ?? Rounds, c.Percent))
            .Where(c => HasElimination || c.AfterRound < Rounds).OrderBy(c => c.AfterRound),
    ];

    [JsonIgnore] public RoundLength UsualLength => new(RoundMinutes, ExtraHands);

    /// <summary>What is wrong with the rules; empty when they are fine.</summary>
    public IReadOnlyList<string> Validate()
    {
        var errors = new List<string>();
        try
        {
            var game = Game?.ToSettings();
            if (game is not null && game.Players != GameSession.MaxPlayers) errors.Add("Tournament games are for four players.");
            if (game?.Length is not RoundLimit) errors.Add("Set the length of a tournament game in rounds; the clock is set for the tournament.");
        }
        catch (Exception e) when (e is FormatException or OverflowException)
        {
            errors.Add(e is FormatException ? e.Message : "A session setting is out of range.");
        }
        if (!Enum.IsDefined(Format) || !Enum.IsDefined(Elimination) || !Enum.IsDefined(Ranking)) errors.Add("A tournament setting is out of range.");
        if (HasRoundRobin && Rounds is < 1 or > MaxRounds) errors.Add($"Enter 1 to {MaxRounds} tournament rounds.");
        if (Format == TournamentFormat.RoundRobinThenElimination && (Qualifiers < 4 || Qualifiers % 4 != 0 || Qualifiers > Tournament.MaxPlayers))
            errors.Add("The number of players going on to the elimination rounds must be a multiple of 4.");
        if (HasElimination && Elimination == EliminationRule.LowestTotals && OutPerRound is < 1 or > Tournament.MaxPlayers)
            errors.Add("At least one player must go out after each elimination round.");
        if (HasElimination && Elimination == EliminationRule.RoundPlacing && AdvancePerTable is < 1 or > 3)
            errors.Add("One to three players go on from each table.");
        if (Format == TournamentFormat.RoundRobin && Ranking == RankingRule.Elimination)
            errors.Add("A round robin is ranked by total score.");
        if (PlacePoints is { } places)
        {
            if (places.Count != GameSession.MaxPlayers || places.Any(p => p is < -10 * MaxPlacePoints or > 10 * MaxPlacePoints))
                errors.Add($"Enter place points from -{MaxPlacePoints} to {MaxPlacePoints} for all four places.");
            else if (places.Zip(places.Skip(1)).Any(p => p.First < p.Second)) errors.Add("A better place can't get fewer place points.");
        }
        if (RoundMinutes is < 5 or > MaxRoundMinutes) errors.Add($"Enter a round time from 5 to {MaxRoundMinutes} minutes.");
        if (ExtraHands is < 0 or > GameSession.MaxExtraHands) errors.Add("The extra hands are out of range.");
        if (Showcase is null or { AtEnd: < 0 or > HandShowcase.Most }) errors.Add("A tournament setting is out of range.");
        if (Schedule is null) errors.Add("A tournament setting is out of range.");
        else
        {
            errors.AddRange(Schedule.Validate());
            if (Schedule.CarryOvers?.All(c => c is not null) == true && CarryOvers.DistinctBy(c => c.AfterRound).Count() < CarryOvers.Count)
                errors.Add("There can be only one carry-over after a round.");
            if (Schedule.Rounds?.Any(p => p?.Length?.GameRounds is < RoundLimit.MinRounds or > RoundLimit.MaxRounds) == true)
                errors.Add($"Enter {RoundLimit.MinRounds} to {RoundLimit.MaxRounds} rounds.");
        }
        return errors;
    }
}
