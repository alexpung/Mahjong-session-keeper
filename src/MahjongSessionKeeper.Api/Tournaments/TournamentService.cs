using MahjongSessionKeeper.Domain.Rules.Custom;
using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text;
using MahjongSessionKeeper.Api.Live;
using MahjongSessionKeeper.Api.Sessions;
using MahjongSessionKeeper.Domain.Sessions;
using MahjongSessionKeeper.Domain.Tournaments;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Options;

namespace MahjongSessionKeeper.Api.Tournaments;

public sealed class TournamentOptions
{
    public const string Section = "Tournaments";

    /// <summary>
    /// Requests one address may make in a minute. Everyone in the hall is often behind one address, and each phone
    /// asks when a table's score changes, or every 4 seconds without a live connection: this covers 160 players, their
    /// judges and the screens.
    /// </summary>
    public int RequestsPerMinute { get; set; } = 6000;

    /// <summary>Wrong codes one address may try before new codes from it are refused for a while: a whole hall types them in.</summary>
    public int FailedCodesAllowed { get; set; } = 100;

    public int LockoutMinutes { get; set; } = 15;

    /// <summary>Lookups in the database per minute for all tournaments together.</summary>
    public int LookupsPerMinute { get; set; } = 600;

    /// <summary>
    /// Items one tournament's organizer may save in a minute, and the same again for its players and judges. Drawing the
    /// pairing of 160 players saves 41, and drawing it again removes 40 more.
    /// </summary>
    public int ChangesPerMinute { get; set; } = 600;

    /// <summary>
    /// Items saved in a minute for all tournaments together. One costs some 5 to 10 request units: this many at once need more
    /// than a database with 400 a second gives, which then answers slower. Its throughput can be raised.
    /// </summary>
    public int ChangesPerMinuteInAll { get; set; } = 4000;

    /// <summary>Entries from one address in a minute: a hall's phones share one, and all 160 players may scan the code at once.</summary>
    public int EntriesPerMinute { get; set; } = 200;

    /// <summary>
    /// Logos one address may fetch in a minute. Only the big screens and the organizer's page show it, and each keeps it.
    /// </summary>
    public int LogosPerMinute { get; set; } = 60;

    /// <summary>What one player's phone may declare in a minute.</summary>
    public int CallsPerMinute { get; set; } = 40;

    /// <summary>
    /// Database lookups in a minute for one address with keys, ids and codes that this server hasn't seen lately. They don't
    /// count towards <see cref="LookupsPerMinute"/>: made-up ones can't use up what the tournaments being played need.
    /// </summary>
    public int StrangersLookupsPerMinute { get; set; } = 300;

    /// <summary>The same for all addresses together.</summary>
    public int StrangersLookupsPerMinuteInAll { get; set; } = 1200;

    /// <summary>
    /// Calls of one table in 90 seconds that notify the judges' phones: a table may well call again soon after an answer, but
    /// not over and over.
    /// </summary>
    public int AlertsPerTable { get; set; } = 3;

    /// <summary>Calls in a minute that notify one tournament's judges.</summary>
    public int AlertsPerMinute { get; set; } = 30;

    /// <summary>Notifications in a minute for all tournaments together.</summary>
    public int AlertsPerMinuteInAll { get; set; } = 1200;
}

/// <summary>
/// The tournaments and their tables. What was read or saved lately is kept in memory, so that a hall full of phones
/// asking for the same tournament costs next to nothing; every change goes through here, which works because the API
/// runs as one instance (as <see cref="SessionLocks"/> already needs).
/// A change to a tournament takes its lock first and then its tables' one by one; a change to a table takes only that.
/// </summary>
public sealed class TournamentService : IDisposable
{
    private static readonly TimeSpan CacheFor = TimeSpan.FromSeconds(60);

    private readonly ITournamentStore store;
    private readonly ISessionStore games;
    private readonly SessionLocks tableLocks;
    private readonly GuestGuard guests;
    private readonly LiveSignals live;
    private readonly WebPush push;
    private readonly TournamentLimits limits;
    private readonly TimeProvider clock;
    private readonly int keepSeconds;
    private readonly SessionLocks locks = new();
    private readonly GuestGuard guard;

    // Worked out once for each saved copy of a table, not for every phone that asks.
    private readonly ConditionalWeakTable<SessionDocument, LiveTable> liveTables = [];
    private readonly ConditionalWeakTable<SessionDocument, IReadOnlyList<TableHand>> tableHands = [];

    /// <summary>
    /// How long the code of a deleted tournament is known as such. Every phone in the hall still asks with it: those aren't
    /// wrong codes, which would shut the hall out before each phone has heard that the tournament is gone.
    /// </summary>
    private static readonly TimeSpan RememberDeletedFor = TimeSpan.FromDays(1);

    private readonly MemoryCache cache = new(new MemoryCacheOptions { SizeLimit = 20_000 });

