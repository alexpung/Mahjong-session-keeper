using MahjongSessionKeeper.Domain.Rules;
using MahjongSessionKeeper.Domain.Rules.Custom;
using MahjongSessionKeeper.Domain.Sessions;

namespace MahjongSessionKeeper.App.Forms;

/// <summary>Rules in the organizer's own words, as they are typed; becomes a <see cref="CustomSettings"/>.</summary>
public sealed class CustomForm
{
    public string Name { get; set; } = "";
    public string Description { get; set; } = "";
    public int? StartingScore { get; set; } = 0;
    public bool SplitTies { get; set; } = true;

    public static CustomForm From(CustomSettings s) => new() { Name = s.Name, Description = s.Description, StartingScore = s.StartingScore, SplitTies = s.SplitTies };

    /// <summary>As it is typed; <see cref="Domain.Tournaments.TournamentRules.Validate"/> says what is wrong with it.</summary>
    public SettingsSnapshot ToSnapshot() => new()
    {
        Ruleset = RulesetKind.Custom,
        // The table's rules say when a game ends; a tournament game has a length in rounds.
        Rounds = 1,
        StartingScore = StartingScore ?? -1,
        SplitTies = SplitTies,
        CustomName = Name.Trim(),
        CustomDescription = Description.Trim(),
    };
}
