using System.Collections.Concurrent;
using System.Text.RegularExpressions;

namespace MahjongSessionKeeper.App.Services;

/// <summary>A text in Traditional Chinese (Hong Kong mahjong terms) and in Japanese.</summary>
public readonly record struct Wording(string Chinese, string Japanese);

/// <summary>
/// The app's English text in the other languages. Chinese uses Hong Kong mahjong terms, Japanese the
/// usual riichi terms (ツモ, ロン, 親, 副露…). Zung Jung pattern names are the official v3.3 Chinese ones
/// (zj-mahjong.info) and stay Chinese in Japanese too: Zung Jung has no Japanese names. Messages with
/// values in them (from the rules, the server or the browser) are matched by templates, where {0},
/// {1}… stand for the values.
/// </summary>
public static partial class Translations
{
    private static readonly Dictionary<string, Wording> Exact = new()
    {
        // App and navigation
        ["Mahjong Session Keeper"] = new("麻雀記分", "麻雀スコア記録"),
        ["Choose the rules for a new session."] = new("為新牌局選擇規則。", "新しい対局のルールを選んでください。"),
        ["Who's playing? Seats are drawn at random."] = new("誰來打？座位會隨機抽出。", "誰が打ちますか？席はランダムに決まります。"),
        ["A session is in progress."] = new("有一場牌局正在進行。", "進行中の対局があります。"),
        ["Return to it"] = new("返回牌局", "対局に戻る"),
        ["Carry on a saved session"] = new("繼續已儲存的牌局", "保存した対局を続ける"),
        ["Ruleset"] = new("規則", "ルール"),
        ["Choose a ruleset…"] = new("選擇規則…", "ルールを選択…"),
        ["Zung Jung"] = new("中庸麻雀", "中庸麻雀"),
        ["Japanese (Riichi)"] = new("日本麻雀（立直）", "日本麻雀（リーチ）"),
        ["Next: players"] = new("下一步：玩家", "次へ：プレイヤー"),
        ["Players"] = new("玩家", "プレイヤー"),
        ["Start session"] = new("開始牌局", "対局を始める"),
        ["Back to settings"] = new("返回設定", "設定に戻る"),
        ["Not found"] = new("找不到頁面", "ページが見つかりません"),
        ["Back"] = new("返回", "戻る"),
        ["Scores"] = new("分數", "点数"),
        ["Choose who receives the points."] = new("請選擇收分的玩家。", "受け取るプレイヤーを選んでください。"),
        ["Explain the adjustment."] = new("請說明調整原因。", "調整の理由を入力してください。"),
        ["Close"] = new("關閉", "閉じる"),
        ["Cancel"] = new("取消", "キャンセル"),
        ["Undo"] = new("撤銷", "元に戻す"),
        ["Remove"] = new("移除", "削除"),
        ["Change"] = new("更改", "変更"),
        ["Try again"] = new("再試", "もう一度"),

        // Settings
        ["Payment on a discard win"] = new("食出銃時的賠付", "ロン和了の支払い"),
        ["On a self-drawn win, everyone pays the hand value under either option."] = new("自摸時，兩種方式都是三家各付牌值。", "ツモ和了では、どちらの方式でも全員が和了点を支払います。"),
        ["Everyone pays the same"] = new("三家同付", "全員が同額を支払う"),
        ["Everyone pays up to a cap; the discarder pays the rest"] = new("其餘兩家付至上限，出銃者付餘數", "全員が上限まで支払い、残りは放銃者が支払う"),
        ["Cap (points)"] = new("上限（分）", "上限（点）"),
        ["Chicken hand"] = new("雞和", "雞和（役なしの和了）"),
        ["Chicken hand value"] = new("雞和分值", "雞和の点数"),
        ["1 point"] = new("1 分", "1点"),
        ["0 points"] = new("0 分", "0点"),
        ["Not allowed"] = new("不准雞和", "雞和なし"),
        ["Session length"] = new("牌局長度", "対局の長さ"),
        ["Limited by rounds"] = new("按圈數", "場数で決める"),
        ["Rounds"] = new("圈數", "場数"),
        ["Limited by time"] = new("按時間", "時間で決める"),
        ["Minutes"] = new("分鐘", "分"),
        ["Chips"] = new("籌碼", "持ち点"),
        ["Starting chips per player"] = new("每位玩家的起始籌碼", "各プレイヤーの持ち点"),
        ["When a player goes below zero"] = new("有玩家輸至負數時", "誰かがマイナスになったら"),
        ["Keep playing"] = new("繼續打", "続行する"),
        ["End the session"] = new("結束牌局", "対局を終える"),

        // Account and saving
        ["Open the display"] = new("打開大螢幕", "大画面を開く"),
        ["Saving…"] = new("儲存中…", "保存中…"),
        ["Saved"] = new("已儲存", "保存済み"),
        ["live on the display"] = new("大螢幕即時顯示", "大画面に表示中"),
        ["Not saved:"] = new("未儲存：", "未保存："),
        ["Can't reach the score server. Check the connection."] = new("無法連接記分伺服器，請檢查網絡。", "スコアサーバーに接続できません。接続を確認してください。"),
        ["The score server took too long to answer."] = new("記分伺服器回應太慢。", "スコアサーバーの応答に時間がかかりすぎました。"),
        ["The session id doesn't match the address."] = new("牌局編號與網址不符。", "対局のIDがアドレスと一致しません。"),

        // Scoreboard
        ["No session in progress"] = new("沒有進行中的牌局", "進行中の対局はありません"),
        ["Start a new session"] = new("開始新牌局", "新しい対局を始める"),
        ["Session over."] = new("牌局結束。", "対局終了。"),
        ["Time is up: this is the last hand."] = new("時間已到：這是最後一局。", "時間切れ：この局が最後です。"),
        ["Dealer"] = new("莊家", "親"),
        ["Seats were drawn at random. Listed in turn order: the dealer (East) plays first."] = new("座位已隨機抽出，按次序排列：莊家（東）先打。", "席はランダムに決まりました。打つ順に並んでいます：親（東）から始めます。"),
        ["Declare winner"] = new("食糊", "和了"),
        ["Draw (no winner)"] = new("流局", "流局"),
        ["Draw"] = new("流局", "流局"),
        ["Undo last hand"] = new("撤銷上一局", "前の局を取り消す"),
        ["New session"] = new("新牌局", "新しい対局"),
        ["Hands"] = new("牌局紀錄", "局の記録"),
        ["End session now"] = new("現在結束牌局", "今すぐ対局を終える"),
        ["Tap again to end the session (it stays saved on this phone)"] = new("再按一次結束牌局（紀錄會留在這部手機）", "もう一度押すと対局を終えます（記録はこのスマホに残ります）"),

        // Why a session ended (from the rules)
        ["A player's score went below zero."] = new("有玩家的分數跌至負數。", "プレイヤーの点数がマイナスになりました。"),
        ["The session was ended early."] = new("牌局提早結束。", "対局は途中で終了しました。"),
        ["The time limit has passed."] = new("已過時限。", "制限時間が過ぎました。"),

        // Declaring a win
        ["No hand in progress"] = new("沒有進行中的牌局", "進行中の局はありません"),
        ["Back to the scores"] = new("返回分數", "点数に戻る"),
        ["This ruleset doesn't support scoring yet."] = new("這套規則暫時未支援計分。", "このルールはまだ点数計算に対応していません。"),
        ["Self-drawn"] = new("自摸", "ツモ"),
        ["On a discard"] = new("食出銃", "ロン"),
        ["Retake photo"] = new("重新拍攝", "撮り直す"),
        ["Lay the winning hand out in a row, including melds, and fill the frame with it."] = new("把食糊的牌連同上碰槓排成一行，填滿畫面。", "和了った手牌を副露も含めて一列に並べ、画面いっぱいに写してください。"),
        ["Capture hand"] = new("拍攝", "撮影"),
        ["Choose a photo"] = new("選擇相片", "写真を選ぶ"),
        ["Enter tiles by hand"] = new("手動輸入", "牌を手入力"),
        ["Try the camera again"] = new("再試相機", "カメラをもう一度試す"),
        ["Loading the tile recogniser… (about 25 MB the first time)"] = new("正在載入認牌功能…（首次約 25 MB）", "牌認識を読み込み中…（初回は約25 MB）"),
        ["Loading the tile recogniser…"] = new("正在載入認牌功能…", "牌認識を読み込み中…"),
        ["Recognising tiles…"] = new("認牌中…", "牌を認識中…"),
        ["The camera needs a secure (HTTPS) connection."] = new("相機需要安全（HTTPS）連線。", "カメラには安全な（HTTPS）接続が必要です。"),
        ["This browser does not support camera access."] = new("這個瀏覽器不支援相機。", "このブラウザはカメラに対応していません。"),
        ["Camera permission was denied. Allow camera access for this site in your browser settings, then try again."] = new("相機權限被拒絕。請在瀏覽器設定中允許這個網站使用相機，然後再試。", "カメラの使用が許可されていません。ブラウザの設定でこのサイトのカメラを許可してから、もう一度お試しください。"),
        ["No camera was found on this device."] = new("這部裝置找不到相機。", "この端末にカメラが見つかりません。"),
        ["This browser cannot open the camera here. Try another browser."] = new("這個瀏覽器無法在這裏開啟相機，請換另一個瀏覽器。", "このブラウザではここでカメラを開けません。別のブラウザをお試しください。"),
        ["The camera is being used by another app. Close it, then try again."] = new("相機正被其他應用程式使用，請先關閉再試。", "カメラが他のアプリで使用中です。そのアプリを閉じてから、もう一度お試しください。"),
        ["The camera isn't ready yet."] = new("相機尚未準備好。", "カメラの準備ができていません。"),
        ["No photo was chosen."] = new("未選擇相片。", "写真が選ばれていません。"),
        ["Unknown error."] = new("未知錯誤。", "不明なエラー。"),
        ["Captured hand"] = new("拍下的牌", "撮影した手牌"),
        ["Tiles in hand"] = new("手牌", "手牌"),
        ["Add a tile"] = new("加一隻牌", "牌を追加"),
        ["Change to"] = new("改為", "変更先"),
        ["Choose a tile"] = new("選擇一隻牌", "牌を選ぶ"),
        ["Winning tile"] = new("食糊的牌", "和了牌"),
        ["Select 3 tiles for a chow or pung, or 4 for a kong."] = new("選 3 隻牌組成吃或碰，或 4 隻組成槓。", "チー・ポンは3枚、カンは4枚を選んでください。"),
        ["Tap tiles to select them."] = new("按牌以選取。", "牌をタップして選択します。"),
        ["Mark the tile they won on with “Winning tile”."] = new("用「食糊的牌」標記食糊的那隻牌。", "和了った牌を「和了牌」で印をつけてください。"),
        ["Tiles outlined in red are unclear, so check them."] = new("紅框的牌未能認清，請檢查。", "赤枠の牌ははっきり認識できなかったので、確認してください。"),
        ["Declared melds"] = new("上碰槓", "副露"),
        ["found in photo"] = new("從相片找到", "写真から検出"),
        ["Melds are found from tiles turned sideways. If one is wrong, for example the winning tile laid sideways, tap Undo."] = new("橫放的牌會被當作上碰槓。如有錯誤（例如食糊的牌打橫放了），按撤銷。", "横向きの牌から副露を見つけます。間違っていたら（例えば和了牌を横に置いた場合）、「元に戻す」を押してください。"),
        ["Special wins"] = new("特別食糊", "特殊な和了"),
        ["Final Draw: won on the last tile of the wall"] = new("海底撈月：摸最後一隻牌自摸", "海底撈月：山の最後の牌でツモ"),
        ["Win on Kong: won on a kong replacement tile"] = new("嶺上開花：槓後補牌自摸", "嶺上開花：カンの補充牌でツモ"),
        ["Blessing of Heaven: dealer won on the initial deal"] = new("天和：莊家起手即食糊", "天和：親が配牌で和了"),
        ["Final Discard: won on the last discard"] = new("河底撈魚：食最後一隻打出的牌", "河底撈魚：最後の捨て牌でロン"),
        ["Blessing of Earth: won on the dealer's first discard"] = new("地和：食莊家打出的第一隻牌", "地和：親の第一打牌でロン"),
        ["Not a valid win"] = new("不能食糊", "和了になりません"),
        ["Record win"] = new("記錄食糊", "和了を記録"),
        ["Some tiles weren't recognised (shown as ?). Select each one and change or remove it."] = new("有些牌未能認出（顯示為 ?），請逐一選取並更改或移除。", "認識できなかった牌があります（?で表示）。一枚ずつ選んで変更するか削除してください。"),
        ["Add the tiles in the hand, or capture a photo."] = new("請加入手牌，或拍攝相片。", "手牌を追加するか、写真を撮ってください。"),
        ["Select the tile they won on and tap “Winning tile”."] = new("請選取食糊的牌，再按「食糊的牌」。", "和了った牌を選んで「和了牌」を押してください。"),
        ["Tap the tile they won on, above."] = new("請在上面按食糊的那隻牌。", "上で和了った牌をタップしてください。"),
        ["One tile short: add the tile they drew, above."] = new("差一隻牌：請在上面加入摸到的牌。", "1枚足りません：上でツモった牌を追加してください。"),
        ["Tile they won on"] = new("食糊的牌", "和了牌"),
        ["These tiles don't form a winning hand (4 sets and a pair, Seven Pairs or Thirteen Terminals). Check for missing or wrong tiles, and mark declared melds."] = new("這些牌不成和牌（四組一對、七對子或十三么九），請檢查有否漏牌或錯牌，並標記上碰槓。", "この牌では和了の形になりません（4面子1雀頭、七對子、十三么九）。足りない牌や間違った牌がないか確認し、副露に印をつけてください。"),
        ["Only a kong can be declared concealed."] = new("只有槓可以是暗槓。", "暗にできるのはカンだけです。"),
        ["Choose the winning tile from the tiles in hand."] = new("請從手牌中選出食糊的牌。", "手牌から和了牌を選んでください。"),
        ["Final Discard needs a win on a discard."] = new("河底撈魚必須是食出銃。", "河底撈魚はロン和了だけです。"),
        ["Robbing a Kong needs a win on a discard."] = new("搶槓必須是食出銃。", "搶槓はロン和了だけです。"),
        ["Final Draw needs a self-drawn win."] = new("海底撈月必須是自摸。", "海底撈月はツモ和了だけです。"),
        ["Win on Kong needs a self-drawn win."] = new("嶺上開花必須是自摸。", "嶺上開花はツモ和了だけです。"),
        ["Blessing of Heaven needs a self-drawn win."] = new("天和必須是自摸。", "天和はツモ和了だけです。"),
        ["Blessing of Earth needs a win on a discard."] = new("地和必須是食出銃。", "地和はロン和了だけです。"),
        ["Only the dealer can have Blessing of Heaven."] = new("只有莊家可以天和。", "天和は親だけです。"),
        ["The dealer can't have Blessing of Earth."] = new("莊家不能地和。", "親は地和になりません。"),
        ["No scoring patterns: Chicken Hand."] = new("沒有番種：雞和。", "役なし：雞和。"),
        ["No scoring patterns: a Chicken Hand, which these settings don't allow."] = new("沒有番種：雞和，但這次設定不准雞和。", "役なし：雞和ですが、この設定では認められていません。"),
        ["Enter a name for every player."] = new("請輸入每位玩家的名字。", "全員の名前を入力してください。"),
        ["Each player needs a different name."] = new("每位玩家的名字必須不同。", "名前は全員違うものにしてください。"),

        // Big-screen display and win screen
        ["Big-screen display"] = new("大螢幕", "大画面表示"),
        ["The score server isn't set up for this site yet."] = new("這個網站尚未設定記分伺服器。", "このサイトにはまだスコアサーバーが設定されていません。"),
        ["Win screen preview"] = new("食糊畫面預覽", "和了画面のプレビュー"),
        ["Replay"] = new("重播", "もう一度再生"),
        ["Follow the latest session"] = new("跟隨最新牌局", "最新の対局を表示"),
        ["Turn the seats to match the table"] = new("轉動座位以配合牌桌", "卓に合わせて席を回す"),
        ["Rotate seats"] = new("轉動座位", "席を回す"),
        ["Full screen"] = new("全螢幕", "全画面"),
        ["Connecting…"] = new("連接中…", "接続中…"),
        ["Connection lost, reconnecting…"] = new("連線中斷，重新連接中…", "接続が切れました。再接続中…"),

        // Guests watching a table with its share code
        ["That isn't a table code. It has 8 letters and numbers, like ABCD-2345."] = new("這不是牌桌代碼。代碼有 8 個英文字母和數字，例如 ABCD-2345。", "卓コードではありません。卓コードは ABCD-2345 のような8文字の英数字です。"),
        ["No table has that code. Check it with the scorekeeper."] = new("沒有牌桌使用這個代碼，請向記分員確認。", "そのコードの卓はありません。記録係に確認してください。"),
        ["This table can no longer be watched: its code was changed or the session was removed."] = new("這張牌桌已不能觀看：代碼已更換，或牌局已刪除。", "この卓はもう観戦できません：コードが変更されたか、対局が削除されました。"),
        ["Too many tries from this network. Wait a few minutes and try again."] = new("這個網絡嘗試次數過多，請等幾分鐘再試。", "このネットワークからの試行が多すぎます。数分待ってからもう一度お試しください。"),
        ["This table's data couldn't be read."] = new("無法讀取這張牌桌的資料。", "この卓のデータを読み込めませんでした。"),
        ["No table has that code, or it has been changed."] = new("沒有牌桌使用這個代碼，或代碼已更換。", "そのコードの卓はないか、コードが変更されました。"),
        ["Too many wrong codes. Wait a while and try again."] = new("輸入錯誤代碼次數過多，請稍後再試。", "間違ったコードが多すぎます。しばらく待ってからもう一度お試しください。"),
        ["Confirm you're a person to save a new game, then try again."] = new("請先確認你是真人，才可儲存新牌局，然後再試一次。", "新しい対局を保存するには、人であることを確認してから、もう一度お試しください。"),
        ["Couldn't confirm you're a person. Try again."] = new("無法確認你是真人，請再試一次。", "人であることを確認できませんでした。もう一度お試しください。"),
        ["The server is busy. Try again shortly."] = new("伺服器繁忙，請稍後再試。", "サーバーが混み合っています。少し後でもう一度お試しください。"),
        ["Not connected. Retrying every 30 seconds…"] = new("未連線，每 30 秒重試…", "未接続。30秒ごとに再試行中…"),
        ["Waiting for a session"] = new("等待牌局", "対局を待っています"),
        ["Time is up: last hand"] = new("時間已到：最後一局", "時間切れ：最後の局"),
        ["Last hand"] = new("上一局", "前の局"),
        ["Winning hand"] = new("食糊的牌", "和了形"),
        ["Payments"] = new("找數", "支払い"),
        ["Patterns"] = new("番種", "役"),

        // From the score server
        ["The game's id doesn't match the address."] = new("牌局編號與網址不符。", "対局のIDがアドレスと一致しません。"),
        ["This game was saved with another key; only that key can change it."] = new("這場牌局以另一個密鑰儲存，只有那個密鑰可以更改。", "この対局は別のパスキーで保存されています。変更できるのはそのパスキーだけです。"),
        ["Too many new games from here. Try again later."] = new("此處開設的新牌局太多，請稍後再試。", "ここからの新しい対局が多すぎます。後でもう一度お試しください。"),
        ["Saving too often. Try again shortly."] = new("儲存太頻密，請稍後再試。", "保存の頻度が高すぎます。少し後でもう一度お試しください。"),
        ["A keeper key is needed (the X-Keeper-Key header)."] = new("需要記分密鑰（X-Keeper-Key 標頭）。", "記録係のパスキーが必要です（X-Keeper-Key ヘッダー）。"),
        ["A hand has too many or too long pattern names."] = new("有一局的番種名稱太多或太長。", "役名が多すぎるか長すぎる局があります。"),
        ["The score server isn't set up for this site."] = new("記分伺服器未為本網站設定。", "スコアサーバーはこのサイト用に設定されていません。"),
        ["This game isn't on this phone or in the cloud any more."] = new("這場牌局已不在這部手機或雲端。", "この対局はもうこのスマホにもクラウドにもありません。"),
        ["That isn't a key: it has 24 letters and digits."] = new("這不是密鑰：密鑰有 24 個字母和數字。", "パスキーではありません。パスキーは英数字24文字です。"),
        ["No session in progress."] = new("沒有進行中的牌局。", "進行中の対局はありません。"),

        // Saved sessions that can't be read back (from the rules)
        ["The session has no id."] = new("牌局沒有編號。", "対局にIDがありません。"),
        ["The session has no hand list."] = new("牌局沒有牌局紀錄。", "対局に局の記録がありません。"),
        ["The screen turn must be 0 to 3."] = new("螢幕方向必須是 0 至 3。", "画面の向きは0〜3でなければなりません。"),
        ["The win screen time must be 5 to 120 seconds."] = new("食糊畫面顯示時間必須是 5 至 120 秒。", "和了画面の表示時間は5〜120秒でなければなりません。"),
        ["The session has no settings."] = new("牌局沒有設定。", "対局に設定がありません。"),
        ["The session's end time doesn't fit its time limit."] = new("牌局的結束時間與時限不符。", "対局の終了時刻が制限時間と合いません。"),
        ["The session is empty."] = new("牌局是空的。", "対局が空です。"),
        ["The session isn't valid JSON."] = new("牌局不是有效的 JSON。", "対局のデータが正しいJSONではありません。"),
        ["The session needs either a round limit or a time limit."] = new("牌局需要圈數或時限。", "対局には場数か制限時間のどちらかが必要です。"),
        ["A session setting is out of range."] = new("有一項牌局設定超出範圍。", "対局の設定に範囲外の値があります。"),

        // Rules that the app's own screens keep from happening
        ["These tiles don't make a winning hand."] = new("這些牌不成和牌。", "この牌では和了の形になりません。"),
        ["The winner cannot also be the discarder."] = new("食糊的人不能同時是出銃的人。", "和了した人が放銃者を兼ねることはできません。"),
        ["A self-drawn win has no discarder."] = new("自摸沒有出銃的人。", "ツモ和了に放銃者はいません。"),
        ["These rules need to know who discarded the winning tile."] = new("這套規則需要知道誰打出食糊的牌。", "このルールでは誰が和了牌を捨てたかが必要です。"),
        ["The session isn't limited by rounds."] = new("這場牌局不是以圈數為限。", "この対局は場数で区切られていません。"),
        ["The session isn't limited by time."] = new("這場牌局不是以時間為限。", "この対局は時間で区切られていません。"),
        ["The session can't end before now."] = new("牌局不能在現在之前結束。", "対局の終了を今より前にはできません。"),
        ["The session is over."] = new("牌局已經結束。", "対局は終了しています。"),
        ["Not a number suit."] = new("不是數字牌。", "数牌ではありません。"),
        ["Numbers at the end have no suit."] = new("最後的數字沒有花色。", "末尾の数字に種類がありません。"),

        // Japanese (riichi) rules
        ["The return score can't be below the starting points."] = new("返點不能低於起始點數。", "返し点は持ち点より低くできません。"),
        ["These tiles don't form a winning hand (4 sets and a pair, Seven Pairs or Thirteen Orphans). Check for missing or wrong tiles, and mark declared melds."] = new("這些牌不是和牌（四組一對、七對子或國士無雙）。請檢查有否漏掉或認錯的牌，並標記副露。", "和了形になっていません（4面子1雀頭・七対子・国士無双）。足りない牌や間違った牌を確認し、副露を指定してください。"),
        ["Riichi details are only for riichi rules."] = new("立直資料只適用於日本麻雀規則。", "リーチの情報はリーチ麻雀のルール専用です。"),
        ["The East round is over."] = new("東圈已經打完。", "東場が終わりました。"),
        ["The South round is over."] = new("南圈已經打完。", "南場が終わりました。"),
        ["The West round is over."] = new("西圈已經打完。", "西場が終わりました。"),
        ["The North round is over."] = new("北圈已經打完。", "北場が終わりました。"),
        ["The extra round has been played."] = new("延長的一圈已經打完。", "延長戦が終わりました。"),
        ["The dealer finished the last hand in first place."] = new("最後一局莊家以第一名完局。", "オーラスの親がトップで終了しました（アガリやめ）。"),
        ["Record a riichi win with its han and fu."] = new("日本麻雀的和牌請以番數及符數記錄。", "リーチ麻雀の和了は翻と符で記録してください。"),
        ["Han and fu are for riichi rules."] = new("番數及符數只適用於日本麻雀。", "翻と符はリーチ麻雀専用です。"),
        ["Tenpai is for riichi rules."] = new("聽牌只適用於日本麻雀。", "聴牌はリーチ麻雀専用です。"),
        ["Riichi is for riichi rules."] = new("立直只適用於日本麻雀。", "リーチはリーチ麻雀専用です。"),
        ["Riichi payments depend on the han and fu."] = new("日本麻雀的付款取決於番數及符數。", "リーチ麻雀の支払いは翻と符で決まります。"),
        ["A winning hand has at least 1 han."] = new("和牌最少要有 1 番。", "和了には最低1翻が必要です。"),
        ["Fu is 20, 25, or a multiple of 10 up to 130."] = new("符數是 20、25，或 130 以下 10 的倍數。", "符は20、25、または130までの10の倍数です。"),
        ["Riichi needs a closed hand."] = new("立直必須門前清（沒有副露）。", "リーチは門前（副露なし）でなければできません。"),
        ["There is no such seat."] = new("沒有這個座位。", "その席はありません。"),
        ["Someone else has already claimed that seat."] = new("這個座位已有其他人認領。", "その席はすでに他の人が選んでいます。"),
        ["Claim your seat first: only the player in a seat can declare for it."] = new("請先認領座位：只有坐在該座位的玩家才可為它宣告。", "先に席を選んでください。宣言できるのはその席の人だけです。"),
        ["The scorekeeper hasn't let players declare from their phones in this game."] = new("記分者未容許玩家在這場牌局用手機宣告。", "この対局では、プレイヤーのスマホからの宣言は許可されていません。"),
        ["The scorekeeper isn't asking who was ready."] = new("記分者並未詢問誰聽牌。", "記録係はテンパイを確認していません。"),
        ["The declared win is empty."] = new("宣告的食糊沒有內容。", "宣言された和了の内容がありません。"),
        ["That hand is already over."] = new("那一局已經結束。", "その局はすでに終わっています。"),
        ["Say who discarded the winning tile, or that it was self-drawn."] = new("請說明是誰出銃，或是自摸。", "放銃者かツモかを指定してください。"),
        ["Claim your seat first: only the player in a seat can declare riichi for it."] = new("請先認領座位：只有坐在該座位的玩家才可為它宣告立直。", "先に席を選んでください。リーチはその席の人だけが宣言できます。"),
        ["A guest key is needed (the X-Guest-Key header)."] = new("需要觀眾密鑰（X-Guest-Key 標頭）。", "ゲストキーが必要です（X-Guest-Key ヘッダー）。"),
        ["Nagashi mangan needs an exhaustive draw, under rules that have it."] = new("流局滿貫只適用於荒牌流局，且規則須包含此役。", "流し満貫は荒牌流局で、ルールにある場合のみです。"),
        ["These rules count nagashi mangan as a draw."] = new("此規則把流局滿貫當流局處理。", "このルールでは流し満貫は流局扱いです。"),
        ["Ippatsu needs riichi."] = new("一發必須先立直。", "一発にはリーチが必要です。"),
        ["Renhou needs a non-dealer's win on a discard before their first draw, with no calls."] = new("人和必須是閒家在第一次摸牌前、無人鳴牌時榮和。", "人和は子が最初のツモ前に、鳴きのない状態でロンした時だけです。"),
        ["Renhou is a mangan; it doesn't add to other yaku or dora."] = new("人和計滿貫，不與其他役或寶牌相加。", "人和は満貫で、他の役やドラとは複合しません。"),
        ["No other player can win on that discard."] = new("這張捨牌不能再有其他人和牌。", "その捨て牌で他の人は和了できません。"),
        ["The discard was someone else's."] = new("這張捨牌是別人打出的。", "その捨て牌は別の人のものです。"),
        ["That player has already won this hand."] = new("這位玩家已在本局和牌。", "その人はこの局ですでに和了しています。"),
        ["These rules have no abortive draws."] = new("此規則沒有途中流局。", "このルールには途中流局がありません。"),
        ["Rinshan needs a self-drawn win."] = new("嶺上開花必須自摸。", "嶺上開花はツモ和了のみです。"),
        ["Rinshan needs a kong in the hand."] = new("嶺上開花手中必須有槓。", "嶺上開花にはカンが必要です。"),
        ["Robbing a kong needs a win on a discard."] = new("搶槓必須榮和。", "槍槓はロン和了のみです。"),
        ["Tenhou and chiihou need a self-drawn win on the first draw, with no calls."] = new("天和及地和必須在第一巡、無人鳴牌時自摸。", "天和・地和は鳴きのない第一ツモでの和了のみです。"),
        ["Ura dora count only after riichi."] = new("裏寶牌只在立直後計算。", "裏ドラはリーチ時のみ数えます。"),
        ["The hand doesn't hold that many fives."] = new("手中沒有那麼多隻五。", "手牌にその枚数の5はありません。"),
        ["No yaku: the hand can't win (dora alone don't count)."] = new("無役：不能和牌（只有寶牌不算）。", "役なし：和了できません（ドラだけでは役になりません）。"),
        ["Dora indicator"] = new("寶牌指示牌", "ドラ表示牌"),
        ["Ura-dora indicator"] = new("裏寶牌指示牌", "裏ドラ表示牌"),

        // Riichi yaku: Chinese and Japanese names
        ["Riichi"] = new("立直", "立直"),
        ["Double Riichi"] = new("雙立直", "ダブル立直"),
        ["Ippatsu"] = new("一發", "一発"),
        ["Menzen Tsumo"] = new("門前清自摸和", "門前清自摸和"),
        ["Pinfu"] = new("平和", "平和"),
        ["Iipeikou"] = new("一盃口", "一盃口"),
        ["Tanyao"] = new("斷么九", "断么九"),
        ["Seat Wind"] = new("自風", "自風"),
        ["Round Wind"] = new("場風", "場風"),
        ["White Dragon"] = new("役牌 白", "役牌 白"),
        ["Green Dragon"] = new("役牌 發", "役牌 發"),
        ["Red Dragon"] = new("役牌 中", "役牌 中"),
        ["Haitei"] = new("海底摸月", "海底摸月"),
        ["Houtei"] = new("河底撈魚", "河底撈魚"),
        ["Rinshan Kaihou"] = new("嶺上開花", "嶺上開花"),
        ["Chankan"] = new("搶槓", "槍槓"),
        ["Chiitoitsu"] = new("七對子", "七対子"),
        ["Sanshoku Doujun"] = new("三色同順", "三色同順"),
        ["Ittsu"] = new("一氣通貫", "一気通貫"),
        ["Chanta"] = new("混全帶么九", "混全帯么九"),
        ["Toitoi"] = new("對對和", "対々和"),
        ["Sanankou"] = new("三暗刻", "三暗刻"),
        ["Sanshoku Doukou"] = new("三色同刻", "三色同刻"),
        ["Sankantsu"] = new("三槓子", "三槓子"),
        ["Honroutou"] = new("混老頭", "混老頭"),
        ["Shousangen"] = new("小三元", "小三元"),
        ["Honitsu"] = new("混一色", "混一色"),
        ["Junchan"] = new("純全帶么九", "純全帯么九"),
        ["Ryanpeikou"] = new("二盃口", "二盃口"),
        ["Chinitsu"] = new("清一色", "清一色"),
        ["Renhou"] = new("人和", "人和"),
        ["Nagashi Mangan"] = new("流局滿貫", "流し満貫"),
        ["Kokushi Musou"] = new("國士無雙", "国士無双"),
        ["Kokushi Musou 13-sided wait"] = new("國士無雙十三面", "国士無双十三面待ち"),
        ["Suuankou"] = new("四暗刻", "四暗刻"),
        ["Suuankou Tanki"] = new("四暗刻單騎", "四暗刻単騎"),
        ["Daisangen"] = new("大三元", "大三元"),
        ["Shousuushii"] = new("小四喜", "小四喜"),
        ["Daisuushii"] = new("大四喜", "大四喜"),
        ["Tsuuiisou"] = new("字一色", "字一色"),
        ["Ryuuiisou"] = new("綠一色", "緑一色"),
        ["Chinroutou"] = new("清老頭", "清老頭"),
        ["Suukantsu"] = new("四槓子", "四槓子"),
        ["Chuuren Poutou"] = new("九蓮寶燈", "九蓮宝燈"),
        ["Junsei Chuuren Poutou"] = new("純正九蓮寶燈", "純正九蓮宝燈"),
        ["Tenhou"] = new("天和", "天和"),
        ["Chiihou"] = new("地和", "地和"),
        ["Dora"] = new("寶牌", "ドラ"),
        ["Ura Dora"] = new("裏寶牌", "裏ドラ"),
        ["Red Five"] = new("赤寶牌", "赤ドラ"),
    };

