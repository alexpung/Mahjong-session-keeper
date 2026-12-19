using System.Text.Json;
using System.Text.Json.Serialization;
using MahjongSessionKeeper.Domain.Rules;
using MahjongSessionKeeper.Domain.Rules.ZungJung;
using MahjongSessionKeeper.Domain.Rules.ZungJung.Scoring;
using MahjongSessionKeeper.Domain.Tiles;

namespace MahjongSessionKeeper.Domain.Sessions;

/// <summary>
/// A session as plain data, for saving it and sending it between the phone, the server and the
/// display. <see cref="ToSession"/> checks the data, so a snapshot from outside can be trusted
/// once it has been turned back into a <see cref="GameSession"/>.
/// </summary>
public sealed record SessionSnapshot
{
    public const int CurrentVersion = 1;
    public const int MaxAdjustments = 200;

    public int Version { get; init; } = CurrentVersion;
    public Guid Id { get; init; }
    public DateTimeOffset StartedAt { get; init; }
    public IReadOnlyList<string> Players { get; init; } = [];
    public SettingsSnapshot Settings { get; init; } = new();
    public IReadOnlyList<HandSnapshot> Hands { get; init; } = [];

    /// <summary>Set when the scorekeeper ended the session early.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public DateTimeOffset? EndedEarlyAt { get; init; }

    /// <summary>When the scorekeeper moved the end of a timed session; left out otherwise.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public DateTimeOffset? EndsAt { get; init; }

    /// <summary>How the big-screen display is turned (0–3); left out when 0.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? ScreenTurn { get; init; }

    /// <summary>Penalties and corrections; left out when there are none.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<AdjustmentSnapshot>? Adjustments { get; init; }

    /// <summary>JSON options for snapshots: camelCase, enums as names.</summary>
    public static JsonSerializerOptions JsonOptions { get; } = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() },
    };

    public static SessionSnapshot From(GameSession session)
    {
        ArgumentNullException.ThrowIfNull(session);
        return new SessionSnapshot
        {
            Id = session.Id,
            StartedAt = session.StartedAt,
            Players = [.. session.Players],
            Settings = SettingsSnapshot.From(session.Settings),
            Hands = [.. session.Hands.Select(HandSnapshot.From)],
            EndedEarlyAt = session.EndedEarlyAt,
            EndsAt = session.EndsAt,
            ScreenTurn = session.ScreenTurn == 0 ? null : session.ScreenTurn,
            Adjustments = session.Adjustments.Count == 0 ? null : [.. session.Adjustments.Select(AdjustmentSnapshot.From)],
        };
    }

    /// <summary>Rebuilds the session.</summary>
    /// <exception cref="FormatException">The snapshot isn't a valid session.</exception>
    public GameSession ToSession()
    {
        if (Version != CurrentVersion) throw new FormatException($"Unsupported session version {Version}.");
        if (Id == Guid.Empty) throw new FormatException("The session has no id.");
        var nameErrors = GameSession.ValidateNames(Players);
        if (nameErrors.Count > 0) throw new FormatException(string.Join(" ", nameErrors));
        if (Hands is null) throw new FormatException("The session has no hand list.");
        if (ScreenTurn is < 0 or >= GameSession.PlayerCount) throw new FormatException("The screen turn must be 0 to 3.");

        var settings = (Settings ?? throw new FormatException("The session has no settings.")).ToSettings();
        if (EndsAt is { } end && (settings.Length is not TimeLimit || end < StartedAt || end > StartedAt.AddMinutes(TimeLimit.MaxMinutes)))
            throw new FormatException("The session's end time doesn't fit its time limit.");
        var hands = Hands.Select((h, i) => (h ?? throw new FormatException($"Hand {i + 1} is empty.")).ToRecord(i)).ToList();
        if (Adjustments?.Count > MaxAdjustments) throw new FormatException($"A session can have at most {MaxAdjustments} adjustments.");
        var adjustments = (Adjustments ?? []).Select((a, i) => (a ?? throw new FormatException($"Adjustment {i + 1} is empty.")).ToAdjustment(i)).ToList();
        return GameSession.Restore(Id, settings, StartedAt, Players.Select(p => p.Trim()), hands, EndedEarlyAt, ScreenTurn ?? 0, EndsAt, adjustments);
    }

    public string ToJson() => JsonSerializer.Serialize(this, JsonOptions);

    /// <exception cref="FormatException">The JSON isn't a snapshot.</exception>
    public static SessionSnapshot FromJson(string json)
    {
        try
        {
            return JsonSerializer.Deserialize<SessionSnapshot>(json, JsonOptions)
                ?? throw new FormatException("The session is empty.");
        }
        catch (JsonException e)
        {
            throw new FormatException("The session isn't valid JSON.", e);
        }
    }
}

/// <summary>Session settings as plain data. Fields that don't apply to the ruleset are null.</summary>
public sealed record SettingsSnapshot
{
    public RulesetKind Ruleset { get; init; }
    public int StartingScore { get; init; }
    public bool AllowNegativeScores { get; init; } = true;

