using MahjongSessionKeeper.Domain.Sessions;

namespace MahjongSessionKeeper.App.Services;

public static class Labels
{
    public static string Name(this Wind wind) => wind.ToString();

    public static string Char(this Wind wind) => "東南西北"[(int)wind].ToString();

    public static string Signed(int n) => n > 0 ? $"+{n:N0}" : n.ToString("N0");
}
