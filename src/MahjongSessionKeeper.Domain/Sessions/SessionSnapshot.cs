using System.Text.Json;
using System.Text.Json.Serialization;
using MahjongSessionKeeper.Domain.Rules;
using MahjongSessionKeeper.Domain.Rules.ZungJung;

namespace MahjongSessionKeeper.Domain.Sessions;

/// <summary>
/// A session as plain data, for saving it and sending it between the phone, the server and the
/// display. <see cref="ToSession"/> checks the data, so a snapshot from outside can be trusted
/// once it has been turned back into a <see cref="GameSession"/>.
/// </summary>
public sealed record SessionSnapshot
{
    public const int CurrentVersion = 1;

    public int Version { get; init; } = CurrentVersion;
    public Guid Id { get; init; }
    public DateTimeOffset StartedAt { get; init; }
    public IReadOnlyList<string> Players { get; init; } = [];
    public SettingsSnapshot Settings { get; init; } = new();
    public IReadOnlyList<HandSnapshot> Hands { get; init; } = [];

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

        var settings = (Settings ?? throw new FormatException("The session has no settings.")).ToSettings();
        var hands = Hands.Select((h, i) => (h ?? throw new FormatException($"Hand {i + 1} is empty.")).ToRecord(i)).ToList();
        return GameSession.Restore(Id, settings, StartedAt, Players.Select(p => p.Trim()), hands);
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
    public DateTimeOffset At { get; init; }
    public int? Winner { get; init; }
    public bool SelfDrawn { get; init; }
    public int? Discarder { get; init; }
    public int HandValue { get; init; }
    public IReadOnlyList<int>? Deltas { get; init; }
    public IReadOnlyList<string>? Patterns { get; init; }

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
        if (Deltas is not { Count: GameSession.PlayerCount } || Deltas.Sum() != 0)
            throw new FormatException($"{label}: the payments must be four numbers that add up to zero.");

        return new WinRecord(Winner.Value, SelfDrawn, Discarder, HandValue, [.. Deltas], [.. Patterns ?? []], At);
    }
}