    // The ids and codes of tournaments this server had to do with lately, for longer than their contents: reading one of
    // these again isn't something a stranger can make up.
    private readonly MemoryCache seen = new(new MemoryCacheOptions { SizeLimit = 50_000 });

    // Reads of the database on their way, by what they are for: see ReadOnceAsync.
    private readonly ConcurrentDictionary<object, Lazy<Task<object?>>> reading = new();

    public TournamentService(ITournamentStore store, ISessionStore games, SessionLocks tableLocks, GuestGuard guests, LiveSignals live, WebPush push, TournamentLimits limits,
        IOptions<TournamentOptions> options, IOptions<KeeperOptions> keep, TimeProvider clock)
    {
        keepSeconds = keep.Value.KeepSeconds;
        (this.store, this.games, this.tableLocks, this.guests, this.live, this.push, this.limits, this.clock) = (store, games, tableLocks, guests, live, push, limits, clock);
        // The same protection guests' table codes have, with room for a hall.
        guard = new GuestGuard(Options.Create(new GuestOptions
        {
            FailedCodesAllowed = options.Value.FailedCodesAllowed,
            LockoutMinutes = options.Value.LockoutMinutes,
            LookupsPerMinute = options.Value.LookupsPerMinute,
        }));
    }

    public DateTimeOffset Now => clock.GetUtcNow();

    /// <summary>Too many wrong codes came from this address: answered as 429.</summary>
    public sealed class LockedOutException : Exception;

    // ---- Reading ----

    public Task<IReadOnlyList<TournamentDocument>> ListAsync(string owner, HttpContext http, CancellationToken ct)
    {
        limits.StrangerAsks(GuestGuard.LockoutKey(http)); // any key can be made up
        return store.ListAsync(owner, ct);
    }

    /// <param name="asker">Who sent the id, when it came with a request.</param>
    public async Task<TournamentDocument?> GetAsync(Guid id, CancellationToken ct, HttpContext? asker = null)
    {
        if (!cache.TryGetValue(id, out TournamentDocument? found))
        {
            found = await ReadOnceAsync(id, async () =>
                await store.GetAsync(id, ToTheEnd) is { Snapshot.Tournament: not null } read ? Known(read) : null, ct, asker is null || seen.TryGetValue(id, out _) ? null : asker); // null: some other item
        }
        return found is null || found.IsExpired(Now) ? null : found;
    }

    /// <summary>
    /// The tournament behind a code (its own, a judge's or a player's), or null. One in memory is answered whatever
    /// the address tried before, so that wrong codes from one person in the hall never stop the others.
    /// </summary>
    public async Task<TournamentDocument?> FindAsync(string? typed, HttpContext http, CancellationToken ct)
    {
        var code = ShareCodes.Normalize(typed);
        if (code is not null && cache.TryGetValue(("deleted", code), out _)) return null;
        if (code is not null && cache.TryGetValue(code, out Guid known) && await GetAsync(known, ct) is { } hit && hit.Has(code)) return hit;

        var client = GuestGuard.LockoutKey(http);
        if (guard.IsLockedOut(client)) throw new LockedOutException();
        if (code is not null)
        {
            if (await ReadOnceAsync(code, async () =>
                    await store.FindAsync(code, ToTheEnd) is { } read && !read.IsExpired(Now) ? Known(read) : null, ct, seen.TryGetValue(code, out _) ? null : http) is { } found)
            {
                return found;
            }
        }
        guard.RecordFailure(client);
        return null;
    }

    public async Task<SessionDocument?> GetTableAsync(Guid session, CancellationToken ct)
    {
        if (cache.TryGetValue(("table", session), out SessionDocument? found)) return found;
        return await ReadOnceAsync(("table", session), async () => await games.GetAsync(session, ToTheEnd) is { } read ? KnownTable(read) : null, ct);
    }

    /// <summary>
    /// Reads something that isn't in memory. A hall's phones all ask at the same moment, just when the copy in memory
    /// has run out: the first one reads, and the others wait for its answer. If each read for itself, one tournament
    /// could use up <see cref="TournamentOptions.LookupsPerMinute"/>.
    /// </summary>
    /// <param name="stranger">Who asks, when what they ask for may not exist.</param>
    private async Task<T?> ReadOnceAsync<T>(object what, Func<Task<T?>> read, CancellationToken ct, HttpContext? stranger = null) where T : class
    {
        var mine = new Lazy<Task<object?>>(async () =>
        {
            try
            {
                if (stranger is null) Spend();
                else limits.StrangerAsks(GuestGuard.LockoutKey(stranger));
                return await read();
            }
            finally
            {
                reading.TryRemove(what, out _); // what was read is in memory by now
            }
        });
        // The reading isn't stopped when the phone that asked first drops off: others may be waiting for it.
        return (T?)await reading.GetOrAdd(what, mine).Value.WaitAsync(ct);
    }

