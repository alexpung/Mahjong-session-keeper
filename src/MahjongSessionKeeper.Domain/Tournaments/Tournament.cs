using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using MahjongSessionKeeper.Domain.Rules;
using MahjongSessionKeeper.Domain.Rules.Custom;
using MahjongSessionKeeper.Domain.Rules.Japanese;
using MahjongSessionKeeper.Domain.Sessions;

namespace MahjongSessionKeeper.Domain.Tournaments;

/// <summary>A player's entry.</summary>
/// <param name="Code">Their own code: it gives the entry to the phone it is entered on. Not shown to others.</param>
/// <param name="Phone">The hash of the guest key of the phone playing for them, or null before one has.</param>
/// <param name="WithdrawnAfter">How many rounds had been finished when they left the tournament, or null.</param>
/// <param name="UsedCode">The code this phone entered with. It works once: only this phone may use it again.</param>
/// <param name="Substitute">A replacement player: fills a table when the entrants don't make whole ones, and isn't ranked.</param>
/// <param name="Disqualified">They didn't leave by themselves.</param>
public sealed record TournamentPlayer(int Id, string Name, string Code, string? Phone = null, int? WithdrawnAfter = null, string? UsedCode = null,
    bool Substitute = false, bool Disqualified = false)
{
    public bool HasPhone => Phone is not null;
    public bool Withdrawn => WithdrawnAfter is not null;
}

/// <summary>Someone who entered with the shared code and whom the organizer hasn't let in yet. Not a player: nobody else sees them.</summary>
/// <param name="Id">For the organizer's choice; not the number they get as a player.</param>
/// <param name="Phone">The hash of the guest key of their phone.</param>
public sealed record WaitingEntry(int Id, string Name, string Phone);

/// <summary>How a table's game ended, by seat.</summary>
/// <param name="Points">What counts for the tournament, in tenths: riichi results with uma and oka, or chips won or lost.</param>
/// <param name="Places">1 for first to 4 for last.</param>
/// <param name="Played">Something was recorded: a game that never began gives nobody a place.</param>
/// <param name="BigHands">The table's biggest hands; left out of what phones get.</param>
public sealed record TableResult(IReadOnlyList<int> Scores, IReadOnlyList<int> Points, IReadOnlyList<int> Places,
    IReadOnlyList<TableHand>? BigHands = null, bool Played = true)
{
    /// <summary>The penalties of players who were replaced at the table, by player: they aren't in <see cref="Points"/>.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyDictionary<int, int>? FormerPenalties { get; init; }

    /// <summary>What the judges gave at the table, for the record; only the organizer and the judges get it.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<TablePenalty>? Penalties { get; init; }

    public static TableResult Of(GameSession session)
    {
        var over = session.EndNow(DateTimeOffset.UnixEpoch);
        var places = new int[GameSession.PlayerCount];
        for (var i = 0; i < places.Length; i++) places[over.Placings[i]] = i + 1; // see Tournament.PlaceOf for level scores
        // Penalties come off the points only: the scores and places at the table stay.
        var penalties = session.Settings is JapaneseSettings ? session.Penalties.Select(p => p / 100) : session.Penalties.Select(p => p * 10);
        // A game nobody played a hand of counts for nothing else, not for the uma of the starting seats.
        // Under the organizer's own rules it is over once a judge has entered the scores, whatever they are.
        var played = session.Hands.Count > 0 || session.Adjustments.Any(a => a is { AtEnd: false, DeadHand: false, Warning: false }) || session is { Settings: CustomSettings, IsOver: true };
        var points = !played ? penalties.ToArray()
            : over.FinalPoints is { } final ? final.ToArray()
            : over.Scores.Zip(penalties, (s, p) => (s - over.Settings.StartingScore) * 10 + p).ToArray();
        return new TableResult([.. over.Scores], points, places, Tournaments.BigHands.Of(session), played)
        {
            FormerPenalties = session.FormerPenalties is { Count: > 0 } former ? former : null,
            Penalties = TablePenalty.Of(session) is { Count: > 0 } given ? given : null,
        };
    }
}

/// <summary>One table of a round: its game is a session of its own.</summary>
/// <param name="Code">The table's code for this round: the session's share code, for watching it.</param>
/// <param name="Seats">Player ids by seat: East, South, West, North at the start.</param>
/// <param name="Result">Set once the round is finished.</param>
public sealed record TournamentTable(int Number, Guid SessionId, string Code, IReadOnlyList<int> Seats, TableResult? Result = null);

public enum RoundState
{
    /// <summary>The pairing is out; players find their seats.</summary>
    Paired,
    Playing,
    /// <summary>The results are in.</summary>
    Finished,
}

/// <summary>The round's clock: running until <see cref="EndsAt"/>, or stopped with <see cref="Left"/> on it.</summary>
public sealed record RoundClock(TimeSpan Left, DateTimeOffset? EndsAt = null)
{
    [JsonIgnore] public bool IsRunning => EndsAt is not null;

    public TimeSpan Remaining(DateTimeOffset now) => EndsAt is { } end ? (end > now ? end - now : TimeSpan.Zero) : Left;

    public RoundClock Start(DateTimeOffset now) => IsRunning ? this : new(Left, now + Left);
    public RoundClock Stop(DateTimeOffset now) => new(Remaining(now));

    /// <summary>Adds time (or takes it off, down to none). A clock that had run out starts again from now.</summary>
    public RoundClock Add(TimeSpan time, DateTimeOffset now)
    {
        var left = Remaining(now) + time;
        if (left < TimeSpan.Zero) left = TimeSpan.Zero;
        var most = TimeSpan.FromMinutes(TournamentRules.MaxRoundMinutes);
        if (left > most) left = most;
        return new(left, IsRunning ? now + left : null);
    }
}