    /// <summary>Set for a round-limited session.</summary>
    public int? Rounds { get; init; }

    /// <summary>Set for a time-limited session.</summary>
    public int? TimeLimitMinutes { get; init; }

    public DiscardPayout? DiscardPayout { get; init; }
    public int? DiscardCap { get; init; }
    public ChickenHandRule? ChickenHand { get; init; }

    public static SettingsSnapshot From(RulesetSettings settings) => settings switch
    {
        ZungJungSettings zj => new SettingsSnapshot
        {
            Ruleset = zj.Kind,
            StartingScore = zj.StartingScore,
            AllowNegativeScores = zj.AllowNegativeScores,
            Rounds = (zj.Length as RoundLimit)?.Rounds,
            TimeLimitMinutes = (zj.Length as TimeLimit)?.Minutes,
            DiscardPayout = zj.DiscardPayout,
            DiscardCap = zj.DiscardCap,
            ChickenHand = zj.ChickenHand,
        },
        _ => throw new NotSupportedException($"Saving {settings.Kind} settings isn't supported yet."),
    };

    public RulesetSettings ToSettings()
    {
        try
        {
            SessionLength length = (Rounds, TimeLimitMinutes) switch
            {
                ({ } rounds, null) => new RoundLimit(rounds),
                (null, { } minutes) => new TimeLimit(minutes),
                _ => throw new FormatException("The session needs either a round limit or a time limit."),
            };

            return Ruleset switch
            {
                RulesetKind.ZungJung => new ZungJungSettings
                {
                    Length = length,
                    StartingScore = StartingScore,
                    AllowNegativeScores = AllowNegativeScores,
                    DiscardPayout = Defined(DiscardPayout ?? Rules.ZungJung.DiscardPayout.DiscarderPaysExcess),
                    DiscardCap = DiscardCap ?? ZungJungSettings.DefaultDiscardCap,
                    ChickenHand = Defined(ChickenHand ?? ChickenHandRule.OnePoint),
                },
                _ => throw new FormatException($"Ruleset {Ruleset} isn't supported."),
            };
        }
        catch (ArgumentOutOfRangeException e)
        {
            throw new FormatException("A session setting is out of range.", e);
        }
    }

    private static T Defined<T>(T value) where T : struct, Enum =>
        Enum.IsDefined(value) ? value : throw new FormatException($"Unknown {typeof(T).Name} {value}.");
}

/// <summary>One hand as plain data: a win when <see cref="Winner"/> is set, otherwise a draw.</summary>
public sealed record HandSnapshot
{
    /// <summary>Far above any real hand (Zung Jung's limit is 320), low enough that totals can't overflow.</summary>
    public const int MaxHandValue = 100_000;

    public DateTimeOffset At { get; init; }
    public int? Winner { get; init; }
    public bool SelfDrawn { get; init; }
    public int? Discarder { get; init; }
    public int HandValue { get; init; }
    public IReadOnlyList<int>? Deltas { get; init; }
    public IReadOnlyList<string>? Patterns { get; init; }

    /// <summary>The winning hand, when it was captured or entered (older sessions don't have it).</summary>
    public WinDetailsSnapshot? Hand { get; init; }

    public static HandSnapshot From(HandRecord hand) => hand switch
    {
        WinRecord w => new HandSnapshot
        {
            At = w.FinishedAt,
            Winner = w.Winner,
            SelfDrawn = w.SelfDrawn,
            Discarder = w.Discarder,
            HandValue = w.HandValue,
            Deltas = [.. w.PaymentDeltas],
            Patterns = [.. w.Patterns],
            Hand = w.Details is { } d ? WinDetailsSnapshot.From(d) : null,
        },
        DrawRecord d => new HandSnapshot { At = d.FinishedAt },
        _ => throw new NotSupportedException($"Unknown hand type {hand.GetType().Name}."),
    };

    internal HandRecord ToRecord(int index)
    {
        if (Winner is null) return new DrawRecord(At);

        static bool IsSeat(int? s) => s is >= 0 and < GameSession.PlayerCount;
        var label = $"Hand {index + 1}";
        if (!IsSeat(Winner)) throw new FormatException($"{label}: the winner isn't a seat.");
        if (Discarder is not null && (!IsSeat(Discarder) || Discarder == Winner || SelfDrawn))
            throw new FormatException($"{label}: the discarder doesn't fit the win.");
        if (HandValue < 0) throw new FormatException($"{label}: the hand value is negative.");
        if (HandValue > MaxHandValue) throw new FormatException($"{label}: the hand value is too large.");
        if (Deltas is not { Count: GameSession.PlayerCount } || Deltas.Any(d => Math.Abs((long)d) > 4L * MaxHandValue) || Deltas.Sum() != 0)
            throw new FormatException($"{label}: the payments must be four numbers that add up to zero.");

        return new WinRecord(Winner.Value, SelfDrawn, Discarder, HandValue, [.. Deltas], [.. Patterns ?? []], At,
            Hand?.ToDetails(label));
    }
}

