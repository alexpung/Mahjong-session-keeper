using System.Text.Json.Serialization;
using MahjongSessionKeeper.Domain.Sessions;

namespace MahjongSessionKeeper.Domain.Tournaments;

// What the apps and the server send each other about a tournament.

/// <summary>A new tournament.</summary>
public sealed record TournamentSetup(string? Name, TournamentRules? Rules, EntryMode Entry, bool ApproveEntries = false, ScreenBackground Background = ScreenBackground.Green);

/// <summary>The picture itself, fetched when <see cref="Tournament.Logo"/> says there is a new one.</summary>
public sealed record LogoAnswer(string Data);

public enum OrganizerAction
{
    /// <summary>Adds the names in <see cref="OrganizerCommand.Text"/>, one a line.</summary>
    AddPlayers,
    Rename,
    /// <summary>Removes an entry, or lets a player leave once the tournament has started.</summary>
    Remove,
    Restore,
    /// <summary>Takes a player's phone off their entry and makes them a new code.</summary>
    FreePhone,
    OpenEntry,
    ChangeRules,
    ChangeRounds,
    Pair,
    PairAgain,
    Unpair,
    Swap,
    StartRound,
    RunClock,
    AddTime,
    /// <summary>Counts the round; with <see cref="OrganizerCommand.On"/> also while tables are still playing, which ends their games.</summary>
    FinishRound,
    ReopenRound,
    End,
    Show,
    NewJudgeCode,
    ChangeSchedule,
    /// <summary>A break of <see cref="OrganizerCommand.Number"/> minutes from now, called <see cref="OrganizerCommand.Text"/>.</summary>
    StartBreak,
    EndBreak,
    ChangeShowcase,
    /// <summary>Adds the names in <see cref="OrganizerCommand.Text"/> as replacement players, who aren't ranked.</summary>
    AddSubstitutes,
    /// <summary>A player is missing: their table waits <see cref="OrganizerCommand.Number"/> minutes from the start of the round.</summary>
    WaitFor,
    /// <summary>The missing player is there, with a penalty of <see cref="OrganizerCommand.Number"/> points for being late.</summary>
    Arrived,
    /// <summary>
    /// <see cref="OrganizerCommand.Other"/>, or a new replacement player called <see cref="OrganizerCommand.Text"/>, plays on for a player, who gets a
    /// penalty of <see cref="OrganizerCommand.Number"/> points and with <see cref="OrganizerCommand.On"/> is disqualified.
    /// </summary>
    Replace,
    /// <summary>Undoes a replacement.</summary>
    PutBack,
    /// <summary>Whether new entries with the shared code wait until the organizer lets them in.</summary>
    ApproveEntries,
    /// <summary>Lets in those of <see cref="Tournament.Waiting"/> in <see cref="OrganizerCommand.Several"/>.</summary>
    LetIn,
    /// <summary>Takes them off the list instead.</summary>
    TurnAway,
    /// <summary>Removes the entries in <see cref="OrganizerCommand.Several"/>, before the start.</summary>
    RemoveSeveral,
    /// <summary>Of the players in <see cref="Tournament.OpenTie"/>, those in <see cref="OrganizerCommand.Several"/> go on.</summary>
    DecideTie,
    /// <summary>Takes that choice back, until the next round is paired.</summary>
    UndoTieDecision,
    /// <summary>The big screen gets <see cref="OrganizerCommand.Background"/>.</summary>
    ChangeBackground,
    /// <summary>The logo in <see cref="OrganizerCommand.Text"/>, as a data: URL, goes on the big screen; without one, the logo comes off.</summary>
    ChangeLogo,
    /// <summary>Puts <see cref="OrganizerCommand.Text"/> in place of a player's name in every round, and takes out what the judges wrote about them.</summary>
    EraseName,
}

/// <summary>Something the organizer does; which of the rest is used depends on the action.</summary>
public sealed record OrganizerCommand(OrganizerAction Action, int? Player = null, int? Other = null, string? Text = null, int? Number = null,
    bool On = false, TournamentRules? Rules = null, TournamentScreen Screen = TournamentScreen.Auto, TournamentSchedule? Schedule = null, HandShowcase? Showcase = null,
    IReadOnlyList<int>? Several = null, ScreenBackground Background = ScreenBackground.Green);

