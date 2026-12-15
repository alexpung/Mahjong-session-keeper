namespace MahjongSessionKeeper.App.Services;

public static class Labels
{
    public static string Signed(int n) => n > 0 ? $"+{n:N0}" : n.ToString("N0");
}