/// <summary>A winning hand as plain data. Tiles are written like "5p", "7z".</summary>
public sealed record WinDetailsSnapshot
{
    public const int MaxPatterns = 40;
    public const int MaxTextLength = 200;

    public IReadOnlyList<string> Concealed { get; init; } = [];
    public IReadOnlyList<MeldSnapshot> Melds { get; init; } = [];
    public string WinningTile { get; init; } = "";
    public IReadOnlyList<PatternSnapshot> Patterns { get; init; } = [];
    public string? Note { get; init; }

    public static WinDetailsSnapshot From(WinDetails d) => new()
    {
        Concealed = [.. d.ConcealedTiles.Select(t => t.ToString())],
        Melds = [.. d.Melds.Select(m => new MeldSnapshot(m.Kind, m.First.ToString(), m.Concealed))],
        WinningTile = d.WinningTile.ToString(),
        Patterns = [.. d.Patterns.Select(p => new PatternSnapshot(p.Number, p.Name, p.Value, p.Count))],
        Note = d.Note,
    };

    internal WinDetails ToDetails(string label)
    {
        Tile Parse(string? s) => s is not null && Tile.TryParse(s, out var t)
            ? t
            : throw new FormatException($"{label}: \"{s}\" isn't a tile.");

        if (Concealed is null || Melds is null || Patterns is null) throw new FormatException($"{label}: the hand is incomplete.");
        if (Melds.Count > 4 || Concealed.Count + 3 * Melds.Count != 14)
            throw new FormatException($"{label}: the winning hand has the wrong number of tiles.");
        if (Patterns.Count > MaxPatterns || Patterns.Any(p => p is null || (p.Name?.Length ?? 0) is 0 or > MaxTextLength || (p.Number?.Length ?? 0) > 20) ||
            (Note?.Length ?? 0) > MaxTextLength)
            throw new FormatException($"{label}: the scoring patterns aren't valid.");

        var concealed = Concealed.Select(Parse).ToList();
        var winning = Parse(WinningTile);
        if (!concealed.Contains(winning)) throw new FormatException($"{label}: the winning tile isn't in the hand.");

        var melds = Melds.Select(m =>
        {
            if (m is null || !Enum.IsDefined(m.Kind)) throw new FormatException($"{label}: a meld isn't valid.");
            var first = Parse(m.First);
            if (m.Kind == MeldKind.Chow && (first.IsHonor || first.Rank > 7)) throw new FormatException($"{label}: a chow can't start at {first}.");
            if (m.Concealed && m.Kind != MeldKind.Kong) throw new FormatException($"{label}: only a kong can be concealed.");
            return new Meld(m.Kind, first, m.Concealed);
        }).ToList();

        return new WinDetails([.. concealed], [.. melds], winning,
            [.. Patterns.Select(p => new ScoredPattern(p.Number ?? "", p.Name!, p.Value, p.Count))], Note);
    }
}

public sealed record MeldSnapshot(MeldKind Kind, string First, bool Concealed);

public sealed record PatternSnapshot(string Number, string Name, int Value, int Count);

/// <summary>A penalty or correction as plain data.</summary>
public sealed record AdjustmentSnapshot
{
    public DateTimeOffset At { get; init; }
    public int Seat { get; init; }
    public AdjustmentReason Reason { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Note { get; init; }

    public IReadOnlyList<int>? Deltas { get; init; }
    public int AfterHand { get; init; }

    /// <summary>Set when the points come off only the final score.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool AtEnd { get; init; }

    public static AdjustmentSnapshot From(PointAdjustment a) => new()
    {
        At = a.At, Seat = a.Seat, Reason = a.Reason, Note = a.Note, Deltas = [.. a.Deltas], AfterHand = a.AfterHand, AtEnd = a.AtEnd,
    };

    internal PointAdjustment ToAdjustment(int index)
    {
        var label = $"Adjustment {index + 1}";
        if (Seat is < 0 or >= GameSession.PlayerCount) throw new FormatException($"{label}: the player isn't a seat.");
        if (AfterHand < 0) throw new FormatException($"{label}: the hand count is negative.");
        if (Deltas is not { Count: GameSession.PlayerCount } || Deltas.Any(d => Math.Abs(d) > PointAdjustment.MaxAmount * GameSession.PlayerCount))
            throw new FormatException($"{label}: the points must be four numbers.");
        string? note;
        try
        {
            note = PointAdjustment.CheckNote(Reason, Note);
        }
        catch (ArgumentException e)
        {
            throw new FormatException($"{label}: {e.Message}", e);
        }
        return new PointAdjustment(Seat, Reason, note, [.. Deltas], AfterHand, At, AtEnd);
    }
}