public sealed partial record TournamentRound
{
    public int Number { get; init; }
    public bool Elimination { get; init; }
    public bool Final { get; init; }
    public RoundState State { get; init; }
    public IReadOnlyList<TournamentTable> Tables { get; init; } = [];

    /// <summary>Players sitting this round out.</summary>
    public IReadOnlyList<int> Byes { get; init; } = [];

    /// <summary>Null when rounds aren't timed.</summary>
    public RoundClock? Clock { get; init; }

    /// <summary>The length it was paired with; null in rounds saved before rounds could differ.</summary>
    public RoundLength? Length { get; init; }

    public DateTimeOffset? StartedAt { get; init; }
    public DateTimeOffset? FinishedAt { get; init; }

    /// <summary>Players who went out after this round.</summary>
    public IReadOnlyList<int> Out { get; init; } = [];

    /// <summary>Players who had gone out in the round before, and take the places of players who left since.</summary>
    public IReadOnlyList<int> BroughtBack { get; init; } = [];

    public TournamentTable? TableOf(int player) => Tables.FirstOrDefault(t => t.Seats.Contains(player));

    /// <summary>At a table, replaced there, or sitting out in turn.</summary>
    public bool Has(int player) => Byes.Contains(player) || TableOf(player) is not null || ReplacementOf(player) is not null;
}

/// <summary>What the organizer has the big screen show.</summary>
public enum TournamentScreen
{
    /// <summary>The entry code, the pairings or the standings, whichever the tournament is at.</summary>
    Auto,
    Entry,
    Pairings,
    Standings,
    Schedule,
}

/// <param name="Points">Points in each round, in tenths; null where they didn't play.</param>
/// <param name="Score">The sum of their scores, in tenths, where place points count and it only breaks ties.</param>
/// <param name="Carried">What was left of the points at each of <see cref="Tournament.CarriedOver"/>.</param>
/// <param name="OutAfter">The round after which they went out, or null.</param>
public sealed record StandingRow(int Rank, int Player, int Total, int Firsts, IReadOnlyList<int?> Points, int? OutAfter, bool Withdrawn, bool Disqualified = false, int Score = 0,
    IReadOnlyList<int>? Carried = null);

/// <summary>
/// A tournament: its players, rules and rounds. Immutable, like <see cref="GameSession"/>. It is also what is saved
/// and sent: <see cref="Public"/> is the copy without anyone's codes. Refusals are <see cref="InvalidOperationException"/>s
/// whose messages are fit to show.
/// </summary>
public sealed partial record Tournament
{
    public const int MaxPlayers = 160;

    /// <summary>
    /// Replacement players come on top of <see cref="MaxPlayers"/>. They only fill up to 3 seats and play for those who
    /// leave during a round, so a few are enough. Those who have left don't count.
    /// </summary>
    public const int MaxSubstitutes = 10;

    public const int MaxNameLength = 60;

    public string Name { get; init; } = "";
    public TournamentRules Rules { get; init; } = new();
    public EntryMode Entry { get; init; }

    /// <summary>Players may still enter with the shared code.</summary>
    public bool EntryOpen { get; init; }

    /// <summary>Those who enter with the shared code wait until the organizer lets them in (<see cref="Waiting"/>).</summary>
    public bool ApproveEntries { get; init; }

    public IReadOnlyList<WaitingEntry> Waiting { get; init; } = [];

    /// <summary>More than a full tournament, so that made-up entries don't soon keep real ones off the list.</summary>
    public const int MaxWaiting = 300;

    /// <summary>Everyone with an entry, replacement players too: see <see cref="Entrants"/>.</summary>
    public IReadOnlyList<TournamentPlayer> Players { get; init; } = [];
    public IReadOnlyList<TournamentRound> Rounds { get; init; } = [];

    /// <summary>The organizer ended it before its last round.</summary>
    public bool EndedEarly { get; init; }

    public TournamentScreen Screen { get; init; }

    /// <summary>Fixes the order the round-robin schedule is built on.</summary>
    public int Seed { get; init; }

    private const int TableSize = GameSession.PlayerCount;

    // ---- Where it stands ----

    [JsonIgnore] public bool Started => Rounds.Count > 0;
    [JsonIgnore] public TournamentRound? Current => Rounds.Count > 0 ? Rounds[^1] : null;

    [JsonIgnore] public bool IsOver => EndedEarly || (Current is { State: RoundState.Finished } last &&
        (last.Final || (Rules.Format == TournamentFormat.RoundRobin && Rounds.Count >= Rules.Rounds)));

    /// <summary>The players who compete, without the replacement players.</summary>
    [JsonIgnore] public IReadOnlyList<TournamentPlayer> Entrants => [.. Players.Where(p => !p.Substitute)];

    /// <summary>The replacement players the next pairing can use.</summary>
    [JsonIgnore] public IReadOnlyList<TournamentPlayer> Substitutes => [.. Players.Where(p => p is { Substitute: true, Withdrawn: false })];

    /// <summary>Players still in it.</summary>
    [JsonIgnore] public IReadOnlyList<TournamentPlayer> In
    {
        get
        {
            var gone = Rounds.SelectMany(r => r.Out).ToHashSet();
            return [.. Entrants.Where(p => !p.Withdrawn && !gone.Contains(p.Id))];
        }
    }

    [JsonIgnore] public bool NextIsElimination => Rules.Format switch
    {
        TournamentFormat.Elimination => true,
        TournamentFormat.RoundRobinThenElimination => Rounds.Count >= Rules.Rounds,
        _ => false,
    };

