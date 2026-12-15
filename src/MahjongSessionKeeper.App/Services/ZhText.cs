using System.Collections.Concurrent;
using System.Text.RegularExpressions;

namespace MahjongSessionKeeper.App.Services;

/// <summary>
/// Traditional Chinese for the app's English text, Hong Kong mahjong terms. Pattern names are the
/// official Zung Jung v3.3 ones (zj-mahjong.info). Messages with values in them (from the rules, the
/// server or the browser) are matched by templates, where {0}, {1}… stand for the values.
/// </summary>
public static partial class ZhText
{
    private static readonly Dictionary<string, string> Exact = new()
    {
        // App and navigation
        ["Mahjong Session Keeper"] = "麻雀記分",
        ["Choose the rules for a new session."] = "為新牌局選擇規則。",
        ["Who's playing? Seats are drawn at random."] = "誰來打？座位會隨機抽出。",
        ["A session is in progress."] = "有一場牌局正在進行。",
        ["Return to it"] = "返回牌局",
        ["Carry on a saved session"] = "繼續已儲存的牌局",
        ["Ruleset"] = "規則",
        ["Choose a ruleset…"] = "選擇規則…",
        ["Zung Jung"] = "中庸麻雀",
        ["Japanese (Riichi)"] = "日本麻雀（立直）",
        ["Next: players"] = "下一步：玩家",
        ["Players"] = "玩家",
        ["Start session"] = "開始牌局",
        ["Back to settings"] = "返回設定",
        ["Not found"] = "找不到頁面",
        ["Back"] = "返回",
        ["Scores"] = "分數",
        ["Close"] = "關閉",
        ["Cancel"] = "取消",
        ["Undo"] = "撤銷",
        ["Remove"] = "移除",
        ["Change"] = "更改",
        ["Try again"] = "再試",

        // Settings
        ["Payment on a discard win"] = "食出銃時的賠付",
        ["On a self-drawn win, everyone pays the hand value under either option."] = "自摸時，兩種方式都是三家各付牌值。",
        ["Everyone pays the same"] = "三家同付",
        ["Everyone pays up to a cap; the discarder pays the rest"] = "其餘兩家付至上限，出銃者付餘數",
        ["Cap (points)"] = "上限（分）",
        ["Chicken hand"] = "雞和",
        ["Chicken hand value"] = "雞和分值",
        ["1 point"] = "1 分",
        ["0 points"] = "0 分",
        ["Not allowed"] = "不准雞和",
        ["Session length"] = "牌局長度",
        ["Limited by rounds"] = "按圈數",
        ["Rounds"] = "圈數",
        ["Limited by time"] = "按時間",
        ["Minutes"] = "分鐘",
        ["Chips"] = "籌碼",
        ["Starting chips per player"] = "每位玩家的起始籌碼",
        ["When a player goes below zero"] = "有玩家輸至負數時",
        ["Keep playing"] = "繼續打",
        ["End the session"] = "結束牌局",

        // Account and saving
        ["Sign in to save sessions and show the scores on a big screen."] = "登入後可儲存牌局，並在大螢幕顯示分數。",
        ["Sign in with an allowed Google account to show the scores live."] = "以獲准的 Google 帳戶登入，即時顯示分數。",
        ["Sessions are saved and shown live on the big-screen display."] = "牌局會自動儲存，並即時顯示在大螢幕上。",
        ["Open the display"] = "打開大螢幕",
        ["Sign out"] = "登出",
        ["Signing in…"] = "登入中…",
        ["Not signed in: scores stay on this phone."] = "未登入：分數只留在這部手機。",
        ["Sign in to show them on a big screen."] = "登入以在大螢幕顯示。",
        ["Saving…"] = "儲存中…",
        ["Saved"] = "已儲存",
        ["live on the display"] = "大螢幕即時顯示",
        ["Not saved:"] = "未儲存：",
        ["Sign in first."] = "請先登入。",
        ["Can't reach the score server. Check the connection."] = "無法連接記分伺服器，請檢查網絡。",
        ["The score server took too long to answer."] = "記分伺服器回應太慢。",
        ["Your sign-in has expired. Sign in again."] = "登入已過期，請重新登入。",
        ["Google sign-in couldn't be verified. Try again."] = "無法核實 Google 登入，請再試。",
        ["Missing Google credential."] = "缺少 Google 登入資料。",
        ["The session id doesn't match the address."] = "牌局編號與網址不符。",

        // Scoreboard
        ["No session in progress"] = "沒有進行中的牌局",
        ["Start a new session"] = "開始新牌局",
        ["Session over."] = "牌局結束。",
        ["Time is up: this is the last hand."] = "時間已到：這是最後一局。",
        ["Dealer"] = "莊家",
        ["Seats were drawn at random. Listed in turn order: the dealer (East) plays first."] = "座位已隨機抽出，按次序排列：莊家（東）先打。",
        ["Declare winner"] = "食糊",
        ["Draw (no winner)"] = "流局",
        ["Undo last hand"] = "撤銷上一局",
        ["New session"] = "新牌局",
        ["Hands"] = "牌局紀錄",
        ["End session now"] = "現在結束牌局",
        ["Tap again to end the session (it stays saved)"] = "再按一次結束牌局（紀錄會保留）",
        ["Tap again to end the session and lose these scores"] = "再按一次結束牌局（分數將會失去）",

        // Why a session ended (from the rules)
        ["A player's score went below zero."] = "有玩家的分數跌至負數。",
        ["The time limit has passed."] = "已過時限。",

        // Declaring a win
        ["No hand in progress"] = "沒有進行中的牌局",
        ["Back to the scores"] = "返回分數",
        ["This ruleset doesn't support scoring yet."] = "這套規則暫時未支援計分。",
        ["Self-drawn"] = "自摸",
        ["On a discard"] = "食出銃",
        ["Retake photo"] = "重新拍攝",
        ["Lay the winning hand out in a row, including melds, and fill the frame with it."] = "把食糊的牌連同上碰槓排成一行，填滿畫面。",
        ["Capture hand"] = "拍攝",
        ["Choose a photo"] = "選擇相片",
        ["Enter tiles by hand"] = "手動輸入",
        ["Try the camera again"] = "再試相機",
        ["Loading the tile recogniser… (about 25 MB the first time)"] = "正在載入認牌功能…（首次約 25 MB）",
        ["Loading the tile recogniser…"] = "正在載入認牌功能…",
        ["Recognising tiles…"] = "認牌中…",
        ["The camera needs a secure (HTTPS) connection."] = "相機需要安全（HTTPS）連線。",
        ["This browser does not support camera access."] = "這個瀏覽器不支援相機。",
        ["Camera permission was denied. Allow camera access for this site in your browser settings, then try again."] = "相機權限被拒絕。請在瀏覽器設定中允許這個網站使用相機，然後再試。",
        ["No camera was found on this device."] = "這部裝置找不到相機。",
        ["This browser cannot open the camera here. Try another browser."] = "這個瀏覽器無法在這裏開啟相機，請換另一個瀏覽器。",
        ["The camera is being used by another app. Close it, then try again."] = "相機正被其他應用程式使用，請先關閉再試。",
        ["The camera isn't ready yet."] = "相機尚未準備好。",
        ["No photo was chosen."] = "未選擇相片。",
        ["Unknown error."] = "未知錯誤。",
        ["Captured hand"] = "拍下的牌",
        ["Tiles in hand"] = "手牌",
        ["Add a tile"] = "加一隻牌",
        ["Change to"] = "改為",
        ["Choose a tile"] = "選擇一隻牌",
        ["Winning tile"] = "食糊的牌",
        ["Select 3 tiles for a chow or pung, or 4 for a kong."] = "選 3 隻牌組成吃或碰，或 4 隻組成槓。",
        ["Tap tiles to select them."] = "按牌以選取。",
        ["Mark the tile they won on with “Winning tile”."] = "用「食糊的牌」標記食糊的那隻牌。",
        ["Tiles outlined in red are unclear, so check them."] = "紅框的牌未能認清，請檢查。",
        ["Declared melds"] = "上碰槓",
        ["found in photo"] = "從相片找到",
        ["Melds are found from tiles turned sideways. If one is wrong, for example the winning tile laid sideways, tap Undo."] = "橫放的牌會被當作上碰槓。如有錯誤（例如食糊的牌打橫放了），按撤銷。",
        ["Special wins"] = "特別食糊",
        ["Final Draw: won on the last tile of the wall"] = "海底撈月：摸最後一隻牌自摸",
        ["Win on Kong: won on a kong replacement tile"] = "嶺上開花：槓後補牌自摸",
        ["Blessing of Heaven: dealer won on the initial deal"] = "天和：莊家起手即食糊",
        ["Final Discard: won on the last discard"] = "河底撈魚：食最後一隻打出的牌",
        ["Blessing of Earth: won on the dealer's first discard"] = "地和：食莊家打出的第一隻牌",
        ["Not a valid win"] = "不能食糊",
        ["Record win"] = "記錄食糊",
        ["Some tiles weren't recognised (shown as ?). Select each one and change or remove it."] = "有些牌未能認出（顯示為 ?），請逐一選取並更改或移除。",
        ["Add the tiles in the hand, or capture a photo."] = "請加入手牌，或拍攝相片。",
        ["Select the tile they won on and tap “Winning tile”."] = "請選取食糊的牌，再按「食糊的牌」。",
        ["These tiles don't form a winning hand (4 sets and a pair, Seven Pairs or Thirteen Terminals). Check for missing or wrong tiles, and mark declared melds."] = "這些牌不成和牌（四組一對、七對子或十三么九），請檢查有否漏牌或錯牌，並標記上碰槓。",
        ["Only a kong can be declared concealed."] = "只有槓可以是暗槓。",
        ["Choose the winning tile from the tiles in hand."] = "請從手牌中選出食糊的牌。",
        ["Final Discard needs a win on a discard."] = "河底撈魚必須是食出銃。",
        ["Robbing a Kong needs a win on a discard."] = "搶槓必須是食出銃。",
        ["Final Draw needs a self-drawn win."] = "海底撈月必須是自摸。",
        ["Win on Kong needs a self-drawn win."] = "嶺上開花必須是自摸。",
        ["Blessing of Heaven needs a self-drawn win."] = "天和必須是自摸。",
        ["Blessing of Earth needs a win on a discard."] = "地和必須是食出銃。",
        ["Only the dealer can have Blessing of Heaven."] = "只有莊家可以天和。",
        ["The dealer can't have Blessing of Earth."] = "莊家不能地和。",
        ["No scoring patterns: Chicken Hand."] = "沒有番種：雞和。",
        ["No scoring patterns: a Chicken Hand, which these settings don't allow."] = "沒有番種：雞和，但這次設定不准雞和。",
        ["Enter a name for every player."] = "請輸入每位玩家的名字。",
        ["Each player needs a different name."] = "每位玩家的名字必須不同。",

        // Zung Jung v3.3 patterns (official names)
        ["All Sequences"] = "平和",
        ["Concealed Hand"] = "門前清",
        ["No Terminals"] = "斷么九",
        ["Mixed One-Suit"] = "混一色",
        ["Pure One-Suit"] = "清一色",
        ["Nine Gates"] = "九蓮寶燈",
        ["Value Honor"] = "番牌",
        ["Small Three Dragons"] = "小三元",
        ["Big Three Dragons"] = "大三元",
        ["Small Three Winds"] = "小三風",
        ["Big Three Winds"] = "大三風",
        ["Small Four Winds"] = "小四喜",
        ["Big Four Winds"] = "大四喜",
        ["All Honors"] = "字一色",
        ["All Triplets"] = "對對和",
        ["Two Concealed Triplets"] = "二暗刻",
        ["Three Concealed Triplets"] = "三暗刻",
        ["Four Concealed Triplets"] = "四暗刻",
        ["One Kong"] = "一槓",
        ["Two Kong"] = "二槓",
        ["Three Kong"] = "三槓",
        ["Four Kong"] = "四槓",
        ["Two Identical Sequences"] = "一般高",
        ["Two Identical Sequences Twice"] = "兩般高",
        ["Three Identical Sequences"] = "一色三同順",
        ["Four Identical Sequences"] = "一色四同順",
        ["Three Similar Sequences"] = "三色同順",
        ["Small Three Similar Triplets"] = "三色小同刻",
        ["Three Similar Triplets"] = "三色同刻",
        ["Nine-Tile Straight"] = "一氣通貫",
        ["Three Consecutive Triplets"] = "三連刻",
        ["Four Consecutive Triplets"] = "四連刻",
        ["Mixed Lesser Terminals"] = "混全帶么",
        ["Pure Lesser Terminals"] = "純全帶么",
        ["Mixed Greater Terminals"] = "混么九",
        ["Pure Greater Terminals"] = "清么九",
        ["Final Draw"] = "海底撈月",
        ["Final Discard"] = "河底撈魚",
        ["Win on Kong"] = "嶺上開花",
        ["Robbing a Kong"] = "搶槓",
        ["Blessing of Heaven"] = "天和",
        ["Blessing of Earth"] = "地和",
        ["Thirteen Terminals"] = "十三么九",
        ["Seven Pairs"] = "七對子",
        ["Chicken Hand"] = "雞和",

        // Big-screen display and win screen
        ["Big-screen display"] = "大螢幕",
        ["The score server isn't set up for this site yet."] = "這個網站尚未設定記分伺服器。",
        ["Win screen preview"] = "食糊畫面預覽",
        ["Replay"] = "重播",
        ["Follow the latest session"] = "跟隨最新牌局",
        ["Turn the seats to match the table"] = "轉動座位以配合牌桌",
        ["Rotate seats"] = "轉動座位",
        ["Full screen"] = "全螢幕",
        ["Connecting…"] = "連接中…",
        ["Connection lost, reconnecting…"] = "連線中斷，重新連接中…",

        // Guests watching a table with its share code
        ["That isn't a table code. It has 8 letters and numbers, like ABCD-2345."] = "這不是牌桌代碼。代碼有 8 個英文字母和數字，例如 ABCD-2345。",
        ["No table has that code. Check it with the scorekeeper."] = "沒有牌桌使用這個代碼，請向記分員確認。",
        ["This table can no longer be watched: its code was changed or the session was removed."] = "這張牌桌已不能觀看：代碼已更換，或牌局已刪除。",
        ["Too many tries from this network. Wait a few minutes and try again."] = "這個網絡嘗試次數過多，請等幾分鐘再試。",
        ["This table's data couldn't be read."] = "無法讀取這張牌桌的資料。",
        ["No table has that code, or it has been changed."] = "沒有牌桌使用這個代碼，或代碼已更換。",
        ["Too many wrong codes. Wait a while and try again."] = "輸入錯誤代碼次數過多，請稍後再試。",
        ["The server is busy. Try again shortly."] = "伺服器繁忙，請稍後再試。",
        ["Not connected. Retrying every 30 seconds…"] = "未連線，每 30 秒重試…",
        ["Waiting for a session"] = "等待牌局",
        ["Start one on the phone while signed in, and the scores appear here."] = "在手機登入並開始牌局，分數便會顯示在這裏。",
        ["Time is up: last hand"] = "時間已到：最後一局",
        ["Last hand"] = "上一局",
        ["Winning hand"] = "食糊的牌",
        ["Payments"] = "找數",
        ["Patterns"] = "番種",
    };