    /// <summary>
    /// Zung Jung v3.3 patterns by their English names, with the official Chinese names. Japanese shows
    /// the Chinese names too.
    /// </summary>
    private static readonly Dictionary<string, string> PatternNames = new()
    {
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
    };

    /// <summary>Messages with values in them. Each {n} matches any text and is carried over, itself translated.</summary>
    private static readonly (string English, string Chinese, string Japanese)[] Templates =
    [
        ("The win screen shows for {0} to {1} seconds.", "食糊畫面顯示 {0} 至 {1} 秒。", "和了画面の表示時間は{0}〜{1}秒です。"),
        ("Enter starting points from {0} to {1}.", "請輸入 {0} 至 {1} 的起始點數。", "持ち点は{0}〜{1}で入力してください。"),
        ("Enter a return score from {0} to {1}.", "請輸入 {0} 至 {1} 的返點。", "返し点は{0}〜{1}で入力してください。"),
        ("Enter a target score from {0} to {1}.", "請輸入 {0} 至 {1} 的目標點數。", "目標点は{0}〜{1}で入力してください。"),
        ("{0} must be different seats.", "{0}必須是不同的座位。", "{0}は別々の席でなければなりません。"),
        ("{0}: the draw's payments don't fit who was ready.", "{0}：流局的付款與聽牌的玩家不符。", "{0}：流局の支払いが聴牌者と合いません。"),
        ("{0}: the han and fu aren't valid.", "{0}：番數及符數無效。", "{0}：翻と符が正しくありません。"),
        ("{0}: there are at most 5 dora indicators.", "{0}：寶牌指示牌最多 5 隻。", "{0}：ドラ表示牌は5枚までです。"),
        ("Give {0} seats.", "請提供 {0} 個座位。", "{0}席分を指定してください。"),
        ("A hand can be at most {0} yakuman.", "一手牌最多 {0} 倍役滿。", "役満は{0}倍までです。"),
        ("There are at most {0} dora indicators.", "寶牌指示牌最多 {0} 隻。", "ドラ表示牌は{0}枚までです。"),
        ("{0} han: counted as a yakuman (kazoe).", "{0} 番：當役滿計算（累計役滿）。", "{0}翻：数え役満です。"),
        ("{0} rounds ({1} hands)", "{0} 圈（{1} 局）", "{0}場（{1}局）"),
        ("{0} round ({1} hands)", "{0} 圈（{1} 局）", "{0}場（{1}局）"),
        ("All {0} rounds have been played.", "{0} 圈已經打完。", "全{0}場が終わりました。"),
        ("All {0} round have been played.", "{0} 圈已經打完。", "全{0}場が終わりました。"),
        ("Enter exactly {0} players.", "請輸入 {0} 位玩家。", "プレイヤーをちょうど{0}人入力してください。"),
        ("Names can be at most {0} characters.", "名字最多 {0} 個字。", "名前は{0}文字までです。"),
        ("Enter a payment cap from {0} to {1} points.", "請輸入 {0} 至 {1} 分的賠付上限。", "支払いの上限は{0}〜{1}点で入力してください。"),
        ("Enter a time limit from {0} to {1} minutes.", "請輸入 {0} 至 {1} 分鐘的時限。", "制限時間は{0}〜{1}分で入力してください。"),
        ("Enter {0} to {1} rounds.", "請輸入 {0} 至 {1} 圈。", "場数は{0}〜{1}で入力してください。"),
        ("Enter starting chips from {0} to {1}.", "請輸入 {0} 至 {1} 的起始籌碼。", "持ち点は{0}〜{1}で入力してください。"),
        ("A winning hand has 14 tiles (plus one for each kong); this one has {0}.", "和牌有 14 隻牌（每個槓多一隻），現在有 {0} 隻。", "和了形は14枚（カン1つにつき1枚追加）ですが、今は{0}枚です。"),
        ("With {0} declared meld there should be {1} other tiles, not {2}.", "有 {0} 組上碰槓時，其餘應有 {1} 隻牌，而不是 {2} 隻。", "副露が{0}つなら、残りは{2}枚ではなく{1}枚のはずです。"),
        ("With {0} declared melds there should be {1} other tiles, not {2}.", "有 {0} 組上碰槓時，其餘應有 {1} 隻牌，而不是 {2} 隻。", "副露が{0}つなら、残りは{2}枚ではなく{1}枚のはずです。"),
        ("A chow cannot start at {0}.", "吃牌不能由 {0} 開始。", "{0}から始まる順子はありません。"),
        ("There are only 4 of each tile; too many {0}.", "每種牌只有 4 隻；{0} 太多了。", "同じ牌は4枚までです。{0}が多すぎます。"),
        ("{0} is a limit pattern, so it is the only pattern counted.", "{0} 是爆棚番種，只計這一個番種。", "{0}は役満級の役なので、この役だけを数えます。"),
        ("{0} isn't a Zung Jung pattern.", "{0} 不是中庸麻雀的番種。", "{0}は中庸麻雀の役ではありません。"),
        ("{0} can't count {1} times.", "{0} 不能計 {1} 次。", "{0}は{1}回数えられません。"),
        ("{0} doesn't go with a self-drawn win.", "{0} 不能配自摸。", "{0}はツモ和了にはつきません。"),
        ("{0} doesn't go with a win on a discard.", "{0} 不能配食出銃。", "{0}はロン和了にはつきません。"),
        ("{0} and {1} can't both count.", "{0} 與 {1} 不能同時計算。", "{0}と{1}は同時に数えられません。"),
        ("A session can last at most {0} minutes.", "牌局最長 {0} 分鐘。", "対局は最長{0}分です。"),
        ("Unsupported session version {0}.", "不支援的牌局版本 {0}。", "対局のバージョン{0}には対応していません。"),
        ("Saving {0} settings isn't supported yet.", "暫時未能儲存 {0} 的設定。", "{0}の設定はまだ保存できません。"),
        ("Ruleset {0} isn't supported.", "不支援規則 {0}。", "ルール{0}には対応していません。"),
        ("Ruleset {0} is not available.", "沒有規則 {0}。", "ルール{0}は使えません。"),
        ("Unknown hand type {0}.", "未知的牌局類型 {0}。", "不明な局の種類：{0}。"),
        ("Unknown {0} {1}.", "未知的 {0}：{1}。", "不明な{0}：{1}。"),
        ("'{0}' is not a tile.", "「{0}」不是牌。", "「{0}」は牌ではありません。"),
        ("Suit '{0}' has no numbers before it.", "花色「{0}」前面沒有數字。", "種類「{0}」の前に数字がありません。"),
        ("Unexpected '{0}'.", "未預期的「{0}」。", "予期しない「{0}」。"),
        ("Hand {0} is empty.", "第 {0} 局是空的。", "第{0}局が空です。"),
        ("Hand {0}: the nagashi mangan payments don't fit.", "第 {0} 局：流局滿貫的付款不符。", "第{0}局：流し満貫の支払いが合いません。"),
        ("Hand {0}: the second winner doesn't fit the hand before.", "第 {0} 局：第二位和牌者與上一局不符。", "第{0}局：2人目の和了が前の局と合いません。"),
        ("Adjustment {0} is empty.", "第 {0} 項調整是空的。", "調整{0}が空です。"),
        ("A session can have at most {0} adjustments.", "一場牌局最多只可有 {0} 項調整。", "1つの対局の調整は最大{0}件です。"),
        ("{0}: the player isn't a seat.", "{0}：該玩家不是座位。", "{0}：プレイヤーが席ではありません。"),
        ("{0}: the hand count is negative.", "{0}：局數是負數。", "{0}：局数がマイナスです。"),
        ("{0}: the points must be four numbers.", "{0}：分數必須是四個數字。", "{0}：点数は4つの数でなければなりません。"),
        ("The explanation can be at most {0} characters.", "說明最多 {0} 個字。", "説明は最大{0}文字です。"),
        ("{0}: the winner isn't a seat.", "{0}：食糊的人不是座位。", "{0}：和了者が席ではありません。"),
        ("{0}: the discarder doesn't fit the win.", "{0}：出銃的人與食糊不符。", "{0}：放銃者が和了と合いません。"),
        ("{0}: the hand value is negative.", "{0}：番數是負數。", "{0}：点数がマイナスです。"),
        ("{0}: the hand value is too large.", "{0}：番數太大。", "{0}：点数が大きすぎます。"),
        ("{0}: the payments must be four numbers that add up to zero.", "{0}：找數必須是四個加起來等於零的數字。", "{0}：支払いは合計0になる4つの数でなければなりません。"),
        ("{0}: \"{1}\" isn't a tile.", "{0}：「{1}」不是牌。", "{0}：「{1}」は牌ではありません。"),
        ("{0}: the hand is incomplete.", "{0}：手牌不完整。", "{0}：手牌が不完全です。"),
        ("{0}: the winning hand has the wrong number of tiles.", "{0}：和牌的牌數不對。", "{0}：和了形の枚数が違います。"),
        ("{0}: the scoring patterns aren't valid.", "{0}：番種無效。", "{0}：役が正しくありません。"),
        ("{0}: the winning tile isn't in the hand.", "{0}：食糊的牌不在手牌中。", "{0}：和了牌が手牌にありません。"),
        ("{0}: the red fives don't match the hand.", "{0}：赤五與手牌不符。", "{0}：赤ドラが手牌と合いません。"),
        ("{0}: a meld isn't valid.", "{0}：有一組上碰槓無效。", "{0}：正しくない副露があります。"),
        ("{0}: a chow can't start at {1}.", "{0}：吃牌不能由 {1} 開始。", "{0}：{1}から始まる順子はありません。"),
        ("{0}: only a kong can be concealed.", "{0}：只有槓可以是暗的。", "{0}：暗にできるのはカンだけです。"),
        ("Total {0} is capped at the {1}-point limit.", "合共 {0} 分，以 {1} 分為上限。", "合計{0}点は上限の{1}点で打ち止めです。"),
        ("The tile recogniser couldn't load ({0}). You can still enter tiles by hand.", "認牌功能未能載入（{0}），你仍可手動輸入。", "牌認識を読み込めませんでした（{0}）。牌は手入力できます。"),
        ("Could not open the camera. {0}", "無法開啟相機。{0}", "カメラを開けませんでした。{0}"),
        ("Couldn't recognise the tiles: {0}", "未能認牌：{0}", "牌を認識できませんでした：{0}"),
        ("{0} isn't allowed to use this app. Ask the organiser to add it.", "{0} 未獲准使用這個應用程式，請聯絡主辦人加入。", "{0}はこのアプリを使えません。主催者に追加を頼んでください。"),
        ("This session is kept by {0}; only they can change it.", "這場牌局由 {0} 記分，只有他們可以更改。", "この対局の記録係は{0}です。変更できるのはその人だけです。"),
        ("This session is kept by {0}; only they can remove it.", "這場牌局由 {0} 記分，只有他們可以刪除。", "この対局の記録係は{0}です。削除できるのはその人だけです。"),
        ("The score server answered {0}.", "記分伺服器回應 {0}。", "スコアサーバーの応答：{0}。"),
        ("A session can have at most {0} hands.", "一場牌局最多 {0} 局。", "1つの対局は{0}局までです。"),
    ];