    /// <param name="penalties">With what the judges gave there, for the organizer and the judges.</param>
    public async Task<IReadOnlyList<LiveTable>> LiveAsync(Tournament t, CancellationToken ct, bool penalties = false)
    {
        var live = new List<LiveTable>();
        foreach (var table in t.Current?.Tables ?? [])
            if (await GetTableAsync(table.SessionId, ct) is { } d)
            {
                var now = liveTables.GetValue(d, x => LiveTable.Of(table.Number, x.Snapshot.ToSession(), x.JudgeWanted));
                live.Add(penalties || now.Penalties is null ? now : now with { Penalties = null });
            }
        return live;
    }

    public async Task<IReadOnlyList<BigHand>> HandsToShowAsync(Tournament t, CancellationToken ct)
    {
        var playing = new Dictionary<Guid, IReadOnlyList<TableHand>>();
        if (t.Current is { State: RoundState.Playing } round && t.Rules.Showcase.DuringRounds)
            foreach (var table in round.Tables)
                if (await GetTableAsync(table.SessionId, ct) is { } d) playing[table.SessionId] = tableHands.GetValue(d, x => BigHands.Of(x.Snapshot.ToSession()));
        return t.HandsToShow(table => playing.GetValueOrDefault(table.SessionId, []));
    }

    /// <summary>When the current round's tables last changed, for the answers' tags.</summary>
    public async Task<long> TablesChangedAsync(Tournament t, CancellationToken ct)
    {
        long latest = 0;
        foreach (var table in t.Current?.Tables ?? [])
            if (await GetTableAsync(table.SessionId, ct) is { } d) latest = Math.Max(latest, d.UpdatedAt.UtcTicks);
        return latest;
    }

    /// <summary>The tournament's logo as a data: URL, or null.</summary>
    public async Task<string?> LogoAsync(TournamentDocument d, HttpContext http, CancellationToken ct)
    {
        limits.FetchesLogo(GuestGuard.LockoutKey(http));
        if (d.Snapshot.Tournament.Logo is null) return null;
        if (cache.TryGetValue(("logo", d.Id), out TournamentLogo? found)) return found!.Data;
        return (await ReadOnceAsync(("logo", d.Id), async () =>
        {
            // Not while it is being replaced: what was read before could then be kept over the new one.
            using var turn = await locks.EnterAsync(d.Id, ToTheEnd);
            if (await GetAsync(d.Id, ToTheEnd) is not { Snapshot.Tournament.Logo: not null } now || await store.GetLogoAsync(d.Id, ToTheEnd) is not { } saved) return null;
            // One saved before the server looked this closely is held to the same rules.
            if (TournamentLogo.TryRead(saved.Logo.Data) is not { } logo) return null;
            // Every change to the tournament keeps that for longer, so the logo has to follow.
            if (saved.ExpiresAt < now.ExpiresAt.AddDays(-1)) await SaveLogoAsync(now, logo);
            else RememberLogo(d.Id, logo);
            return logo;
        }, ct))?.Data;
    }

    /// <summary>With the tournament's lock held. The logo goes when the tournament does.</summary>
    private async Task SaveLogoAsync(TournamentDocument d, TournamentLogo logo)
    {
        await store.SaveLogoAsync(d.Id, new(logo, d.ExpiresAt), (int)(d.ExpiresAt - Now).TotalSeconds, ToTheEnd);
        RememberLogo(d.Id, logo);
    }

    private void RememberLogo(Guid tournament, TournamentLogo logo) =>
        cache.Set(("logo", tournament), logo, new MemoryCacheEntryOptions { AbsoluteExpirationRelativeToNow = CacheFor, Size = 1 });

    private void Spend()
    {
        if (!guard.TryStartLookup()) throw new TournamentLimits.BusyException();
    }

    /// <summary>
    /// Keeps what was just read, unless a change was saved while it was on its way: then that is newer, and is what
    /// counts. Without this the next change would start from the old copy.
    /// </summary>
    private TournamentDocument Known(TournamentDocument read)
    {
        lock (cache)
        {
            if (cache.TryGetValue(read.Id, out TournamentDocument? newer)) return newer!;
            Remember(read);
            return read;
        }
    }

    private SessionDocument KnownTable(SessionDocument read)
    {
        lock (cache)
        {
            if (cache.TryGetValue(("table", read.Id), out SessionDocument? newer)) return newer!;
            RememberTable(read);
            return read;
        }
    }

    private void Remember(TournamentDocument d)
    {
        var keep = new MemoryCacheEntryOptions { AbsoluteExpirationRelativeToNow = CacheFor, Size = 1 };
        cache.Set(d.Id, d, keep);
        cache.Set(d.TournamentCode, d.Id, keep);
        cache.Set(d.JudgeCode, d.Id, keep);
        foreach (var code in d.EntryCodes) cache.Set(code, d.Id, keep);
        var long_ = new MemoryCacheEntryOptions { SlidingExpiration = TimeSpan.FromDays(1), Size = 1 };
        seen.Set(d.Id, true, long_);
        seen.Set(d.TournamentCode, true, long_);
    }