    public TournamentPlayer? Player(int id) => Players.FirstOrDefault(p => p.Id == id);
    public string NameOf(int id) => Player(id)?.Name ?? "?";

    /// <summary>The copy anyone may see: no personal codes, phones or session ids.</summary>
    /// <param name="penalties">Keeps the record of the penalties, for the organizer and the judges.</param>
    public Tournament Public(bool penalties = false) => this with
    {
        Seed = 0,
        Waiting = [],
        Players = [.. Players.Select(p => p with { Code = "", UsedCode = null, Phone = p.Phone is null ? null : "yes" })],
        Rounds = [.. Rounds.Select(r => r with { Tables = [.. r.Tables.Select(t => t with { SessionId = Guid.Empty, Result = t.Result is { } result ? result with { BigHands = null, Penalties = penalties ? result.Penalties : null } : null })] })],
    };

    // ---- Setting up ----

    public static Tournament Create(string? name, TournamentRules? rules, EntryMode entry, Random random, bool approveEntries = false)
    {
        name = name?.Trim() ?? "";
        if (name.Length is 0 or > MaxNameLength) throw new InvalidOperationException($"Give the tournament a name of up to {MaxNameLength} characters.");
        if (!Enum.IsDefined(entry)) throw new InvalidOperationException("A tournament setting is out of range.");
        return new Tournament { Name = name, Rules = Checked(rules), Entry = entry, EntryOpen = entry == EntryMode.SharedCode, Seed = random.Next(), ApproveEntries = approveEntries };
    }

    private static TournamentRules Checked(TournamentRules? rules)
    {
        if (rules is null) throw new InvalidOperationException("A tournament setting is out of range.");
        var errors = rules.Validate();
        return errors.Count == 0 ? rules : throw new InvalidOperationException(string.Join(" ", errors));
    }

    /// <summary>Changes the rules, before the first pairing.</summary>
    public Tournament ChangeRules(TournamentRules? rules)
    {
        if (Started) throw new InvalidOperationException("The rules can't change once the first round is paired.");
        return this with { Rules = Checked(rules) };
    }

    /// <summary>Changes the number of round-robin rounds: not below those already paired, and not once they are all over.</summary>
    public Tournament ChangeRounds(int rounds)
    {
        if (!Rules.HasRoundRobin || IsOver || Current is { Elimination: true } || (Started && NextIsElimination && Current!.State == RoundState.Finished))
            throw new InvalidOperationException("The round-robin rounds are over.");
        if (rounds < Rounds.Count + (Current?.State == RoundState.Finished ? 1 : 0)) throw new InvalidOperationException("Those rounds have already been played.");
        return this with { Rules = Checked(Rules with { Rounds = rounds }) };
    }