    /// <summary>Messages with values in them. Each {n} matches any text and is carried over as it is.</summary>
    private static readonly (string English, string Chinese)[] Templates =
    [
        ("{0} rounds ({1} hands)", "{0} 圈（{1} 局）"),
        ("{0} round ({1} hands)", "{0} 圈（{1} 局）"),
        ("All {0} rounds have been played.", "{0} 圈已經打完。"),
        ("All {0} round have been played.", "{0} 圈已經打完。"),
        ("Enter exactly {0} players.", "請輸入 {0} 位玩家。"),
        ("Names can be at most {0} characters.", "名字最多 {0} 個字。"),
        ("Enter a payment cap from {0} to {1} points.", "請輸入 {0} 至 {1} 分的賠付上限。"),
        ("Enter a time limit from {0} to {1} minutes.", "請輸入 {0} 至 {1} 分鐘的時限。"),
        ("Enter starting chips from {0} to {1}.", "請輸入 {0} 至 {1} 的起始籌碼。"),
        ("A winning hand has 14 tiles (plus one for each kong); this one has {0}.", "和牌有 14 隻牌（每個槓多一隻），現在有 {0} 隻。"),
        ("With {0} declared meld there should be {1} other tiles, not {2}.", "有 {0} 組上碰槓時，其餘應有 {1} 隻牌，而不是 {2} 隻。"),
        ("With {0} declared melds there should be {1} other tiles, not {2}.", "有 {0} 組上碰槓時，其餘應有 {1} 隻牌，而不是 {2} 隻。"),
        ("A chow cannot start at {0}.", "吃牌不能由 {0} 開始。"),
        ("There are only 4 of each tile; too many {0}.", "每種牌只有 4 隻；{0} 太多了。"),
        ("Total {0} is capped at the {1}-point limit.", "合共 {0} 分，以 {1} 分為上限。"),
        ("The tile recogniser couldn't load ({0}). You can still enter tiles by hand.", "認牌功能未能載入（{0}），你仍可手動輸入。"),
        ("Could not open the camera. {0}", "無法開啟相機。{0}"),
        ("Couldn't recognise the tiles: {0}", "未能認牌：{0}"),
        ("{0} isn't allowed to use this app. Ask the organiser to add it.", "{0} 未獲准使用這個應用程式，請聯絡主辦人加入。"),
        ("This session is kept by {0}; only they can change it.", "這場牌局由 {0} 記分，只有他們可以更改。"),
        ("This session is kept by {0}; only they can remove it.", "這場牌局由 {0} 記分，只有他們可以刪除。"),
        ("The score server answered {0}.", "記分伺服器回應 {0}。"),
        ("A session can have at most {0} hands.", "一場牌局最多 {0} 局。"),
    ];