    private void RememberTable(SessionDocument d) =>
        cache.Set(("table", d.Id), d, new MemoryCacheEntryOptions { AbsoluteExpirationRelativeToNow = CacheFor, Size = 1 });

    // ---- Changing ----

    /// <summary>
    /// A change that has begun is finished even when the phone that asked for it drops off the network: stopped halfway,
    /// it could be in the database while the copy in memory, and everyone who follows it, still have the old state.
    /// </summary>
    private static readonly CancellationToken ToTheEnd = CancellationToken.None;

    /// <summary>A code nothing else has: codes for tables, tournaments, players and judges are all typed into the same boxes.</summary>
    private static string NewCode() => ShareCodes.New();

    public async Task<TournamentDocument> CreateAsync(Guid id, string owner, TournamentSetup setup)
    {
        using var turn = await locks.EnterAsync(id, ToTheEnd);
        // Asked again after an answer that got lost: the tournament is already there.
        if (await store.GetAsync(id, ToTheEnd) is { Snapshot.Tournament: not null } existing && !existing.IsExpired(Now))
            return existing.OrganizerKeyHash == owner ? existing : throw new InvalidOperationException("This tournament was made with another key; only that key can change it.");
        // Games are kept in the same place: with the id of one, the tournament would be saved over it.
        if (await games.GetAsync(id, ToTheEnd) is not null) throw new InvalidOperationException("That id is already in use.");
        var made = Tournament.Create(setup.Name, setup.Rules, setup.Entry, Random.Shared, setup.ApproveEntries).ChangeBackground(setup.Background);
        var document = new TournamentDocument(id, owner, NewCode(), NewCode(), [], Now, keepSeconds, new(made)).With(made, Now, keepSeconds);
        await SaveAsync(document);
        return document;
    }

    /// <summary>The organizer does something; the tables' games follow.</summary>
    public async Task<TournamentDocument?> CommandAsync(Guid id, string owner, OrganizerCommand c, HttpContext http)
    {
        // Before waiting for a turn, so that no queue builds up.
        if (await GetAsync(id, ToTheEnd, http) is not { } asked || asked.OrganizerKeyHash != owner) return null;
        limits.OrganizerSaves(id, ItemsSaved(asked.Snapshot.Tournament, c.Action));
        using var turn = await locks.EnterAsync(id, ToTheEnd);
        if (await GetAsync(id, ToTheEnd) is not { } document || document.OrganizerKeyHash != owner) return null;
        var before = document.Snapshot.Tournament;
        var now = Now;
        if (c.Action == OrganizerAction.NewJudgeCode)
        {
            cache.Remove(document.JudgeCode);
            document = document with { JudgeCode = NewCode(), JudgePhones = document.JudgePhones?.Where(p => p.Organizer).ToList() };
        }
        var logo = c is { Action: OrganizerAction.ChangeLogo, Text: { } picture } ? TournamentLogo.Read(picture) : null;
        var after = c.Action switch
        {
            OrganizerAction.AddPlayers => before.AddPlayers(Tournament.ReadNames(c.Text), NewCode),
            OrganizerAction.AddSubstitutes => before.AddSubstitutes(Tournament.ReadNames(c.Text), NewCode),
            OrganizerAction.Rename => before.Rename(Player(c), c.Text),
            OrganizerAction.EraseName => before.EraseName(Player(c), c.Text),
            OrganizerAction.Remove => before.Remove(Player(c)),
            OrganizerAction.Restore => before.Restore(Player(c)),
            OrganizerAction.FreePhone => before.FreePhone(Player(c), NewCode),
            OrganizerAction.OpenEntry => before.OpenEntry(c.On),
            OrganizerAction.ChangeRules => before.ChangeRules(c.Rules),
            OrganizerAction.ChangeRounds => before.ChangeRounds(c.Number ?? 0),
            OrganizerAction.Pair => before.PairNextRound(Random.Shared, NewCode),
            OrganizerAction.PairAgain => before.PairAgain(Random.Shared, NewCode),
            OrganizerAction.Unpair => before.Unpair(),
            OrganizerAction.Swap => before.Swap(Player(c), c.Other ?? 0),
            OrganizerAction.StartRound => before.StartRound(now),
            OrganizerAction.RunClock => before.RunClock(c.On, now),
            OrganizerAction.AddTime => before.AddTime(Math.Clamp(c.Number ?? 0, -TournamentRules.MaxRoundMinutes, TournamentRules.MaxRoundMinutes), now),
            OrganizerAction.FinishRound => await FinishAsync(before, c.On, now),
            OrganizerAction.ReopenRound => before.ReopenRound(),
            OrganizerAction.End => before.End(),
            OrganizerAction.Show => before.Show(Enum.IsDefined(c.Screen) ? c.Screen : TournamentScreen.Auto),
            OrganizerAction.NewJudgeCode => before,
            OrganizerAction.ChangeSchedule => before.ChangeSchedule(c.Schedule, now),
            OrganizerAction.StartBreak => before.StartBreak(c.Number ?? 0, string.IsNullOrWhiteSpace(c.Text) ? null : c.Text.Trim(), now),
            OrganizerAction.EndBreak => before.EndBreak(),
            OrganizerAction.ChangeShowcase => before.ChangeShowcase(c.Showcase),
            OrganizerAction.WaitFor => before.WaitFor(Player(c), c.Number ?? 0),
            OrganizerAction.Arrived => before.Arrived(Player(c)),
            OrganizerAction.Replace => await ReplaceAsync(before, c),
            OrganizerAction.PutBack => before.PutBack(Player(c)),
            OrganizerAction.ApproveEntries => before.ApproveBefore(c.On),
            OrganizerAction.LetIn => before.LetIn(c.Several ?? [], NewCode),
            OrganizerAction.TurnAway => before.TurnAway(c.Several ?? []),
            OrganizerAction.RemoveSeveral => before.RemoveSeveral(c.Several ?? []),
            OrganizerAction.DecideTie => before.DecideTie(c.Several ?? []),
            OrganizerAction.UndoTieDecision => before.UndoTieDecision(),
            OrganizerAction.ChangeBackground => before.ChangeBackground(c.Background),
            OrganizerAction.ChangeLogo => before with { Logo = logo?.Tag },
            _ => throw new InvalidOperationException("Unknown action."),
        };

        switch (c.Action)
        {
            case OrganizerAction.ChangeLogo when logo is not null:
                await SaveLogoAsync(document.With(after, now, keepSeconds), logo);
                break;
            case OrganizerAction.ChangeLogo:
                await store.DeleteLogoAsync(id, ToTheEnd);
                cache.Remove(("logo", id));
                break;
            case OrganizerAction.Pair or OrganizerAction.PairAgain or OrganizerAction.Unpair or OrganizerAction.Swap or OrganizerAction.StartRound:
                await SetTablesAsync(document, before, after, now);
                break;
            case OrganizerAction.RunClock or OrganizerAction.AddTime when after.Current?.State == RoundState.Playing:
                foreach (var table in after.Current!.Tables)
                    await ChangeTableAsync(table.SessionId, s => s.IsOver ? s : s.WithRoundClock(after.Current.Clock!.EndsAt, after.LengthOf(after.Current).ExtraHands));
                break;
            case OrganizerAction.Rename:
                foreach (var table in after.TablesNaming(Player(c))) await ChangeTableAsync(table.SessionId, s => Named(s, after, table));
                break;
            case OrganizerAction.EraseName:
                foreach (var table in after.TablesNaming(Player(c))) await ChangeTableAsync(table.SessionId, s => WithoutNotes(Named(s, after, table), before, after, Player(c), table));
                break;
            case OrganizerAction.Replace or OrganizerAction.PutBack:
                await ChangeSeatsAsync(before, after);
                break;
            case OrganizerAction.Arrived when c.Number is > 0 and var late && after.Current is { State: RoundState.Playing } round && round.TableOf(Player(c)) is { } table:
                try
                {
                    await ChangeTableAsync(table.SessionId, s => TableRules.Penalize(s, table.Seats.ToList().IndexOf(Player(c)), late, null, now));
                }
                catch (FormatException e)
                {
                    throw new InvalidOperationException(e.Message, e);
                }
                break;
        }
        document = document.With(after, now, keepSeconds);
        await SaveAsync(document);
        return document;
    }

