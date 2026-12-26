using MahjongSessionKeeper.Domain.Rules.Japanese;
using MahjongSessionKeeper.Domain.Sessions;

namespace MahjongSessionKeeper.App.Services;

/// <summary>
/// On the scorekeeper's phone: picks up riichi that players declared from their own phones (from the seat they
/// claimed on the guest page) and puts the stick on the table, as if the keeper had tapped Riichi. Asks the server
/// when the live connection says so, and every few seconds without one, while a riichi game is being played and shared. A call counts only in the hand it was made in,
/// and once: the keeper can still take a riichi back.
/// Where the keeper lets players declare (<see cref="GameSession.PlayersDeclare"/>), a win from a player's phone is
/// recorded the same way (undoing the hand takes it back), and answers at a draw fill in who was ready.
/// </summary>
public sealed class TableCalls
{
    private static readonly TimeSpan Every = TimeSpan.FromSeconds(4);

    private readonly SessionState sessions;
    private readonly SessionSync sync;
    private readonly Account account;
    private readonly ApiClient api;
    private readonly Live live;
    private readonly Wake wake = new();
    private (Guid Game, string Key)? followed;
    private Live.Following? following;
    private bool news;
    private DateTimeOffset asked;
    private readonly HashSet<Guid> handled = [];

    public TableCalls(SessionState sessions, SessionSync sync, Account account, ApiClient api, Live live)
    {
        this.sessions = sessions;
        this.sync = sync;
        this.account = account;
        this.api = api;
        this.live = live;
        _ = RunAsync();
    }

    /// <summary>Which seats players have claimed from their phones, for the current game.</summary>
    public IReadOnlyList<bool> Taken { get; private set; } = [];

    private Guid? takenFor;

    /// <summary>A win declared from a player's phone, just recorded or not (then <paramref name="Error"/> says why).</summary>
    /// <param name="Hands">The hands recorded after it: the news is old once this changes.</param>
    public sealed record WinNews(Guid Game, int Seat, int Hands, string? Error);

    public WinNews? LastWin { get; private set; }

    /// <summary>The news about a player's win, while it is about the hand just played; null otherwise.</summary>
    public WinNews? News => LastWin is { } n && sessions.Current is { } s && s.Id == n.Game && s.Hands.Count == n.Hands ? n : null;

    public void DismissNews() => LastWin = null;

    private IReadOnlyList<TableCallDto> answers = [];

    /// <summary>What a player answered from their phone at the draw being called: ready or not; null when they haven't.</summary>
    public bool? Answer(int seat) =>
        sessions.Current is { DrawCalled: true } s && takenFor == s.Id
            ? answers.LastOrDefault(a => a.Seat == seat && a.Hand == s.Hands.Count)?.Ready
            : null;

    /// <summary>A second winner on the last discard is looked for until this long after it, once the game is over.</summary>
    private static readonly TimeSpan AfterTheEnd = TimeSpan.FromMinutes(5);

    private bool Listening(GameSession s) => s.IsOver
        ? s.PlayersDeclare && (s.CanAddRonWinner || s.ThirdRonWinner is not null) && sessions.Now - s.Hands[^1].FinishedAt < AfterTheEnd
        : s.PlayersDeclare || s.Settings is JapaneseSettings;

    public event Action? Changed;

    /// <summary>Frees a seat claimed by mistake. Returns an error to show, or null.</summary>
    public async Task<string?> FreeSeatAsync(int seat)
    {
        if (sessions.Current is not { } current) return null;
        try
        {
            await api.FreeSeatAsync(current.Id, seat);
            await CheckAsync();
            return null;
        }
        catch (ApiException e)
        {
            return e.Message;
        }
    }

    private async Task RunAsync()
    {
        while (true)
        {
            await wake.WaitAsync(Every, default);
            Follow();
            // Looking at this phone's own game costs nothing; asking the server does.
            if (following?.IsLive == true && !news && sessions.Now - asked < Live.Anyway) continue;
            news = false;
            asked = sessions.Now;
            try
            {
                await CheckAsync();
            }
            catch (ApiException)
            {
                news = true; // offline or busy: try again next time
            }
        }
    }

    /// <summary>Follows the game being kept, for as long as players may declare something in it.</summary>
    private void Follow()
    {
        (Guid, string)? wanted = Asking is { } game ? (game.Id, account.Key!) : null;
        if (wanted == followed) return;
        following?.Dispose();
        followed = wanted;
        news = true;
        following = wanted is { } w ? live.FollowGame(w.Item1, w.Item2, _ =>
        {
            news = true;
            wake.Poke();
        }) : null;
    }

    /// <summary>The game players may declare something in, or null.</summary>
    private GameSession? Asking => account.Key is not null && sync.ShareCode is not null && sessions.Current is { } current && Listening(current) ? current : null;

    private async Task CheckAsync()
    {
        if (Asking is not { } current)
        {
            if (Taken.Count > 0) Set([], null);
            return;
        }
        var table = await api.GetTableAsync(current.Id);
        if (!table.Taken.SequenceEqual(Taken) || takenFor != current.Id) Set(table.Taken, current.Id);

        var ready = table.Calls.Where(c => c.Kind == TableCallKind.Tenpai).ToList();
        if (!ready.SequenceEqual(answers))
        {
            answers = ready;
            Changed?.Invoke();
        }

        foreach (var call in table.Calls)
        {
            if (call.Kind == TableCallKind.Tenpai || !handled.Add(call.Id)) continue;
            // The game may have moved on while the call was on its way.
            if (sessions.Current is not { } now || now.Id != current.Id || call.Seat is < 0 or >= GameSession.PlayerCount) continue;
            if (call.Kind == TableCallKind.Win) RecordWin(now, call);
            else if (!now.IsOver && now.Hands.Count == call.Hand && !now.PendingRiichi[call.Seat]) RecordRiichi(call.Seat);
        }
    }

    private void RecordRiichi(int seat)
    {
        try
        {
            sessions.ToggleRiichi(seat);
        }
        catch (Exception e) when (e is InvalidOperationException or ArgumentException)
        {
            // Not possible now (for one, too few points): the keeper sees no stick and can sort it out.
        }
    }

    private void RecordWin(GameSession now, TableCallDto call)
    {
        if (!now.PlayersDeclare || call.Win is not { } win) return;
        string? error = null;
        try
        {
            sessions.RecordDeclaredWin(win, call.Seat, call.Hand);
        }
        catch (Exception e) when (e is InvalidOperationException or FormatException)
        {
            error = e.Message;
        }
        LastWin = new WinNews(now.Id, call.Seat, sessions.Current!.Hands.Count, error);
        Changed?.Invoke();
    }

    private void Set(IReadOnlyList<bool> taken, Guid? id)
    {
        Taken = taken;
        takenFor = id;
        Changed?.Invoke();
    }
}