public enum PlayerAction
{
    Riichi,
    Win,
    /// <summary>Nobody won: recorded at once, or in riichi each player is asked whether they were ready.</summary>
    Draw,
    /// <summary>Takes back the question who was ready, before all have answered.</summary>
    CancelDraw,
    AbortiveDraw,
    /// <summary>Ready (<see cref="PlayerCall.Ready"/>) or not, at the draw being asked about.</summary>
    Tenpai,
    /// <summary>Asks for a judge at the table, whatever hand it is at and also once its game is over.</summary>
    CallJudge,
    /// <summary>No judge is needed after all.</summary>
    CancelJudge,
}

/// <summary>Something a seated player declares from their phone.</summary>
/// <param name="Hand">How many hands had been recorded when they did: it counts only for that hand.</param>
public sealed record PlayerCall(PlayerAction Action, int Hand, WinDeclaration? Win = null, bool Ready = false);

public enum JudgeAction
{
    /// <summary>Takes back the last hand, or reopens a game that was ended.</summary>
    Undo,
    /// <summary>Declares riichi for a seat, or takes it back.</summary>
    Riichi,
    Win,
    Draw,
    AbortiveDraw,
    Nagashi,
    CancelDraw,
    /// <summary>A correction: points added to a seat's score at the table, or taken off it.</summary>
    Adjust,
    /// <summary>Enters the final scores, for a table that kept score some other way, and ends its game.</summary>
    SetScores,
    End,
    /// <summary>A penalty of <see cref="JudgeCall.Amount"/> points: it comes off the result, not the score at the table.</summary>
    Penalty,
    /// <summary>Takes back the penalty, the sticks or the correction given at <see cref="JudgeCall.Given"/>.</summary>
    CancelPenalty,
    /// <summary>A small penalty at the table: <see cref="JudgeCall.Amount"/> points as sticks into the pool, for the next winner.</summary>
    PoolPenalty,
    /// <summary>The seat's hand is dead: it can't win the hand being played, and counts as not ready at a draw. Taken back with <see cref="CancelPenalty"/>.</summary>
    DeadHand,
    /// <summary>A warning for a minor offence: it costs nothing and goes on the record. Taken back with <see cref="CancelPenalty"/>.</summary>
    Warn,
    /// <summary>A judge is on the way to the table that called one.</summary>
    Answer,
    /// <summary>The call that a judge answered is dealt with.</summary>
    ClearCall,
}

/// <summary>Something a judge does at a table.</summary>
/// <param name="Hand">How many hands were recorded when the judge looked: refused when the table has moved on.</param>
public sealed record JudgeCall(JudgeAction Action, int Hand, int? Seat = null, WinDeclaration? Win = null, IReadOnlyList<bool>? Tenpai = null,
    int Amount = 0, string? Note = null, IReadOnlyList<int>? Scores = null, DateTimeOffset? Given = null);

/// <summary>A code someone entered: a tournament's, a player's own or a judge's.</summary>
/// <param name="Name">The nickname, to enter as a player with the tournament's code.</param>
public sealed record EntryRequest(string? Code, string? Name = null);

public enum EntryKind
{
    /// <summary>The tournament's code, without a name yet: ask for one.</summary>
    Tournament,
    Player,
    Judge,
}

/// <param name="Code">The tournament's code.</param>
public sealed record EntryAnswer(EntryKind Kind, string Code, string Name);

/// <summary>The server's public key, which a browser needs to let it send notifications.</summary>
public sealed record AlertKey(string Key);

/// <summary>A judge's phone asks for a notification whenever a table calls, also while it is locked; or no longer does.</summary>
/// <param name="Endpoint">Where the browser's maker takes messages for this phone.</param>
/// <param name="P256dh">The browser's public key, to encrypt them with; base64url, like <paramref name="Auth"/>.</param>
/// <param name="Language">The language the app is in on that phone.</param>
/// <param name="Try">Send one now, to show that it works.</param>
public sealed record AlertRequest(string? Endpoint, string? P256dh = null, string? Auth = null, string? Language = null, bool On = true, bool Try = false);