    /// <summary>How many items an action saves or removes, at most: the tournament, and the tables' games it changes.</summary>
    private static int ItemsSaved(Tournament t, OrganizerAction action)
    {
        var tables = t.Current?.Tables.Count ?? 0;
        var next = (t.Entrants.Count + t.Substitutes.Count) / GameSession.MaxPlayers;
        return 1 + action switch
        {
            OrganizerAction.Pair => next,
            OrganizerAction.PairAgain => tables + next,
            OrganizerAction.Unpair or OrganizerAction.Swap or OrganizerAction.StartRound or OrganizerAction.FinishRound or OrganizerAction.RunClock
                or OrganizerAction.AddTime => tables,
            // One table a round, but a replacement player can have been at more.
            OrganizerAction.Rename or OrganizerAction.EraseName => t.Rounds.Count,
            OrganizerAction.Replace or OrganizerAction.PutBack or OrganizerAction.Arrived => 2,
            OrganizerAction.ChangeLogo => 1,
            _ => 0,
        };
    }

    private static int Player(OrganizerCommand c) => c.Player ?? 0;

    private async Task<Tournament> ReplaceAsync(Tournament t, OrganizerCommand c)
    {
        var table = t.Current?.TableOf(Player(c));
        var game = table is null ? null : (await GetTableAsync(table.SessionId, ToTheEnd))?.Snapshot.ToSession();
        if (game is { IsOver: true }) throw new InvalidOperationException("That table has finished its game.");
        if (!string.IsNullOrWhiteSpace(c.Text)) t = t.AddSubstitutes([c.Text], NewCode);
        return t.Replace(Player(c), string.IsNullOrWhiteSpace(c.Text) ? c.Other ?? 0 : t.Players[^1].Id, c.Number ?? 0, c.On);
    }

