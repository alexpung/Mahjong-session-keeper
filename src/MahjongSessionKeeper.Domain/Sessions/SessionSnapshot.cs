using System.Text.Json;
using System.Text.Json.Serialization;
using MahjongSessionKeeper.Domain.Rules;
using MahjongSessionKeeper.Domain.Rules.Custom;
using MahjongSessionKeeper.Domain.Rules.Japanese;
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

    /// <summary>How wins are announced at the table; left out when it is the default.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public WinAnnouncement? Announcement { get; init; }

    /// <summary>Penalties and corrections; left out when there are none.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<AdjustmentSnapshot>? Adjustments { get; init; }

    /// <summary>The seats someone else took during the game; left out when there are none.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<SeatChange>? SeatChanges { get; init; }

    /// <summary>Riichi: the seats that have declared riichi in the hand being played; left out when none.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<int>? Riichi { get; init; }

    /// <summary>Seated players may declare their own wins and tenpai; left out when they may not.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool PlayersDeclare { get; init; }

    /// <summary>Riichi: a draw was called and who was ready is being asked; left out otherwise.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool DrawCalled { get; init; }

    /// <summary>At a tournament table: when the round's clock runs out; left out otherwise.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public DateTimeOffset? RoundEndsAt { get; init; }

    /// <summary>At a tournament table: hands played after the one in progress when the clock runs out.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public int ExtraHands { get; init; }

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
            SeatChanges = session.SeatChanges.IsEmpty ? null : session.SeatChanges,
            Riichi = HandSnapshot.Seats(session.PendingRiichi),
            Announcement = session.Announcement == WinAnnouncement.Default ? null : session.Announcement,
            PlayersDeclare = session.PlayersDeclare,
            DrawCalled = session.DrawCalled,
            RoundEndsAt = session.RoundEndsAt,
            ExtraHands = session.ExtraHands,
        };
    }

    /// <summary>Rebuilds the session.</summary>
    /// <exception cref="FormatException">The snapshot isn't a valid session.</exception>
    public GameSession ToSession()
    {
        if (Version != CurrentVersion) throw new FormatException($"Unsupported session version {Version}.");
        if (Id == Guid.Empty) throw new FormatException("The session has no id.");
        var settings = (Settings ?? throw new FormatException("The session has no settings.")).ToSettings();
        var nameErrors = GameSession.ValidateNames(Players, settings.Players);
        if (nameErrors.Count > 0) throw new FormatException(string.Join(" ", nameErrors));
        if (Hands is null) throw new FormatException("The session has no hand list.");
        if (ScreenTurn is < 0 or >= GameSession.MaxPlayers) throw new FormatException("The screen turn must be 0 to 3.");
        if (ExtraHands is < 0 or > GameSession.MaxExtraHands) throw new FormatException("The extra hands are out of range.");
        if (Announcement is { IsValid: false }) throw new FormatException("The win screen time must be 5 to 120 seconds.");

        if (EndsAt is { } end && (settings.Length is not TimeLimit || end < StartedAt || end > StartedAt.AddMinutes(TimeLimit.MaxMinutes)))
            throw new FormatException("The session's end time doesn't fit its time limit.");
        var hands = Hands.Select((h, i) => (h ?? throw new FormatException($"Hand {i + 1} is empty.")).ToRecord(i, settings)).ToList();
        if (Adjustments?.Count > MaxAdjustments) throw new FormatException($"A session can have at most {MaxAdjustments} adjustments.");
        var adjustments = (Adjustments ?? []).Select((a, i) => (a ?? throw new FormatException($"Adjustment {i + 1} is empty.")).ToAdjustment(i, settings.Players)).ToList();
        if (settings is not JapaneseSettings && (Riichi is { Count: > 0 } || DrawCalled || hands.Any(h => h is WinRecord { HanFu: not null } or DrawRecord { Abortive: true })))
            throw new FormatException("Riichi details are only for riichi rules.");
        if (settings is CustomSettings && hands.Count > 0) throw new FormatException("Hands can't be recorded under these rules.");
        if (adjustments.Any(a => a.ToPool && (settings is not JapaneseSettings || a.AfterHand > hands.Count)))
            throw new FormatException("The penalty sticks don't fit the session.");
        if (settings is CustomSettings && adjustments.Any(a => a.DeadHand)) throw new FormatException("Hands can't be recorded under these rules.");
        if (SeatChanges is { } changes && (changes.Count > MaxAdjustments || changes.Any(c => c is not { Seat: >= 0, Hands: >= 0, Leaving.IsValid: true } || c.Seat >= settings.Players)))
            throw new FormatException("The seat changes don't fit the session.");
        var session = GameSession.Restore(Id, settings, StartedAt, Players.Select(p => p.Trim()), hands, EndedEarlyAt, ScreenTurn ?? 0, EndsAt, adjustments,
            HandSnapshot.Flags(Riichi, settings.Players, "The riichi seats"), Announcement, PlayersDeclare, DrawCalled,
            RoundEndsAt, ExtraHands, SeatChanges);
        CheckSticks(session);
        return session;
    }

    /// <summary>
    /// A hand's payments add up to zero, except for riichi sticks: a draw leaves them on the table and a win
    /// takes those left from earlier hands or put there as penalties.
    /// </summary>
    private static void CheckSticks(GameSession session)
    {
        for (var i = 0; i < session.Hands.Count; i++)
        {
            var hand = session.Hands[i];
            if (hand is WinRecord { SameDiscard: true } also &&
                (session.Settings is not JapaneseSettings { MultipleRon: not MultipleRon.HeadBump } || i == 0 ||
                 session.Hands[i - 1] is not WinRecord { Discarder: not null } before || before.Discarder != also.Discarder ||
                 also.RiichiSeats.Any(r => r) || session.Hands.Take(i + 1).Reverse().TakeWhile(h => h is WinRecord { SameDiscard: true }).Count() > session.PlayerCount - 2))
                throw new FormatException($"Hand {i + 1}: the second winner doesn't fit the hand before.");
            if (hand is DrawRecord { Nagashi: var n } nd && n.Any(x => x) &&
                (session.Settings is not JapaneseSettings { NagashiMangan: true, NagashiAsWin: false } rules ||
                 !nd.Deltas.SequenceEqual(RiichiPoints.DrawDeltas(nd.Tenpai, nd.Riichi, true, rules, n, session.PositionOf(i).Dealer))))
                throw new FormatException($"Hand {i + 1}: the nagashi mangan payments don't fit.");
            // A player in riichi was ready, unless a judge had ruled their hand dead.
            if (hand is DrawRecord { Abortive: false } draw &&
                Enumerable.Range(0, session.PlayerCount).Any(seat => draw.Riichi[seat] && !draw.Tenpai[seat] && !session.HasDeadHand(seat, i)))
                throw new FormatException($"Hand {i + 1}: the draw's payments don't fit who was ready.");
            var expected = hand switch
            {
                WinRecord => session.PositionOf(i).Pot * JapaneseSettings.RiichiStick,
                DrawRecord d => -d.Riichi.Count(r => r) * JapaneseSettings.RiichiStick,
                _ => 0,
            };
            if (hand.Deltas.Sum() != expected)
                throw new FormatException($"Hand {i + 1}: the payments must be a number for each player, adding up to zero.");
        }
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

    // Riichi settings: left out for other rules.
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public int? ReturnScore { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public int? UmaSmall { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public int? UmaLarge { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public int? RedFives { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public bool? OpenTanyao { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public bool? KiriageMangan { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public bool? KazoeYakuman { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public bool? DoubleYakuman { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public bool? DoubleWindPairFourFu { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public bool? DealerMayEndInLead { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public bool? PlayOnUntilReturnScore { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public bool? LeftoverSticksToFirst { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public bool? StackYakuman { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public int? TargetScore { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public MultipleRon? MultipleRon { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public bool? Renhou { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public LocalYaku? LocalYaku { get; init; }
    /// <summary>Chips (shuugi); left out when the table plays without.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public ChipRules? Chips { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public bool? SplitTies { get; init; }

    /// <summary>See <see cref="RulesetSettings.TiesShared"/>.</summary>
    [JsonIgnore] public bool TiesShared => Ruleset == RulesetKind.Japanese ? SplitTies == true : SplitTies != false;

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public bool? AbortiveDraws { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public bool? NagashiMangan { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public bool? NagashiAsWin { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public bool? TripleRonDraw { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public PaoRule? Pao { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public bool? PaoFourKans { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public bool? PaoPaysHonba { get; init; }

    // Three players: left out for four.
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public RiichiTable? Table { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public int? HonbaRon { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public int? HonbaTsumo { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public int? NotenPayment { get; init; }

    // Rules in the organizer's own words.
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? CustomName { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? CustomDescription { get; init; }

    public static SettingsSnapshot From(RulesetSettings settings) => settings switch
    {
        JapaneseSettings j => new SettingsSnapshot
        {
            Ruleset = j.Kind,
            StartingScore = j.StartingScore,
            AllowNegativeScores = j.AllowNegativeScores,
            Rounds = (j.Length as RoundLimit)?.Rounds,
            TimeLimitMinutes = (j.Length as TimeLimit)?.Minutes,
            ReturnScore = j.ReturnScore,
            UmaSmall = j.UmaSmall,
            UmaLarge = j.UmaLarge,
            RedFives = j.RedFives,
            OpenTanyao = j.OpenTanyao,
            KiriageMangan = j.KiriageMangan,
            KazoeYakuman = j.KazoeYakuman,
            DoubleYakuman = j.DoubleYakuman,
            DoubleWindPairFourFu = j.DoubleWindPairFourFu,
            DealerMayEndInLead = j.DealerMayEndInLead,
            PlayOnUntilReturnScore = j.PlayOnUntilReturnScore,
            LeftoverSticksToFirst = j.LeftoverSticksToFirst,
            StackYakuman = j.StackYakuman,
            TargetScore = j.TargetScore == j.ReturnScore ? null : j.TargetScore,
            MultipleRon = j.MultipleRon,
            Renhou = j.Renhou,
            Chips = j.Chips,
            LocalYaku = j.LocalYaku == Rules.Japanese.LocalYaku.None ? null : j.LocalYaku,
            SplitTies = j.SplitTies,
            AbortiveDraws = j.AbortiveDraws,
            NagashiMangan = j.NagashiMangan,
            NagashiAsWin = j.NagashiAsWin,
            TripleRonDraw = j.TripleRonDraw,
            Pao = j.Pao,
            PaoFourKans = j.PaoFourKans,
            PaoPaysHonba = j.PaoPaysHonba,
            Table = j.ThreePlayers ? j.Table : null,
            HonbaRon = j.ThreePlayers ? j.HonbaRon : null,
            HonbaTsumo = j.ThreePlayers ? j.HonbaTsumo : null,
            NotenPayment = j.ThreePlayers ? j.NotenPayment : null,
        },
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
            SplitTies = zj.SplitTies,
        },
        CustomSettings c => new SettingsSnapshot
        {
            Ruleset = c.Kind,
            StartingScore = c.StartingScore,
            AllowNegativeScores = c.AllowNegativeScores,
            Rounds = (c.Length as RoundLimit)?.Rounds,
            TimeLimitMinutes = (c.Length as TimeLimit)?.Minutes,
            CustomName = c.Name,
            CustomDescription = c.Description,
            SplitTies = c.SplitTies,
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
                    SplitTies = SplitTies ?? ZungJungSettings.Default.SplitTies,
                },
                RulesetKind.Japanese => JapaneseSettings.Default with
                {
                    Length = length,
                    StartingScore = StartingScore,
                    AllowNegativeScores = AllowNegativeScores,
                    ReturnScore = ReturnScore ?? JapaneseSettings.DefaultReturnScore,
                    UmaSmall = UmaSmall ?? JapaneseSettings.Default.UmaSmall,
                    UmaLarge = UmaLarge ?? JapaneseSettings.Default.UmaLarge,
                    RedFives = RedFives ?? JapaneseSettings.Default.RedFives,
                    OpenTanyao = OpenTanyao ?? JapaneseSettings.Default.OpenTanyao,
                    KiriageMangan = KiriageMangan ?? JapaneseSettings.Default.KiriageMangan,
                    KazoeYakuman = KazoeYakuman ?? JapaneseSettings.Default.KazoeYakuman,
                    DoubleYakuman = DoubleYakuman ?? JapaneseSettings.Default.DoubleYakuman,
                    DoubleWindPairFourFu = DoubleWindPairFourFu ?? JapaneseSettings.Default.DoubleWindPairFourFu,
                    DealerMayEndInLead = DealerMayEndInLead ?? JapaneseSettings.Default.DealerMayEndInLead,
                    PlayOnUntilReturnScore = PlayOnUntilReturnScore ?? JapaneseSettings.Default.PlayOnUntilReturnScore,
                    LeftoverSticksToFirst = LeftoverSticksToFirst ?? JapaneseSettings.Default.LeftoverSticksToFirst,
                    StackYakuman = StackYakuman ?? JapaneseSettings.Default.StackYakuman,
                    TargetScore = TargetScore ?? ReturnScore ?? JapaneseSettings.DefaultReturnScore,
                    MultipleRon = Defined(MultipleRon ?? JapaneseSettings.Default.MultipleRon),
                    Renhou = Renhou ?? JapaneseSettings.Default.Renhou,
                    Chips = Chips,
                    LocalYaku = (LocalYaku ?? 0) is var local && (local & ~Rules.Japanese.LocalYaku.All) == 0 ? local : throw new FormatException("Unknown local yaku."),
                    SplitTies = SplitTies ?? JapaneseSettings.Default.SplitTies,
                    AbortiveDraws = AbortiveDraws ?? JapaneseSettings.Default.AbortiveDraws,
                    NagashiMangan = NagashiMangan ?? JapaneseSettings.Default.NagashiMangan,
                    NagashiAsWin = NagashiAsWin ?? JapaneseSettings.Default.NagashiAsWin,
                    // Games saved before these rules could be chosen go on without them.
                    TripleRonDraw = TripleRonDraw ?? false,
                    Pao = Defined(Pao ?? PaoRule.None),
                    PaoFourKans = PaoFourKans ?? false,
                    PaoPaysHonba = PaoPaysHonba ?? true,
                    Table = Defined(Table ?? RiichiTable.FourPlayers),
                    // Four players always play the usual payments.
                    HonbaRon = Three(HonbaRon) ?? JapaneseSettings.DefaultHonbaRon,
                    HonbaTsumo = Three(HonbaTsumo) ?? JapaneseSettings.DefaultHonbaTsumo,
                    NotenPayment = Three(NotenPayment) ?? JapaneseSettings.DefaultNotenPayment,
                },
                RulesetKind.Custom => new CustomSettings
                {
                    Length = length,
                    StartingScore = StartingScore,
                    // A game that ends below zero ends by its own rules.
                    AllowNegativeScores = true,
                    SplitTies = SplitTies ?? true,
                    Name = CustomName?.Trim() is { Length: > 0 and <= CustomSettings.MaxNameLength } name ? name
                        : throw new FormatException($"Give the rules a name of up to {CustomSettings.MaxNameLength} characters."),
                    Description = CustomDescription?.Trim() is { Length: > CustomSettings.MaxDescriptionLength }
                        ? throw new FormatException($"The rules can be at most {CustomSettings.MaxDescriptionLength} characters.")
                        : CustomDescription?.Trim() ?? "",
                },
                _ => throw new FormatException($"Ruleset {Ruleset} isn't supported."),
            };
        }
        catch (ArgumentOutOfRangeException e)
        {
            throw new FormatException("A session setting is out of range.", e);
        }
    }

    private int? Three(int? value) => Table is null or RiichiTable.FourPlayers ? null : value;

    private static T Defined<T>(T value) where T : struct, Enum =>
        Enum.IsDefined(value) ? value : throw new FormatException($"Unknown {typeof(T).Name} {value}.");
}

/// <summary>One hand as plain data: a win when <see cref="Winner"/> is set, otherwise a draw.</summary>
public sealed record HandSnapshot
{
    /// <summary>Above any real hand (a dealer's six yakuman is 288,000), low enough that totals can't overflow.</summary>
    public const int MaxHandValue = 400_000;

    public DateTimeOffset At { get; init; }
    public int? Winner { get; init; }
    public bool SelfDrawn { get; init; }
    public int? Discarder { get; init; }
    public int HandValue { get; init; }
    public IReadOnlyList<int>? Deltas { get; init; }
    public IReadOnlyList<string>? Patterns { get; init; }

    /// <summary>The winning hand, when it was captured or entered (older sessions don't have it).</summary>
    public WinDetailsSnapshot? Hand { get; init; }

    // Riichi only; left out otherwise.
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public int? Han { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public int? Fu { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public int? Yakuman { get; init; }

    /// <summary>Riichi: who was liable for a yakuman (pao), and for how many of the hand's.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public int? Pao { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public int? PaoYakuman { get; init; }

    /// <summary>Riichi with chips: how many each player who pays gives the winner; left out when none.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public int Chips { get; init; }

    /// <summary>Riichi: seats that declared riichi in this hand.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public IReadOnlyList<int>? Riichi { get; init; }

    /// <summary>Riichi draws: seats that were ready.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public IReadOnlyList<int>? Tenpai { get; init; }

    /// <summary>Riichi: another winner on the same discard as the hand before (double or triple ron).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public bool SameDiscard { get; init; }

    /// <summary>Riichi draws: seats paid a nagashi mangan.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public IReadOnlyList<int>? Nagashi { get; init; }

    /// <summary>Riichi: an abortive draw.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public bool Abortive { get; init; }

    /// <summary>The seats whose flags are set, or null when none are.</summary>
    internal static IReadOnlyList<int>? Seats(System.Collections.Immutable.ImmutableArray<bool> flags) =>
        flags.IsDefaultOrEmpty || !flags.Any(f => f) ? null : [.. Enumerable.Range(0, flags.Length).Where(i => flags[i])];

    internal static bool[] Flags(IReadOnlyList<int>? seats, int players, string label)
    {
        var flags = new bool[players];
        foreach (var seat in seats ?? [])
        {
            if (seat < 0 || seat >= players || flags[seat]) throw new FormatException($"{label} must be different seats.");
            flags[seat] = true;
        }
        return flags;
    }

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
            Han = w.HanFu?.Han,
            Fu = w.HanFu?.Fu,
            Yakuman = w.HanFu is { Yakuman: > 0 } v ? v.Yakuman : null,
            Pao = w.Pao?.Seat,
            PaoYakuman = w.Pao?.Yakuman,
            Chips = w.Chips,
            Riichi = Seats(w.RiichiSeats),
            SameDiscard = w.SameDiscard,
        },
        DrawRecord d => new HandSnapshot
        {
            At = d.FinishedAt,
            Deltas = d.Deltas.Any(x => x != 0) ? [.. d.Deltas] : null,
            Riichi = Seats(d.Riichi),
            Tenpai = Seats(d.Tenpai),
            Nagashi = Seats(d.Nagashi),
            Abortive = d.Abortive,
        },
        _ => throw new NotSupportedException($"Unknown hand type {hand.GetType().Name}."),
    };

    internal HandRecord ToRecord(int index, RulesetSettings settings)
    {
        var players = settings.Players;
        bool IsSeat(int? s) => s >= 0 && s < players;
        var label = $"Hand {index + 1}";
        var riichi = Flags(Riichi, players, label + ": the riichi seats");

        if (Winner is null)
        {
            var tenpai = Flags(Tenpai, players, label + ": the ready seats");
            var nagashi = Flags(Nagashi, players, label + ": the nagashi seats");
            var deltas = Deltas is null ? new int[players] : Deltas.ToArray();
            // Nagashi payments depend on the dealer: checked with the whole session (CheckSticks).
            var fits = nagashi.Any(n => n)
                ? !Abortive
                : deltas.SequenceEqual(RiichiPoints.DrawDeltas(tenpai, riichi, !Abortive, settings as JapaneseSettings ?? JapaneseSettings.Default));
            if (!fits || (Abortive && tenpai.Any(t => t)))
                throw new FormatException($"{label}: the draw's payments don't fit who was ready.");
            return new DrawRecord(At) { Tenpai = [.. tenpai], Riichi = [.. riichi], Abortive = Abortive, Nagashi = [.. nagashi], DrawDeltas = [.. deltas] };
        }

        if (!IsSeat(Winner)) throw new FormatException($"{label}: the winner isn't a seat.");
        if (Discarder is not null && (!IsSeat(Discarder) || Discarder == Winner || SelfDrawn))
            throw new FormatException($"{label}: the discarder doesn't fit the win.");
        if (HandValue < 0) throw new FormatException($"{label}: the hand value is negative.");
        if (HandValue > MaxHandValue) throw new FormatException($"{label}: the hand value is too large.");
        if (Deltas?.Count != players || Deltas.Any(d => Math.Abs((long)d) > 4L * MaxHandValue))
            throw new FormatException($"{label}: the payments must be a number for each player, adding up to zero.");

        RiichiValue? hanFu = null;
        if (Han is not null || Fu is not null || Yakuman is not null)
        {
            hanFu = new RiichiValue(Han ?? 0, Fu ?? 0, Yakuman ?? 0);
            if (hanFu.Validate().Count > 0) throw new FormatException($"{label}: the han and fu aren't valid.");
        }
        PaoLiability? pao = null;
        if (Pao is not null || PaoYakuman is not null)
        {
            pao = new PaoLiability(Pao ?? -1, PaoYakuman ?? 0);
            if (!IsSeat(pao.Seat) || pao.Seat == Winner || pao.Seat == Discarder || pao.Yakuman < 1 || pao.Yakuman > (hanFu?.Yakuman ?? 0))
                throw new FormatException($"{label}: the liable player doesn't fit the win.");
        }
        if (Chips is < 0 or > ChipRules.MaxPerWin || (Chips > 0 && settings is not JapaneseSettings { Chips: not null }))
            throw new FormatException($"{label}: the chips don't fit the rules.");
        return new WinRecord(Winner.Value, SelfDrawn, Discarder, HandValue, [.. Deltas], [.. Patterns ?? []], At,
            Hand?.ToDetails(label), hanFu, riichi.Any(r => r) ? [.. riichi] : default, SameDiscard) { Pao = pao, Chips = Chips };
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

    /// <summary>Riichi: dora and ura-dora indicators; left out otherwise.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public IReadOnlyList<string>? Dora { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public IReadOnlyList<string>? Ura { get; init; }

    /// <summary>Riichi: the red fives in the hand, written as plain fives ("5p"), one per red tile; left out when none.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public IReadOnlyList<string>? Red { get; init; }
    /// <summary>The tile they won on is one of the red fives.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public bool RedWinning { get; init; }

    /// <summary>Riichi with three players: how many Norths were set aside as dora; left out when none.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public int North { get; init; }

    public static WinDetailsSnapshot From(WinDetails d) => new()
    {
        North = d.NorthDora,
        Dora = d.Dora.Length == 0 ? null : [.. d.Dora.Select(t => t.ToString())],
        Ura = d.Ura.Length == 0 ? null : [.. d.Ura.Select(t => t.ToString())],
        Red = d.RedFives.Length == 0 ? null : [.. d.RedFives.Select(t => t.ToString())],
        RedWinning = d.RedWinningTile,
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

        if (Dora?.Count > 5 || Ura?.Count > 5) throw new FormatException($"{label}: there are at most 5 dora indicators.");
        var red = Red?.Select(Parse).ToList() ?? [];
        var held = concealed.Concat(melds.SelectMany(m => m.Tiles)).ToList();
        if (red.Any(t => !t.IsNumber || t.Rank != 5 || red.Count(r => r == t) > held.Count(h => h == t)) ||
            (RedWinning && !red.Contains(winning)))
            throw new FormatException($"{label}: the red fives don't match the hand.");
        if (North < 0 || North + held.Count(t => t == Tile.Wind(4)) > 4) throw new FormatException($"{label}: there are only 4 Norths.");
        return new WinDetails([.. concealed], [.. melds], winning,
            [.. Patterns.Select(p => new ScoredPattern(p.Number ?? "", p.Name!, p.Value, p.Count))], Note,
            Dora is null ? default : [.. Dora.Select(Parse)], Ura is null ? default : [.. Ura.Select(Parse)],
            red.Count == 0 ? default : [.. red], RedWinning) { NorthDora = North };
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

    /// <summary>Set when the points lie on the table as sticks.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool ToPool { get; init; }

    /// <summary>Set for a judge's ruling that the hand was dead; no points move.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool DeadHand { get; init; }

    /// <summary>Set for a judge's warning; no points move.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool Warning { get; init; }

    /// <summary>Whom it was given to, when someone else has taken their seat since.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public FormerPlayer? Former { get; init; }

    public static AdjustmentSnapshot From(PointAdjustment a) => new()
    {
        At = a.At, Seat = a.Seat, Reason = a.Reason, Note = a.Note, Deltas = [.. a.Deltas], AfterHand = a.AfterHand, AtEnd = a.AtEnd, ToPool = a.ToPool,
        Former = a.Former, DeadHand = a.DeadHand, Warning = a.Warning,
    };

    internal PointAdjustment ToAdjustment(int index, int players)
    {
        var label = $"Adjustment {index + 1}";
        if (Seat < 0 || Seat >= players) throw new FormatException($"{label}: the player isn't a seat.");
        if (AfterHand < 0) throw new FormatException($"{label}: the hand count is negative.");
        if (Deltas?.Count != players || Deltas.Any(d => Math.Abs(d) > PointAdjustment.MaxAmount * players))
            throw new FormatException($"{label}: the points must be a number for each player.");
        if (ToPool && (AtEnd || Deltas[Seat] >= 0 || Deltas[Seat] % JapaneseSettings.RiichiStick != 0 || Deltas.Where((d, i) => i != Seat).Any(d => d != 0)))
            throw new FormatException($"{label}: the sticks are 1,000 points each, from one player.");
        if (DeadHand && (AtEnd || ToPool || Deltas.Any(d => d != 0)))
            throw new FormatException($"{label}: a dead hand moves no points.");
        if (Warning && (AtEnd || ToPool || DeadHand || Deltas.Any(d => d != 0)))
            throw new FormatException($"{label}: a warning moves no points.");
        if (Former is { IsValid: false })
            throw new FormatException($"{label}: the name isn't valid.");
        string? note;
        try
        {
            note = PointAdjustment.CheckNote(Reason, Note);
        }
        catch (ArgumentException e)
        {
            throw new FormatException($"{label}: {e.Message}", e);
        }
        return new PointAdjustment(Seat, Reason, note, [.. Deltas], AfterHand, At, AtEnd, ToPool, Former, DeadHand, Warning);
    }
}