/// <summary>A table's call for a judge. It ends when a judge says so or does something there, or once they came and play went on.</summary>
/// <param name="Seat">Whose phone called.</param>
/// <param name="Coming">A judge has said they are on the way.</param>
public sealed record JudgeWanted(int Seat, DateTimeOffset At, bool Coming = false);

/// <summary>Where a table's game is, for the big screen, the players and the judges.</summary>
/// <param name="Points">What each seat would get for the tournament if the game ended now, in tenths; null before anything has happened.</param>
/// <param name="Places">Each seat's place if the game ended now.</param>
/// <param name="JudgeWanted">The table's call for a judge, or null.</param>
public sealed record LiveTable(int Number, IReadOnlyList<int> Scores, int Hands, HandPosition Position, bool Over, bool DrawCalled,
    IReadOnlyList<int>? Points = null, IReadOnlyList<int>? Places = null, JudgeWanted? JudgeWanted = null)
{
    /// <inheritdoc cref="TableResult.FormerPenalties"/>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyDictionary<int, int>? FormerPenalties { get; init; }

    /// <summary>What the judges gave at the table so far; only for the organizer and the judges.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<TablePenalty>? Penalties { get; init; }

    /// <inheritdoc cref="TableResult.Played"/>
    public bool Played { get; init; }

    public static LiveTable Of(int number, GameSession s, JudgeWanted? wanted = null)
    {
        var result = s.Hands.Count > 0 || s.Adjustments.Count > 0 || s.IsOver ? TableResult.Of(s) : null;
        return new(number, [.. s.Scores], s.Hands.Count, s.Position, s.IsOver, s.DrawCalled, result?.Points, result?.Places, wanted) { FormerPenalties = result?.FormerPenalties, Penalties = result?.Penalties, Played = result?.Played == true };
    }
}

/// <summary>A tournament as the big screen, a player or a judge sees it.</summary>
/// <param name="Now">The server's time, so that every clock in the hall shows the same.</param>
/// <param name="Me">The player this phone plays for, with their own code and their table in the current round.</param>
/// <param name="Tenpai">What this player answered at the draw being asked about.</param>
/// <param name="Judge">This phone may correct tables.</param>
/// <param name="Live">The tables of the current round, when asked for.</param>
/// <param name="BigHands">The hands to show off now, biggest first, when the tables are asked for.</param>
/// <param name="SameTournament">The tournament itself is left out: it is as in the copy the caller holds (see <see cref="Onto"/>).</param>
/// <param name="SameTable">So is the player's own table.</param>
/// <param name="WaitingAs">The name this phone asked to enter with, while the organizer hasn't let it in.</param>
public sealed record TournamentView(string Code, Tournament Tournament, DateTimeOffset Now, int? Me = null, string? MyCode = null,
    SessionSnapshot? Table = null, bool? Tenpai = null, bool Judge = false, IReadOnlyList<LiveTable>? Live = null,
    IReadOnlyList<BigHand>? BigHands = null, bool SameTournament = false, bool SameTable = false, string? WaitingAs = null)
{
    /// <summary>This answer made whole with what was left out of it, from the copy it was asked with.</summary>
    public TournamentView Onto(TournamentView held) => this with
    {
        Tournament = SameTournament ? held.Tournament : Tournament,
        Table = SameTable ? held.Table : Table,
        SameTournament = false,
        SameTable = false,
    };
}

/// <summary>A tournament as its organizer sees it: with every player's code.</summary>
public sealed record OrganizerView(Guid Id, string Code, string JudgeCode, Tournament Tournament, DateTimeOffset Now, DateTimeOffset ExpiresAt,
    IReadOnlyList<LiveTable> Live);

public sealed record TournamentSummary(Guid Id, string Name, string Code, DateTimeOffset UpdatedAt, int Players, int Rounds, bool IsOver);