    private static readonly (Regex Pattern, string Chinese)[] Compiled =
        [.. Templates.Select(t => (new Regex("^" + Placeholder().Replace(Regex.Escape(t.English).Replace(@"\{", "{"), "(.+?)") + "$"), t.Chinese))];

    private static readonly ConcurrentDictionary<string, string?> Cache = new();

    /// <summary>The Chinese for an English text, or null when there is none.</summary>
    public static string? Translate(string english) => Cache.GetOrAdd(english, Lookup);

    private static string? Lookup(string english)
    {
        if (string.IsNullOrEmpty(english)) return english;
        if (Exact.TryGetValue(english, out var exact)) return exact;

        // A pattern counted more than once: "Value Honor ×2".
        if (Repeated().Match(english) is { Success: true } repeated && Translate(repeated.Groups[1].Value) is { } name)
            return $"{name} ×{repeated.Groups[2].Value}";

        foreach (var (pattern, chinese) in Compiled)
        {
            if (pattern.Match(english) is not { Success: true } m) continue;
            // A value may itself be a known message, e.g. the reason the camera didn't open.
            var values = m.Groups.Cast<Group>().Skip(1).Select(g => (object)(Translate(g.Value) ?? g.Value)).ToArray();
            return string.Format(chinese, values);
        }
        return null;
    }

    /// <summary>All English texts with a translation, for tests.</summary>
    public static IReadOnlyCollection<string> Known => Exact.Keys;

    [GeneratedRegex(@"\{\d+\}")]
    private static partial Regex Placeholder();

    [GeneratedRegex(@"^(.+) ×(\d+)$")]
    private static partial Regex Repeated();
}