    /// <summary>The seats of the current round that someone else has now: the penalties and the hands of the players who left them stay theirs.</summary>
    private async Task ChangeSeatsAsync(Tournament before, Tournament after)
    {
        foreach (var (old, table) in before.Current!.Tables.Zip(after.Current!.Tables).Where(t => !t.First.Seats.SequenceEqual(t.Second.Seats)))
            await ChangeTableAsync(table.SessionId, s =>
            {
                for (var seat = 0; seat < table.Seats.Count; seat++)
                    if (old.Seats[seat] != table.Seats[seat]) s = s.ChangeSeat(seat, new(old.Seats[seat], after.NameOf(old.Seats[seat])), table.Seats[seat]);
                return Named(s, after, table);
            });
    }

    /// <summary>The table's game shows the names of those who sit there now, and of those who sat there before.</summary>
    private static GameSession Named(GameSession s, Tournament t, TournamentTable table)
    {
        string[] names = [.. table.Seats.Select(t.NameOf)];
        FormerPlayer Renamed(FormerPlayer former) => former with { Name = t.NameOf(former.Id) };
        if (names.SequenceEqual(s.Players) && s.Adjustments.All(a => a.Former is null || a.Former == Renamed(a.Former)) && s.SeatChanges.All(c => c.Leaving == Renamed(c.Leaving))) return s;
        var game = SessionSnapshot.From(s);
        return (game with
        {
            Players = names,
            Adjustments = game.Adjustments?.Select(a => a.Former is null ? a : a with { Former = Renamed(a.Former) }).ToList(),
            SeatChanges = game.SeatChanges?.Select(c => c with { Leaving = Renamed(c.Leaving) }).ToList(),
        }).ToSession();
    }

    /// <summary>The table's game without what the judges wrote about a player, and without their name in what was written about others.</summary>
    private static GameSession WithoutNotes(GameSession s, Tournament before, Tournament after, int player, TournamentTable table)
    {
        if (s.Adjustments.All(a => a.Note is null)) return s;
        var game = SessionSnapshot.From(s);
        return (game with
        {
            Adjustments = game.Adjustments?.Select(a => a with
            {
                Note = Tournament.NoteWithout(a.Note, (a.Former?.Id ?? table.Seats[a.Seat]) == player, before.NameOf(player), after.NameOf(player)),
            }).ToList(),
        }).ToSession();
    }

    /// <summary>Starts a fresh game at each table of the current round, and drops those of tables that are gone.</summary>
    private async Task SetTablesAsync(TournamentDocument document, Tournament before, Tournament after, DateTimeOffset now)
    {
        var tables = after.Current is { State: not RoundState.Finished } round ? round.Tables : [];
        if (before.Current is { State: RoundState.Paired } old)
            foreach (var gone in old.Tables.ExceptBy(tables.Select(t => t.SessionId), t => t.SessionId))
                await DropTableAsync(gone);
        var settings = after.CurrentGame.ToSettings();
        foreach (var t in tables)
        {
            var game = GameSession.StartSeated(t.SessionId, settings, [.. t.Seats.Select(after.NameOf)], now)
                .LetPlayersDeclare(true).WithRoundClock(after.Current!.Clock?.EndsAt, after.LengthOf(after.Current).ExtraHands);
            using var turn = await tableLocks.EnterAsync(t.SessionId, ToTheEnd);
            await SaveTableAsync(new SessionDocument(t.SessionId, null, now, SessionSnapshot.From(game), t.Code, document.Ttl, Tournament: document.Id));
        }
    }

    /// <summary>The results of the round. Tables still playing are ended when <paramref name="force"/> says so.</summary>
    private async Task<Tournament> FinishAsync(Tournament t, bool force, DateTimeOffset now)
    {
        if (t.Current is not { State: RoundState.Playing } round) throw new InvalidOperationException("No round is being played.");
        if (!force)
        {
            var playing = (await LiveAsync(t, ToTheEnd)).Count(l => !l.Over);
            if (playing > 0) throw new InvalidOperationException("Some tables are still playing.");
        }
        var results = new Dictionary<int, TableResult>();
        foreach (var table in round.Tables)
        {
            // Under the organizer's own rules a table is over only once a judge has entered its scores.
            var game = await ChangeTableAsync(table.SessionId, s => s.Settings is CustomSettings ? s : s.EndNow(now))
                ?? throw new InvalidOperationException("A table's game is missing. Take the round back and pair it again.");
            results[table.Number] = TableResult.Of(game);
        }
        return t.FinishRound(results, now);
    }

    private async Task<GameSession?> ChangeTableAsync(Guid id, Func<GameSession, GameSession> change)
    {
        using var turn = await tableLocks.EnterAsync(id, ToTheEnd);
        if (await GetTableAsync(id, ToTheEnd) is not { } table) return null;
        var before = table.Snapshot.ToSession();
        var after = change(before);
        if (!ReferenceEquals(before, after)) await SaveTableAsync(table with { Snapshot = SessionSnapshot.From(after), UpdatedAt = Now });
        return after;
    }