    /// <summary>The names in a list as organizers paste them: one a line (or, on a single line, separated by commas), with or without numbers in front.</summary>
    public static IReadOnlyList<string> ReadNames(string? text)
    {
        var lines = (text ?? "").Split(['\n', '\r'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (lines.Length == 1) lines = lines[0].Split([',', '，', '、', ';', '\t'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        return [.. lines.Select(l => ListNumber().Replace(l, "").Trim()).Where(l => l.Length > 0)];
    }

    [GeneratedRegex(@"^\s*(\d{1,3}\s*[.)、．:]\s*|[-*•]\s+)")]
    private static partial Regex ListNumber();

    public Tournament AddPlayers(IReadOnlyList<string> names, Func<string> newCode)
    {
        ArgumentNullException.ThrowIfNull(names);
        if (Started) throw new InvalidOperationException("The tournament has started, so nobody can be added.");
        return Add(names, newCode, substitute: false);
    }

    /// <summary>Adds replacement players, also between rounds: the next pairing can use them.</summary>
    public Tournament AddSubstitutes(IReadOnlyList<string> names, Func<string> newCode)
    {
        ArgumentNullException.ThrowIfNull(names);
        if (IsOver) throw new InvalidOperationException("The tournament is over.");
        return Add(names, newCode, substitute: true);
    }

    private Tournament Add(IReadOnlyList<string> names, Func<string> newCode, bool substitute)
    {
        if (names.Count == 0) throw new InvalidOperationException("Enter at least one name.");
        if (substitute) CheckRoomForSubstitutes(names.Count);
        else if (Entrants.Count + names.Count > MaxPlayers) throw new InvalidOperationException($"A tournament can have at most {MaxPlayers} players.");
        var players = Players.ToList();
        foreach (var typed in names)
        {
            var name = CheckName(typed, players, null);
            players.Add(new TournamentPlayer(players.Count == 0 ? 1 : players.Max(p => p.Id) + 1, name, newCode(), Substitute: substitute));
        }
        return this with { Players = players };
    }

    private void CheckRoomForSubstitutes(int more)
    {
        if (Players.Count(p => p is { Substitute: true, Withdrawn: false }) + more > MaxSubstitutes)
            throw new InvalidOperationException($"A tournament can have at most {MaxSubstitutes} replacement players.");
    }

    private static string CheckName(string? typed, IEnumerable<TournamentPlayer> players, int? except)
    {
        var name = typed?.Trim() ?? "";
        if (name.Length == 0) throw new InvalidOperationException("Enter a name.");
        if (name.Length > GameSession.MaxNameLength) throw new InvalidOperationException($"Names can be at most {GameSession.MaxNameLength} characters.");
        if (players.Any(p => p.Id != except && string.Equals(p.Name, name, StringComparison.CurrentCultureIgnoreCase)))
            throw new InvalidOperationException($"There is already a player called {name}.");
        return name;
    }

    /// <summary>A player enters with the shared code: their nickname, for this phone.</summary>
    public Tournament Join(string? name, string phone, Func<string> newCode)
    {
        // Sent again after an answer that got lost: they are in.
        if (Players.Any(p => p.Phone == phone && p.Name == name?.Trim())) return this;
        if (Players.Any(p => p.Phone == phone)) throw new InvalidOperationException("This phone has already entered a player.");
        if (Entry != EntryMode.SharedCode) throw new InvalidOperationException("Enter the code the organizer gave you: each player has their own.");
        if (!EntryOpen || Started) throw new InvalidOperationException("Entry is closed. Ask the organizer.");
        if (ApproveEntries) return AskToEnter(name, phone);
        var after = AddPlayers([name ?? ""], newCode);
        return after.With(after.Players[^1] with { Phone = phone }).NotWaiting(phone);
    }

    private Tournament AskToEnter(string? typed, string phone)
    {
        // Asked again with another name: that one counts.
        var others = Waiting.Where(w => w.Phone != phone).ToList();
        var name = CheckName(typed, [.. Players, .. others.Select(w => new TournamentPlayer(-1, w.Name, ""))], null);
        if (Waiting.Any(w => w.Phone == phone && w.Name == name)) return this;
        if (others.Count >= MaxWaiting) throw new InvalidOperationException("Too many people are waiting to be let in. Ask the organizer.");
        // A new number each time: what the organizer chose is the name they saw.
        return this with { Waiting = [.. others, new(Random.Shared.Next(1, int.MaxValue), name, phone)] };
    }

    private Tournament NotWaiting(string phone) => Waiting.Any(w => w.Phone == phone) ? this with { Waiting = [.. Waiting.Where(w => w.Phone != phone)] } : this;

    /// <summary>Whether entries wait to be let in. Those already waiting still do.</summary>
    public Tournament ApproveBefore(bool on) => this with { ApproveEntries = on };

    /// <summary>Makes players of some of those waiting.</summary>
    public Tournament LetIn(IReadOnlyList<int> waiting, Func<string> newCode)
    {
        ArgumentNullException.ThrowIfNull(waiting);
        var chosen = Waiting.Where(w => waiting.Contains(w.Id)).ToList();
        if (chosen.Count == 0) return this; // done already
        var after = AddPlayers([.. chosen.Select(w => w.Name)], newCode);
        var phones = chosen.ToDictionary(w => w.Name, w => w.Phone);
        return after with
        {
            Waiting = [.. Waiting.Except(chosen)],
            Players = [.. after.Players.Select((p, i) => i < Players.Count ? p : p with { Phone = phones[p.Name] })],
        };
    }

    public Tournament TurnAway(IReadOnlyList<int> waiting) => this with { Waiting = [.. Waiting.Where(w => !waiting.Contains(w.Id))] };

    /// <summary>Removes several entries at once, before the start.</summary>
    public Tournament RemoveSeveral(IReadOnlyList<int> players)
    {
        if (Started) throw new InvalidOperationException("The tournament has started: players leave one by one.");
        return this with { Players = [.. Players.Where(p => !players.Contains(p.Id))] };
    }

    /// <summary>
    /// Gives a player's entry to the phone their code was entered on; it leaves the phone it was on. A code works once,
    /// so that nobody who saw it can take the entry over: the player gets a new one, to move to another phone themselves.
    /// </summary>
    public Tournament UseCode(string code, string phone, Func<string> newCode)
    {
        var entry = Players.FirstOrDefault(p => p.Code == code || p.UsedCode == code)
            ?? throw new InvalidOperationException("That code has been replaced. Ask the organizer for the new one.");
        if (entry.Phone == phone) return this;
        if (entry.Code != code) throw new InvalidOperationException("That code has already been used on another phone. Ask the organizer for a new one.");
        if (Players.Any(p => p.Phone == phone)) throw new InvalidOperationException("This phone has already entered a player.");
        return With(entry with { Phone = phone, Code = newCode(), UsedCode = code }).NotWaiting(phone);
    }

    /// <summary>Takes a player off the phone they play on, and gives them a new code.</summary>
    public Tournament FreePhone(int player, Func<string> newCode) => With(Need(player) with { Phone = null, Code = newCode(), UsedCode = null });

    public Tournament Rename(int player, string? name)
    {
        var entry = Need(player);
        return With(entry with { Name = CheckName(name, Players, player) });
    }

    /// <summary>
    /// Takes a player's name out of the whole tournament, for someone who no longer wants to be named: their results stay, under
    /// <paramref name="instead"/>. What the judges wrote about them goes too, and so does their phone once they have no more to play.
    /// </summary>
    public Tournament EraseName(int player, string? instead)
    {
        if (!Started) throw new InvalidOperationException("The tournament hasn't started: remove the player instead.");
        var after = Rename(player, instead);
        var (name, now) = (NameOf(player), after.Need(player));
        if (IsOver || now.Withdrawn) after = after.With(now with { Phone = null, UsedCode = null });
        return after with
        {
            Rounds = [.. after.Rounds.Select(r => r with { Tables = [.. r.Tables.Select(t => t.Result?.Penalties is not { } given ? t : t with
            {
                Result = t.Result with { Penalties = [.. given.Select(p => p with { Note = NoteWithout(p.Note, (p.Former ?? t.Seats[p.Seat]) == player, name, now.Name) })] },
            })] })],
        };
    }

    /// <summary>A judge's note without a player's name.</summary>
    /// <param name="aboutThem">The whole note goes. It is replaced, as some penalties can't be without one.</param>
    public static string? NoteWithout(string? note, bool aboutThem, string name, string instead)
    {
        if (note is null || aboutThem) return note is null ? null : "–";
        // "Al" isn't meant in "Also"; Chinese and Japanese names have no spaces around them.
        var without = Regex.Replace(note, $"(?<![A-Za-z]){Regex.Escape(name)}(?![A-Za-z])", _ => instead, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        return without.Length <= PointAdjustment.MaxNoteLength ? without : without[..PointAdjustment.MaxNoteLength];
    }

    /// <summary>The tables whose games can have this player's name in them, in every round.</summary>
    public IEnumerable<TournamentTable> TablesNaming(int player) =>
        // A replacement player whose replacement was undone sat at a table that no longer says so.
        Need(player).Substitute ? Rounds.SelectMany(r => r.Tables)
            : Rounds.Select(r => r.TableOf(player) ?? (r.ReplacementOf(player)?.Substitute is { } other ? r.TableOf(other) : null)).OfType<TournamentTable>();

    /// <summary>Removes an entry before the start; after it, the player leaves the tournament and keeps their results.</summary>
    public Tournament Remove(int player)
    {
        var entry = Need(player);
        if (!Started) return this with { Players = [.. Players.Where(p => p.Id != player)] };
        if (entry.Withdrawn) return this;
        if (Current!.State == RoundState.Paired) throw new InvalidOperationException("Take back the pairing first, then remove the player.");
        // A replacement player who never played has no results to keep.
        if (entry.Substitute && Rounds.All(r => r.TableOf(player) is null)) return this with { Players = [.. Players.Where(p => p.Id != player)] };
        return With(entry with { WithdrawnAfter = Rounds.Count(r => r.State == RoundState.Finished) });
    }

    /// <summary>
    /// Leaving is final once a round was played without them, or once others went out. Replacement players don't compete:
    /// they come and go.
    /// </summary>
    public bool IsGoneForGood(TournamentPlayer player) => player is { Substitute: false, WithdrawnAfter: { } left } &&
        Rounds.Any(r => r.Number > left && r.State != RoundState.Paired && (r.Out.Count > 0 || !r.Has(player.Id)));

    /// <summary>Undoes a player's leaving, for a removal by mistake.</summary>
    public Tournament Restore(int player)
    {
        var entry = Need(player);
        if (!entry.Withdrawn) return this;
        if (IsGoneForGood(entry)) throw new InvalidOperationException("This player has missed a round or others have gone out since they left, so they are out for good.");
        if (!entry.Substitute && Current is { State: RoundState.Paired }) throw new InvalidOperationException("Take back the pairing first, then bring the player back.");
        if (entry.Substitute) CheckRoomForSubstitutes(1);
        return With(entry with { WithdrawnAfter = null, Disqualified = false });
    }

    public Tournament OpenEntry(bool open) => this with { EntryOpen = open };

    public Tournament Show(TournamentScreen screen) => this with { Screen = screen };

    private TournamentPlayer Need(int id) => Player(id) ?? throw new InvalidOperationException("There is no such player.");

    private Tournament With(TournamentPlayer player) => this with { Players = [.. Players.Select(p => p.Id == player.Id ? player : p)] };

    // ---- Rounds ----

    /// <summary>Pairs the next round. The tables get ids and codes; nobody can record anything until <see cref="StartRound"/>.</summary>
    public Tournament PairNextRound(Random random, Func<string> newCode)
    {
        if (IsOver) throw new InvalidOperationException("The tournament is over.");
        if (Current is { State: not RoundState.Finished }) throw new InvalidOperationException("Finish the round being played first.");
        if (OpenTie is not null) throw new InvalidOperationException("Decide first which of the level players advance.");
        return PairFilled(random, newCode, NextIsElimination, again: false);
    }

    private Tournament PairFilled(Random random, Func<string> newCode, bool elimination, bool again)
    {
        var back = elimination ? ToBringBack() : [];
        var t = back.Count == 0 ? this : WithCurrent(Current! with { Out = [.. Current.Out.Except(back)] });
        t = t.Pair(random, newCode, elimination, again);
        return t.WithCurrent(t.Current! with { BroughtBack = back });
    }

    /// <summary>
    /// How many replacement players a round for this many players takes, so that nobody sits out. None when there
    /// aren't enough: they couldn't make one more whole table.
    /// </summary>
    public int SubstitutesFor(int players) => (TableSize - players % TableSize) % TableSize is var free && free <= Substitutes.Count ? free : 0;

    /// <summary>How many players the next round is for, with those who take the places of players who left.</summary>
    [JsonIgnore] public int NextPlayers => In.Count + ToBringBack().Count - OpenCuts.Sum(x => x.Tie.Players.Count - x.Tie.Places);

    /// <summary>Whether the next round has enough players for a table, with replacement players.</summary>
    [JsonIgnore] public bool CanFillTable => NextPlayers + SubstitutesFor(NextPlayers) >= TableSize;

    /// <summary>
    /// A player who qualified has left: the best of those who went out last take the free places, so that every
    /// table is full. While <see cref="OpenTie"/> is about them, only their number is right.
    /// </summary>
    public IReadOnlyList<int> ToBringBack() => FreePlaces().Back;

    /// <summary>Draws the pairing again, before the round starts.</summary>
    public Tournament PairAgain(Random random, Func<string> newCode)
    {
        if (Current is not { State: RoundState.Paired } round) throw new InvalidOperationException("The round has already started.");
        var t = Unpair().PairFilled(random, newCode, round.Elimination, again: true);
        // Whoever is missing is still missing, at their new table.
        return t.WithCurrent(t.Current! with { Absences = [.. round.Absences.Where(a => t.Current.TableOf(a.Player) is not null)] });
    }

    /// <summary>Takes the pairing back, before the round starts, to change the players.</summary>
    public Tournament Unpair()
    {
        if (Current is not { State: RoundState.Paired } round) throw new InvalidOperationException("The round has already started.");
        var before = this with { Rounds = [.. Rounds.SkipLast(1)] };
        // Those who took free places are out again: the player who left may come back.
        return round.BroughtBack.Count == 0 ? before : before.WithCurrent(before.Current! with { Out = [.. before.Current.Out, .. round.BroughtBack] });
    }

    private Tournament Pair(Random random, Func<string> newCode, bool elimination, bool again)
    {
        var players = In.Select(p => p.Id).ToList();
        if (players.Count + SubstitutesFor(players.Count) < TableSize) throw new InvalidOperationException("At least 4 players are needed.");

        // Replacement players fill the last table, those who have played least first.
        var stoodIn = Rounds.SelectMany(r => r.Tables).SelectMany(t => t.Seats).CountBy(p => p).ToDictionary();
        var available = Substitutes.Select(p => p.Id).ToArray();
        random.Shuffle(available);
        var substitutes = available.OrderBy(p => stoodIn.GetValueOrDefault(p)).Take(SubstitutesFor(players.Count)).ToList();

        // Without them, players left over sit the round out: those who have done so least, and in elimination rounds the best placed.
        var satOut = Rounds.SelectMany(r => r.Byes).CountBy(p => p).ToDictionary();
        var ranked = Standings().Select(r => r.Player).Where(players.Contains).ToList();
        var shuffled = players.ToArray();
        random.Shuffle(shuffled);
        List<int> SitOut() => [.. shuffled.OrderBy(p => satOut.GetValueOrDefault(p)).ThenBy(p => elimination && Started ? ranked.IndexOf(p) : 0)
            .Take(substitutes.Count > 0 ? 0 : players.Count % TableSize)];
        var byes = SitOut();

        List<int[]> tables;
        if (elimination && Started)
        {
            // Replacement players last: that spreads them over the tables.
            tables = Pairing.Seeded([.. (again ? shuffled : ranked.AsEnumerable()).Except(byes), .. substitutes]);
        }
        else
        {
            var met = MeetingsToAvoid(substitutes);
            List<int[]> Draw()
            {
                List<int> playing = [.. players.Except(byes), .. substitutes];
                var order = playing.ToArray();
                new Random(Seed).Shuffle(order);
                return Pairing.RoundRobin(playing, again ? int.MaxValue : Rounds.Count, order, met, random);
            }
            tables = Draw();
            // Who sits out settles who is left to meet: of several fair choices, the one that keeps most players apart.
            var cost = Pairing.Cost(tables, met);
            for (var draw = 1; draw < 20 && cost > 0 && byes.Count > 0; draw++)
            {
                var (before, tablesBefore) = (byes, tables);
                random.Shuffle(shuffled);
                byes = SitOut();
                tables = Draw();
                if (Pairing.Cost(tables, met) is var now && now < cost) cost = now;
                else (byes, tables) = (before, tablesBefore);
            }
        }

        var seated = SeatCounts();
        var final = elimination && players.Count <= TableSize;
        var length = Rules.LengthOf(Rounds.Count + 1, elimination, final);
        return this with
        {
            EntryOpen = false,
            Screen = TournamentScreen.Auto,
            Rounds =
            [
                .. Rounds,
                new TournamentRound
                {
                    Number = Rounds.Count + 1,
                    Elimination = elimination,
                    Final = final,
                    Length = length,
                    Byes = byes,
                    Clock = ClockFor(length),
                    Tables = [.. tables.Select((table, i) => new TournamentTable(i + 1, Guid.NewGuid(), newCode(),
                        Pairing.SeatOrder(table, (player, seat) => seated.GetValueOrDefault((player, seat)), random)))],
                },
            ],
        };
    }

    /// <summary>How often each two players have been at one table.</summary>
    public IReadOnlyDictionary<(int, int), int> Meetings()
    {
        var met = new Dictionary<(int, int), int>();
        foreach (var t in Rounds.SelectMany(r => r.Tables))
            for (var i = 0; i < t.Seats.Count; i++)
                for (var j = i + 1; j < t.Seats.Count; j++)
                {
                    var pair = Pairing.Pair(t.Seats[i], t.Seats[j]);
                    met[pair] = met.GetValueOrDefault(pair) + 1;
                }
        return met;
    }

    /// <summary>The meetings, with one more for each two replacement players: they are better at different tables.</summary>
    private Dictionary<(int, int), int> MeetingsToAvoid(List<int> substitutes)
    {
        var met = Meetings().ToDictionary();
        for (var i = 0; i < substitutes.Count; i++)
            for (var j = i + 1; j < substitutes.Count; j++)
            {
                var pair = Pairing.Pair(substitutes[i], substitutes[j]);
                met[pair] = met.GetValueOrDefault(pair) + 1;
            }
        return met;
    }

    private Dictionary<(int Player, int Seat), int> SeatCounts()
    {
        var counts = new Dictionary<(int, int), int>();
        foreach (var t in Rounds.SelectMany(r => r.Tables))
            for (var seat = 0; seat < t.Seats.Count; seat++)
                counts[(t.Seats[seat], seat)] = counts.GetValueOrDefault((t.Seats[seat], seat)) + 1;
        return counts;
    }

    /// <summary>Swaps two players' places in the pairing (one may be sitting out), before the round starts.</summary>
    public Tournament Swap(int a, int b)
    {
        if (Current is not { State: RoundState.Paired } round) throw new InvalidOperationException("The round has already started.");
        if (a == b || !round.Has(a) || !round.Has(b)) throw new InvalidOperationException("Choose two players of this round.");
        int Other(int p) => p == a ? b : p == b ? a : p;
        return WithCurrent(round with
        {
            Byes = [.. round.Byes.Select(Other)],
            // Nobody waits for a player who sits out.
            Absences = [.. round.Absences.Where(x => !round.Byes.Select(Other).Contains(x.Player))],
            Tables = [.. round.Tables.Select(t => t with { Seats = [.. t.Seats.Select(Other)] })],
        });
    }

    /// <summary>Play begins, and the clock runs.</summary>
    public Tournament StartRound(DateTimeOffset now)
    {
        if (Current is not { State: RoundState.Paired } round) throw new InvalidOperationException("Pair the round first.");
        return WithCurrent(round with { State = RoundState.Playing, Clock = round.Clock?.Start(now), StartedAt = now }) with { Break = null, Waiting = [] };
    }

    public Tournament RunClock(bool run, DateTimeOffset now)
    {
        var (round, clock) = Timed();
        return WithCurrent(round with { Clock = run ? clock.Start(now) : clock.Stop(now) });
    }

    public Tournament AddTime(int minutes, DateTimeOffset now)
    {
        if (Break is { } resting) return this with { Break = Extend(resting, TimeSpan.FromMinutes(minutes), now) };
        var (round, clock) = Timed();
        return WithCurrent(round with { Clock = clock.Add(TimeSpan.FromMinutes(minutes), now) });
    }

    private (TournamentRound, RoundClock) Timed() => Current is { State: RoundState.Playing, Clock: { } clock } round
        ? (round, clock)
        : throw new InvalidOperationException("No round is being timed.");

    /// <summary>Counts the round: the tables' results, by table number, and who goes out.</summary>
    public Tournament FinishRound(IReadOnlyDictionary<int, TableResult> results, DateTimeOffset now)
    {
        if (Current is not { State: RoundState.Playing } round) throw new InvalidOperationException("No round is being played.");
        var done = WithCurrent(round with
        {
            State = RoundState.Finished,
            FinishedAt = now,
            Clock = round.Clock?.Stop(now),
            Tables = [.. round.Tables.Select(t => t with { Result = results[t.Number] })],
            Absences = [.. round.Absences.Where(a => a.Substitute is not null)], // nobody is waited for any more
            Out = [],
            Tie = null,
            MoreTies = null,
            Returning = [],
        });
        var (gone, ties) = done.GoingOut();
        done = done.WithCurrent(done.Current!.WithTies(ties) with { Out = gone });
        return done with { Break = done.PlannedBreak(now) };
    }

    /// <summary>Goes back into the round just finished, to correct a table. Not once the next one is paired.</summary>
    public Tournament ReopenRound()
    {
        if (Current is not { State: RoundState.Finished } round) throw new InvalidOperationException("No finished round to go back to.");
        return WithCurrent(round with { State = RoundState.Playing, FinishedAt = null, Out = [], Tie = null, MoreTies = null, Returning = [], Tables = [.. round.Tables.Select(t => t with { Result = null })] }) with
        {
            EndedEarly = false,
            Break = null,
            // Who left after it has now left during it: who goes out is decided again, without them.
            Players = [.. Players.Select(p => p.WithdrawnAfter == round.Number ? p with { WithdrawnAfter = round.Number - 1 } : p)],
        };
    }

    /// <summary>Ends the tournament where it stands, between rounds.</summary>
    public Tournament End()
    {
        if (Current is { State: not RoundState.Finished }) throw new InvalidOperationException("Finish the round being played first.");
        if (!Started) throw new InvalidOperationException("The tournament hasn't started.");
        return this with { EndedEarly = true, Break = null, Screen = TournamentScreen.Auto };
    }

    private Tournament WithCurrent(TournamentRound round) => this with { Rounds = [.. Rounds.SkipLast(1), round] };

    /// <summary>Who goes out after the round just finished: always so that the rest fill whole tables. Players level on everything at the cut wait for the organizer's choice.</summary>
    private (IReadOnlyList<int> Out, IReadOnlyList<CutTie> Ties) GoingOut()
    {
        var round = Current!;
        if (round.Final) return ([], []);
        var left = In.Select(p => p.Id).ToHashSet();
        var rows = Standings().Where(r => left.Contains(r.Player)).ToList();
        var byTotal = rows.Select(r => r.Player).ToList();
        var ranks = rows.ToDictionary(r => r.Player, r => r.Rank); // shared by those level on everything
        (IReadOnlyList<int>, IReadOnlyList<CutTie>) ByTotal(int stay) => Cut(byTotal, stay, p => ranks[p]) is var (gone, tie) && tie is null ? (gone, []) : (gone, [tie!]);
        if (!round.Elimination)
        {
            // The cut from the round robin to the elimination rounds.
            if (Rules.Format != TournamentFormat.RoundRobinThenElimination || Rounds.Count < Rules.Rounds) return ([], []);
            return ByTotal(Qualifying(left.Count));
        }
        var stay = Math.Max(TableSize, Staying(left.Count, round.Tables.Count, round.Byes.Count));
        if (Rules.Elimination == EliminationRule.LowestTotals) return ByTotal(stay);

        // Those who sat out go on, then first places, second places… the best of the next place fill the last table.
        return CutByTable(TableSlots(round, ranks), stay);
    }

    private static int WholeTables(int players) => Math.Max(TableSize, players / TableSize * TableSize);

    // ---- Ranking ----

    /// <summary>What a seat's result at a table counts for, in tenths: the points for their place where those are used, else their score.</summary>
    public int PointsOf(TableResult result, int seat)
    {
        ArgumentNullException.ThrowIfNull(result);
        if (Rules.PlacePoints is not { } points) return result.Points[seat];
        if (!result.Played) return 0;
        // Players who share a place share the points of the places they cover.
        var place = PlaceOf(result, seat);
        var level = Enumerable.Range(0, TableSize).Count(other => PlaceOf(result, other) == place);
        return (int)Math.Round(points.Skip(place - 1).Take(level).Sum() / (double)level, MidpointRounding.AwayFromZero);
    }

    /// <summary>A seat's place at a table. Level scores share one, unless the game's rules say that the earlier seat is ahead.</summary>
    public int PlaceOf(TableResult result, int seat) =>
        Rules.Game.TiesShared ? result.Scores.Count(s => s > result.Scores[seat]) + 1 : result.Places[seat];

    /// <summary>
    /// The carry-overs made so far. One is made when the next round is paired: until then the standings are those of the
    /// stage just played, and they decide who goes on.
    /// </summary>
    [JsonIgnore] public IReadOnlyList<(int AfterRound, int Percent)> CarriedOver => [.. Rules.CarryOvers.Where(c => c.AfterRound < Rounds.Count)];

    /// <summary>The carry-over that comes with the next pairing.</summary>
    [JsonIgnore] public int? CarryingOver =>
        !IsOver && Current is { State: RoundState.Finished } last && Rules.CarryOvers.Where(c => c.AfterRound == last.Number).ToList() is [var next, ..] ? next.Percent : null;

    /// <summary>Part of a total, to the smallest step it is shown in: whole points, or tenths in riichi and of place points.</summary>
    private int Part(int total, int percent, bool placePoints)
    {
        var step = placePoints || Rules.Game.Ruleset == RulesetKind.Japanese ? 1 : 10;
        return (int)Math.Round((decimal)total * percent / (100 * step), MidpointRounding.AwayFromZero) * step;
    }

    /// <summary>
    /// Everyone, best first. By total score: points over all rounds (with place points the scores next), then first places. By elimination: those who got
    /// further first (at the final table by their place there), and those who went out together by total score.
    /// Whoever was disqualified comes after everyone else, whatever they scored. Replacement players aren't ranked.
    /// </summary>
    public IReadOnlyList<StandingRow> Standings()
    {
        var finished = Rounds.Where(r => r.State == RoundState.Finished).ToList();
        var outAfter = Rounds.SelectMany(r => r.Out.Select(p => (Player: p, r.Number))).ToDictionary(x => x.Player, x => x.Number);
        var final = finished.LastOrDefault(r => r.Final)?.Tables[0];
        var carriedOver = CarriedOver;

        var rows = Entrants.Select(p =>
        {
            var points = new List<int?>();
            var carried = new List<int>();
            var (total, firsts, score) = (0, 0, 0);
            foreach (var r in finished)
            {
                var table = r.TableOf(p.Id);
                var seat = table?.Seats.ToList().IndexOf(p.Id) ?? -1;
                if (Rules.PlacePoints is not null) score += r.ReplacementOf(p.Id) is { } gap ? PenaltyOf(r, gap) : table?.Result?.Points[seat] ?? 0;
                points.Add(r.ReplacementOf(p.Id) is { } absence ? Rules.PlacePoints is null ? PenaltyOf(r, absence) : 0
                    : table?.Result is { } counted ? PointsOf(counted, seat) : null);
                total += points[^1] ?? 0;
                foreach (var (_, percent) in carriedOver.Where(c => c.AfterRound == r.Number))
                {
                    total = Part(total, percent, Rules.PlacePoints is not null);
                    score = Part(score, percent, false);
                    carried.Add(total);
                }
                // Nobody came first at a table that didn't play.
                if (table?.Result is { Played: true } result && PlaceOf(result, seat) == 1) firsts++;
            }
            int? gone = outAfter.TryGetValue(p.Id, out var number) ? number : null;
            var row = new StandingRow(0, p.Id, total, firsts, points, gone, p.Withdrawn, p.Disqualified, score, carried);
            var byRound = Rules.Ranking == RankingRule.Elimination && Rules.HasElimination;
            // Those who played the final keep their place there, even if they left afterwards; nobody else gets ahead of them.
            var place = byRound && final?.Seats.ToList().IndexOf(p.Id) is { } at and >= 0 ? PlaceOf(final.Result!, at) : TableSize + 1;
            var reached = !byRound ? 0 : place <= TableSize ? int.MaxValue : Math.Min(gone ?? int.MaxValue, p.WithdrawnAfter ?? int.MaxValue);
            return (Row: row, Reached: reached, Place: place);
        });
        var ordered = rows.OrderBy(x => x.Row.Disqualified).ThenByDescending(x => x.Reached).ThenBy(x => x.Place).ThenByDescending(x => x.Row.Total)
            .ThenByDescending(x => x.Row.Score).ThenByDescending(x => x.Row.Firsts).ThenBy(x => x.Row.Player).ToList();

        // Players level on everything share a rank.
        var standings = new List<StandingRow>();
        for (var i = 0; i < ordered.Count; i++)
        {
            var (row, reached, place) = ordered[i];
            var level = i > 0 && ordered[i - 1] is var b
                && (b.Row.Disqualified, b.Reached, b.Place, b.Row.Total, b.Row.Score, b.Row.Firsts) == (row.Disqualified, reached, place, row.Total, row.Score, row.Firsts);
            standings.Add(row with { Rank = level ? standings[^1].Rank : i + 1 });
        }
        return standings;
    }
}
