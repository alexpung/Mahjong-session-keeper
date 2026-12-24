using MahjongSessionKeeper.App.Services;
using MahjongSessionKeeper.Domain.Rules.Japanese.Scoring;
using MahjongSessionKeeper.Domain.Tiles;

namespace MahjongSessionKeeper.App.Tests;

/// <summary>Two indicators side by side in a photo: dora and ura-dora after riichi, both dora without.</summary>
public class RiichiContextTests
{
    private static readonly Tile Left = Tile.Parse("3m"), Right = Tile.Parse("4z");

    [Fact]
    public void A_pair_follows_riichi_as_it_is_ticked_and_unticked()
    {
        var context = new RiichiContext();
        context.SetFromPhoto([Left], [Right], sideBySide: true);
        Assert.Equal([Left, Right], context.Dora);
        Assert.Empty(context.Ura);

        context.Riichi = RiichiCall.Riichi;
        context.ArrangePair();
        Assert.Equal([Left], context.Dora);
        Assert.Equal([Right], context.Ura);

        context.Riichi = RiichiCall.None;
        context.ArrangePair();
        Assert.Equal([Left, Right], context.Dora);
        Assert.Empty(context.Ura);
    }

    [Fact]
    public void Indicators_changed_by_hand_stay_as_they_are()
    {
        var context = new RiichiContext();
        context.SetFromPhoto([Left], [Right], sideBySide: true);
        context.Dora.RemoveAt(1);
        context.Riichi = RiichiCall.Riichi;
        context.ArrangePair();
        Assert.Equal([Left], context.Dora);
        Assert.Empty(context.Ura);
    }

    [Fact]
    public void One_above_the_other_stays_dora_and_ura()
    {
        var context = new RiichiContext();
        context.SetFromPhoto([Left], [Right], sideBySide: false);
        Assert.Equal([Left], context.Dora);
        Assert.Equal([Right], context.Ura);
    }
}