    public async Task<bool> DeleteAsync(Guid id, string owner, HttpContext http)
    {
        if (await GetAsync(id, ToTheEnd, http) is not { } asked || asked.OrganizerKeyHash != owner) return false;
        using var turn = await locks.EnterAsync(id, ToTheEnd);
        if (await GetAsync(id, ToTheEnd) is not { } document || document.OrganizerKeyHash != owner) return false;
        await DropAsync(document);
        return true;
    }

    /// <summary>Deletes a tournament for whoever runs the server: see <see cref="OwnerEndpoints"/>.</summary>
    public async Task TakeDownAsync(Guid id)
    {
        using var turn = await locks.EnterAsync(id, ToTheEnd);
        if (await GetAsync(id, ToTheEnd) is { } document) await DropAsync(document);
    }

    private async Task DropAsync(TournamentDocument document)
    {
        var id = document.Id;
        foreach (var table in document.Snapshot.Tournament.Rounds.SelectMany(r => r.Tables)) await DropTableAsync(table);
        if (document.Snapshot.Tournament.Logo is not null)
        {
            await store.DeleteLogoAsync(id, ToTheEnd);
            cache.Remove(("logo", id));
        }
        await store.DeleteAsync(id, ToTheEnd);
        cache.Remove(id);
        cache.Set(("deleted", document.TournamentCode), true, new MemoryCacheEntryOptions { AbsoluteExpirationRelativeToNow = RememberDeletedFor, Size = 1 });
        live.TournamentChanged(id);
    }

    private async Task DropTableAsync(TournamentTable table)
    {
        using var turn = await tableLocks.EnterAsync(table.SessionId, ToTheEnd);
        await games.DeleteAsync(table.SessionId, ToTheEnd);
        cache.Remove(("table", table.SessionId));
        guests.Forget(table.Code);
        live.TableChanged(table.SessionId);
    }

    /// <summary>A phone's part of the tournament: an entry made, or taken over with the player's own code.</summary>
    public async Task<TournamentDocument?> EnterAsync(Guid id, HttpContext http, Func<Tournament, Tournament> change)
    {
        limits.Enters(GuestGuard.LockoutKey(http));
        limits.OthersSave(id);
        using var turn = await locks.EnterAsync(id, ToTheEnd);
        if (await GetAsync(id, ToTheEnd) is not { } document) return null;
        var before = document.Snapshot.Tournament;
        var after = change(before);
        if (ReferenceEquals(before, after)) return document;
        document = document.With(after, Now, keepSeconds);
        await SaveAsync(document);
        return document;
    }

    public Tournament Join(Tournament t, string? name, string phone) => t.Join(name, phone, NewCode);

    public Tournament UseCode(Tournament t, string code, string phone) => t.UseCode(code, phone, NewCode);

    /// <summary>A player or a judge does something at a table of the round being played.</summary>
    /// <param name="phone">The player's; null for a judge.</param>
    /// <param name="find">The table meant, in the round as it is once it is this request's turn.</param>
    /// <param name="undo">A judge takes the last hand back, or opens a game that was ended early.</param>
    public async Task ChangeTableAsync(Guid tournament, Func<TournamentRound, TournamentTable?> find,
        Func<SessionDocument, TournamentTable, SessionDocument> change, string? phone = null, bool undo = false)
    {
        if (phone is not null) limits.Calls(phone);
        limits.OthersSave(tournament);
        TournamentTable Table(TournamentDocument? d) => d?.Snapshot.Tournament.Current switch
        {
            { State: RoundState.Playing } round => find(round) ?? throw new InvalidOperationException("You have no table in this round."),
            { State: RoundState.Finished } => throw new InvalidOperationException("The round is over. Ask the organizer to go back to it if something is wrong."),
            _ => throw new InvalidOperationException("The round hasn't started yet."),
        };
        var id = Table(await GetAsync(tournament, ToTheEnd)).SessionId;
        using var turn = await tableLocks.EnterAsync(id, ToTheEnd);
        // The round may have ended while this waited.
        var now = await GetAsync(tournament, ToTheEnd);
        var table = Table(now);
        if (table.SessionId != id || await GetTableAsync(id, ToTheEnd) is not { } document) throw new InvalidOperationException("The table has moved on since. Look at it again.");
        var changed = change(document, table);
        if (ReferenceEquals(changed, document)) return;
        changed = OnTheClock(document, changed, now!.Snapshot.Tournament, undo);
        await SaveTableAsync(changed with { UpdatedAt = Now });
        live.TournamentChanged(tournament, table.Number);
        if (changed.JudgeWanted is { Coming: false } wanted && wanted != document.JudgeWanted) _ = CallJudgesAsync(tournament, table, wanted);
    }

