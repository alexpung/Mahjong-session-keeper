using MahjongSessionKeeper.Domain.Sessions;
using MahjongSessionKeeper.Domain.Tiles;

namespace MahjongSessionKeeper.Domain.Rules.ZungJung.Scoring;

/// <summary>
/// A sample winning hand for each Zung Jung pattern that the tiles show, for the pattern reference.
/// Each one scores its pattern (the tests check). The winner sits South; bonuses (9.x) have none,
/// since they depend on how the hand was won, not its tiles.
/// </summary>
public static class ZungJungPatternExamples
{
    public const Wind Seat = Wind.South;

    private static readonly Dictionary<string, WinningHand> Hands = new()
    {
        ["1.1"] = Hand("234m567m345p678s99p", "9p"),
        ["1.2"] = Hand("123m456p789s111z55s", "5s"),
        ["1.3"] = Hand("234m456p345s88m", "8m", melds: [Meld.Chow(T("6s"))]),
        ["2.1.1"] = Hand("123m789m11z", "1z", melds: [Meld.Pung(T("5z")), Meld.Chow(T("3m"))]),
        ["2.1.2"] = Hand("123m789m22m", "2m", melds: [Meld.Chow(T("3m")), Meld.Pung(T("6m"))]),
        ["2.2"] = Hand("11123455678999m", "5m", selfDrawn: true),
        ["3.1"] = Hand("123m456p789s55s", "5s", melds: [Meld.Pung(T("7z"))]),
        ["3.2.1"] = Hand("666z77z123m456p", "7z", melds: [Meld.Pung(T("5z"))]),
        ["3.2.2"] = Hand("555z666z777z123m55p", "5p"),
        ["3.3.1"] = Hand("111z222z33z123m456p", "3z"),
        ["3.3.2"] = Hand("111z222z333z123m55p", "5p"),
        ["3.3.3"] = Hand("111z222z333z44z123m", "4z"),
        ["3.3.4"] = Hand("111z222z333z444z55m", "5m"),
        ["3.4"] = Hand("111z222z555z666z77z", "7z"),
        ["4.1"] = Hand("444p777s22m", "2m", melds: [Meld.Pung(T("1m")), Meld.Pung(T("9s"))]),
        ["4.2.1"] = Hand("111m444p123s456s99m", "9m"),
        ["4.2.2"] = Hand("111m444p777s456s99m", "9m"),
        ["4.2.3"] = Hand("111m444p777s999s22m", "2m"),
        ["4.3.1"] = Hand("123m456p789s55s", "5s", melds: [Meld.Kong(T("9m"))]),
        ["4.3.2"] = Hand("123m456p55s", "5s", melds: [Meld.Kong(T("9m")), Meld.Kong(T("1p"))]),
        ["4.3.3"] = Hand("456p55s", "5s", melds: [Meld.Kong(T("9m")), Meld.Kong(T("1p")), Meld.Kong(T("7s"))]),
        ["4.3.4"] = Hand("55s", "5s", melds: [Meld.Kong(T("9m")), Meld.Kong(T("1p")), Meld.Kong(T("7s")), Meld.Kong(T("3m"), concealed: true)]),
        ["5.1.1"] = Hand("123m123m456p789s55s", "5s"),
        ["5.1.2"] = Hand("123m123m456p456p55s", "5s"),
        ["5.1.3"] = Hand("123m123m123m789p99s", "9s"),
        ["5.1.4"] = Hand("123m123m123m123m99s", "9s"),
        ["6.1"] = Hand("123m123p456s99m", "9m", melds: [Meld.Chow(T("1s"))]),
        ["6.2.1"] = Hand("555m555p55s123m789p", "5s"),
        ["6.2.2"] = Hand("555m555p555s123m99p", "9p"),
        ["7.1"] = Hand("123m456m234p55s", "5s", melds: [Meld.Chow(T("7m"))]),
        ["7.2.1"] = Hand("333m444m555m789p22s", "2s"),
        ["7.2.2"] = Hand("333m444m555m666m22s", "2s"),
        ["8.1.1"] = Hand("123m789p111z99s", "9s", melds: [Meld.Chow(T("7s"))]),
        ["8.1.2"] = Hand("123m789p123s789s99m", "9m"),
        ["8.1.3"] = Hand("111m999p111z999s11s", "1s"),
        ["8.1.4"] = Hand("111m999m111p999s11s", "1s"),
        ["10.1"] = Hand("19m19p19s12345677z", "7z"),
        ["10.2"] = Hand("1155m2288p3399s66z", "6z"),
    };

    public static IReadOnlyDictionary<string, WinningHand> All => Hands;

    public static WinningHand? For(string number) => Hands.GetValueOrDefault(number);

    private static Tile T(string tile) => Tile.Parse(tile);

    private static WinningHand Hand(string concealed, string winning, bool selfDrawn = false, Meld[]? melds = null) =>
        new(Tile.ParseMany(concealed), melds ?? [], T(winning), selfDrawn, Seat);
}
