namespace MahjongSessionKeeper.App.Services;

/// <summary>
/// The pages search engines may show (the ones in sitemap.xml), each at an address per language: /guide in
/// English, /zh/guide in Chinese and /ja/guide in Japanese. A crawler has no saved language, so it only finds
/// a translation that has its own address. tools/prerender writes a file for each, with this title and description.
/// </summary>
public static class PublicPages
{
    public const string Site = "https://mjkeeper.win";

    /// <param name="Path">The English address, without the leading slash.</param>
    public sealed record Page(string Path, Wording Title, Wording Description);

    public sealed record Wording(string English, string Chinese, string Japanese)
    {
        public string In(Language language) => language switch
        {
            Language.English => English,
            Language.Japanese => Japanese,
            _ => Chinese,
        };
    }

    public static readonly IReadOnlyList<Page> All =
    [
        new("",
            new("Mahjong score keeper and riichi calculator from a photo", "麻雀記分及計番：影相即計分，支援中庸麻雀及日本麻雀", "麻雀の点数計算とスコア記録：写真を撮るだけ"),
            new("Free mahjong score keeper for your phone. Photograph the winning hand to score it, in riichi or Zung Jung rules, share live scores and run tournaments.",
                "免費麻雀記分網頁程式，毋須登入。拍下食糊的牌即可計番計分，支援中庸麻雀及日本麻雀（立直），可即時分享分數，亦可舉辦比賽。",
                "無料の麻雀スコア記録アプリ。和了った手牌を撮影すると、役・翻・符・点数を自動で計算します。リーチ麻雀と中庸麻雀に対応。点数のリアルタイム共有や大会の運営もできます。")),
        new("table",
            new("Mahjong score sheet for one table, free on your phone", "單桌麻雀記分：用手機記錄一場牌局", "麻雀の点数記録：1卓の対局をスマホで"),
            new("Keep score of a mahjong game at one table: riichi with honba and riichi sticks, or Zung Jung. Seats, dealer and totals are worked out for you.",
                "為一桌麻雀牌局記分：日本麻雀（本場及立直棒）或中庸麻雀。自動處理座位、莊家及總分。",
                "1卓の麻雀対局の点数を記録します。リーチ麻雀（本場・供託）と中庸麻雀に対応し、席順・親・合計点は自動で管理します。")),
        new("hand",
            new("Riichi hand score calculator: photo, tiles or han and fu", "日本麻雀單手牌計分：影相、輸入牌或番符", "麻雀の点数計算：写真・牌・役と符から"),
            new("What is a riichi hand worth? Photograph it, tap in the tiles, or enter the yaku and fu, and see the points for the dealer and a non-dealer.",
                "這手日本麻雀牌值多少點？拍照、輸入牌，或選擇役及符數，即可看到莊家及閒家的點數。",
                "リーチ麻雀の手牌が何点かをすぐ計算。写真を撮る、牌を入力する、役と符を選ぶだけで、親と子それぞれの点数と支払いがわかります。")),
        new("guide",
            new("How to score a mahjong hand from a photo – Mahjong Session Keeper", "使用說明：影相計番及記分 – 麻雀記分", "使い方：写真で点数計算・対局の記録 – 麻雀スコア記録"),
            new("How to keep score of a mahjong game on your phone: photograph the winning hand, fix the tiles, record riichi and draws, and show the scores on a big screen.",
                "用手機為麻雀牌局記分的方法：拍攝食糊的牌、更正辨認結果、記錄立直及流局，並在其他手機或大螢幕顯示分數。",
                "スマホで麻雀の対局を記録する方法。和了った手牌の撮影、読み取りの修正、リーチや流局の記録、他のスマホや大画面での点数表示を説明します。")),
        new("guide/tournament",
            new("How to run a mahjong tournament – Mahjong Session Keeper", "如何舉辦麻雀比賽 – 麻雀記分", "麻雀大会の開き方 – 麻雀スコア記録"),
            new("A guide to running a mahjong tournament with phones: entry codes, pairings, the round clock, judges, penalties, standings and a big screen for the hall.",
                "用手機舉辦麻雀比賽的說明：報名代碼、編排對手、每輪計時、裁判、罰分、排名及場地大螢幕。",
                "スマホで麻雀大会を運営するためのガイド。エントリーコード、組み合わせ、時計、審判、罰符、順位表、会場の大画面について説明します。")),
        new("tournament",
            new("Free mahjong tournament software: pairings, clock and standings", "免費麻雀比賽程式：編排、計時及排名", "無料の麻雀大会運営アプリ：組み合わせ・時計・順位表"),
            new("Organize, judge or play a mahjong tournament in the browser, free. Pairs the tables, runs the clock, keeps every table's score and shows live standings.",
                "免費在瀏覽器主辦、裁判或參加麻雀比賽：自動編排牌桌、控制計時、記錄每桌分數，並即時顯示排名。",
                "麻雀大会の主催・審判・参加がブラウザで無料でできます。卓の組み合わせ、時計、全卓の点数記録、リアルタイムの順位表に対応しています。")),
        new("terms",
            new("Terms of use – Mahjong Session Keeper", "使用條款 – 麻雀記分", "利用規約 – 麻雀スコア記録"),
            new("The terms of use of Mahjong Session Keeper, for scorekeepers, for players in a tournament and for those who organize one.",
                "麻雀記分的使用條款，適用於記分者、參加比賽的玩家及比賽主辦。",
                "麻雀スコア記録の利用規約。記録者、大会の参加者、大会の主催者に適用されます。")),
        new("privacy",
            new("Privacy – Mahjong Session Keeper", "私隱 – 麻雀記分", "プライバシー – 麻雀スコア記録"),
            new("What Mahjong Session Keeper keeps about your games and tournaments, for how long, who can see it, and how to have your name taken out.",
                "麻雀記分會保存哪些牌局及比賽資料、保存多久、誰可以看到，以及如何移除你的名字。",
                "麻雀スコア記録が対局や大会について保存する内容、保存期間、見られる人、名前を消す方法について説明します。")),
    ];

    /// <summary>The page's title in the current language, for its PageTitle.</summary>
    public static string Title(string path, Language language) => All.First(p => p.Path == path).Title.In(language);

    /// <summary>Where a public page is in a language: "guide" is "zh/guide" in Chinese. No leading slash.</summary>
    public static string Address(string path, Language language)
    {
        var folder = Folder(language);
        return folder == "" ? path : path == "" ? folder : $"{folder}/{path}";
    }

    /// <summary>The language an address asks for; null for the English ones, which follow the phone's language.</summary>
    public static Language? LanguageOf(string address) => Find(address) is { Folder: not "" } found
        ? found.Folder == "ja" ? Language.Japanese : Language.Chinese
        : null;

    /// <summary>The same page in another language, with its query; null when the address isn't a public page or doesn't change.</summary>
    public static string? Switch(string address, Language language)
    {
        if (Find(address) is not { } found) return null;
        var to = Address(found.Path, language) + address[PathOf(address).Length..];
        return to == address ? null : to;
    }

    private static string Folder(Language language) => language switch
    {
        Language.English => "",
        Language.Japanese => "ja",
        _ => "zh",
    };

    private static string PathOf(string address) => address.Split('?', '#')[0];

    private static (string Folder, string Path)? Find(string address)
    {
        var path = PathOf(address).TrimEnd('/');
        var folder = path is "zh" or "ja" || path.StartsWith("zh/") || path.StartsWith("ja/") ? path[..2] : "";
        if (folder != "") path = path.Length > 3 ? path[3..] : "";
        return All.Any(p => p.Path == path) ? (folder, path) : null;
    }
}