    /// <summary>
    /// Changes to the round's clock pass by the tables that are over. One that a judge opens again goes on by the clock as
    /// it is now, not as it was when its game ended.
    /// </summary>
    private static SessionDocument OnTheClock(SessionDocument before, SessionDocument after, Tournament t, bool undo)
    {
        if (t.Current is not { } round || !before.Snapshot.ToSession().IsOver) return after;
        var game = after.Snapshot.ToSession();
        // A game opened again can still be over by the clock it had.
        if (game.IsOver && !undo) return after;
        return after with { Snapshot = SessionSnapshot.From(game.WithRoundClock(round.Clock?.EndsAt, t.LengthOf(round).ExtraHands)) };
    }

    // ---- Judges' phones ----

    private const int MostJudgePhones = 30;

    /// <summary>A judge's phone wants notifications, or no longer does.</summary>
    public async Task SetJudgePhoneAsync(Guid id, JudgePhone phone, bool on)
    {
        if (on) WebPush.Check(phone);
        limits.OthersSave(id);
        await ChangeJudgePhonesAsync(id, phones =>
        {
            if (on ? phones.Contains(phone) : phones.All(p => p.Endpoint != phone.Endpoint)) return phones;
            var others = phones.Where(p => p.Endpoint != phone.Endpoint);
            return [.. (on ? others.Append(phone) : others).TakeLast(MostJudgePhones)];
        });
    }

    /// <summary>Not a change to the tournament: nobody's copy of it is out of date.</summary>
    private async Task ChangeJudgePhonesAsync(Guid id, Func<IReadOnlyList<JudgePhone>, IReadOnlyList<JudgePhone>> change)
    {
        using var turn = await locks.EnterAsync(id, ToTheEnd);
        if (await GetAsync(id, ToTheEnd) is not { } document) return;
        var before = document.JudgePhones ?? [];
        var after = change(before);
        if (ReferenceEquals(before, after)) return;
        document = document with { JudgePhones = after };
        await store.SaveAsync(document, ToTheEnd);
        lock (cache) Remember(document);
    }

    /// <summary>Notifies the judges' phones. The table's call is recorded already, so nobody waits for it.</summary>
    private async Task CallJudgesAsync(Guid id, TournamentTable table, JudgeWanted wanted)
    {
        try
        {
            if (await GetAsync(id, ToTheEnd) is not { JudgePhones: { Count: > 0 } phones } document) return;
            if (!limits.MayAlert(id, table.SessionId, phones.Count)) return;
            var caller = document.Snapshot.Tournament.NameOf(table.Seats[wanted.Seat]);
            var gone = new List<string>();
            await Parallel.ForEachAsync(phones, new ParallelOptions { MaxDegreeOfParallelism = 8 }, async (phone, _) =>
            {
                if (!await push.SendAsync(phone, Alert(document, phone, table.Number, caller), $"table-{table.Number}"))
                    lock (gone) gone.Add(phone.Endpoint);
            });
            if (gone.Count > 0) await ChangeJudgePhonesAsync(id, now => [.. now.Where(p => !gone.Contains(p.Endpoint))]);
        }
        catch (Exception e)
        {
            push.Failed(e);
        }
    }

    /// <summary>A notification that shows that they work.</summary>
    public Task TryJudgePhoneAsync(TournamentDocument document, JudgePhone phone) =>
        limits.MayAlert(document.Id, 1) ? push.SendAsync(phone, Alert(document, phone, 0, ""), "try")
            : throw new TournamentLimits.TooManyException("Too many notifications at once. Try again in a minute.");

    /// <summary>Whether a request comes from a judge, who has the judge code, or from the organizer.</summary>
    public bool IsJudge(HttpContext http, TournamentDocument d) =>
        KeeperKeys.OwnerOf(http) == d.OrganizerKeyHash ||
        (ShareCodes.Normalize(http.Request.Headers[TournamentEndpoints.JudgeHeader].ToString()) is { } code &&
         limits.IsJudgeCode(GuestGuard.LockoutKey(http), TableSeats.GuestOf(http), d.Id,
             CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(code), Encoding.ASCII.GetBytes(d.JudgeCode)), code));

    /// <summary>What sw.js reads. Table 0 is the one that shows that it works.</summary>
    private static object Alert(TournamentDocument document, JudgePhone phone, int table, string caller) => new
    {
        table, caller, language = phone.Language, tournament = document.Snapshot.Tournament.Name,
        page = phone.Organizer ? $"organize/{document.Id}" : $"tournament/{document.TournamentCode}",
    };

    private async Task SaveAsync(TournamentDocument document)
    {
        await store.SaveAsync(document, ToTheEnd);
        lock (cache) Remember(document);
        live.TournamentChanged(document.Id);
    }

    private async Task SaveTableAsync(SessionDocument table)
    {
        await games.SaveAsync(table, ToTheEnd);
        lock (cache) RememberTable(table);
        guests.Changed(table);
        live.TableChanged(table.Id);
    }

    public void Dispose()
    {
        seen.Dispose();
        guard.Dispose();
        cache.Dispose();
    }
}