    private static readonly (Regex Pattern, string Chinese, string Japanese)[] Compiled =
        [.. Templates.Select(t => (new Regex("^" + Placeholder().Replace(Regex.Escape(t.English).Replace(@"\{", "{"), "(.+?)") + "$"), t.Chinese, t.Japanese))];

    private static readonly ConcurrentDictionary<(string, bool), string?> Cache = new();

    /// <summary>The Chinese for an English text, or null when there is none.</summary>
    public static string? Chinese(string english) => Cache.GetOrAdd((english, false), Lookup);

    /// <summary>The Japanese for an English text, or null when there is none. A pattern name comes back in Chinese.</summary>
    public static string? Japanese(string english) => Cache.GetOrAdd((english, true), Lookup);

    private static string? Lookup((string English, bool Japanese) key)
    {
        var (english, japanese) = key;
        if (string.IsNullOrEmpty(english)) return english;
        if (Exact.TryGetValue(english, out var exact)) return japanese ? exact.Japanese : exact.Chinese;
        if (PatternNames.TryGetValue(english, out var pattern)) return pattern;

        // A pattern counted more than once: "Value Honor ×2".
        if (Repeated().Match(english) is { Success: true } repeated && Cache.GetOrAdd((repeated.Groups[1].Value, japanese), Lookup) is { } name)
            return $"{name} ×{repeated.Groups[2].Value}";

        // The label of a hand in messages about a saved session: "Hand 3: the hand is incomplete."
        if (HandLabel().Match(english) is { Success: true } label)
            return japanese ? $"第{label.Groups[1].Value}局" : $"第 {label.Groups[1].Value} 局";

        foreach (var (regex, chinese, japaneseText) in Compiled)
        {
            if (regex.Match(english) is not { Success: true } m) continue;
            // A value may itself be a known message, e.g. the reason the camera didn't open.
            var values = m.Groups.Cast<Group>().Skip(1)
                .Select(g => (object)(Cache.GetOrAdd((g.Value, japanese), Lookup) ?? g.Value)).ToArray();
            return string.Format(japanese ? japaneseText : chinese, values);
        }
        return null;
    }

    [GeneratedRegex(@"\{\d+\}")]
    private static partial Regex Placeholder();

    [GeneratedRegex(@"^(.+) ×(\d+)$")]
    private static partial Regex Repeated();

    [GeneratedRegex(@"^Hand (\d+)$")]
    private static partial Regex HandLabel();
}
