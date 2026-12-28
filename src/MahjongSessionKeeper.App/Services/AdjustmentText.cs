using MahjongSessionKeeper.Domain.Sessions;
using MahjongSessionKeeper.Domain.Tournaments;

namespace MahjongSessionKeeper.App.Services;

/// <summary>Wording for penalties and point corrections.</summary>
public static class AdjustmentText
{
    /// <summary>The reasons in the order the dropdown lists them.</summary>
    public static IReadOnlyList<AdjustmentReason> Reasons { get; } = Enum.GetValues<AdjustmentReason>();

    /// <summary>Why the last hand can't be undone yet.</summary>
    public static string TakeBackFirst(Lang L) => L.T("Points were corrected after the last hand. Take the correction back here first, then undo the hand.",
        "上一局之後曾更正分數。請先在此撤銷更正，再撤銷該局。", "前の局の後に点数が訂正されています。先にここで訂正を取り消してから、局を取り消してください。");

    /// <summary>Before a correction, while the last discard may have had another winner.</summary>
    public static string WinnersFirst(Lang L) => L.T("Did someone else win on the same discard? Record every winner first. None can be added after a correction.",
        "同一張捨牌還有其他人和牌？請先記錄所有和牌者，更正分數後便不能再加入。", "同じ捨て牌で他にも和了した人がいれば、先に全員の和了を記録してください。訂正した後は追加できません。");

    /// <summary>The ways to settle one; only riichi has a pool of sticks.</summary>
    public static IReadOnlyList<AdjustmentPayment> Payments(bool riichi) =>
        [.. Enum.GetValues<AdjustmentPayment>().Where(p => riichi || p != AdjustmentPayment.IntoPool)];

    public static string Reason(Lang L, AdjustmentReason reason) => reason switch
    {
        AdjustmentReason.FalseWin => L.T("Chombo: false win (wrong ron or tsumo)", "錯和：詐糊（錯誤食糊或自摸）", "チョンボ：誤ロン・誤ツモ"),
        AdjustmentReason.NotenRiichi => L.T("Chombo: riichi without a ready hand at a draw", "錯和：流局時立直但未聽牌", "チョンボ：流局時のノーテンリーチ"),
        AdjustmentReason.IllegalKanAfterRiichi => L.T("Chombo: kan after riichi that changes the wait", "錯和：立直後槓牌改變聽牌", "チョンボ：リーチ後の待ちが変わる暗槓"),
        AdjustmentReason.BrokenWallOrHand => L.T("Chombo: wall or hand knocked over", "錯和：弄倒牌牆或手牌", "チョンボ：山や手牌を崩した"),
        AdjustmentReason.WrongCall => L.T("Wrong call (pon, chi, kan or ron taken back)", "錯誤叫牌（碰、上、槓或食糊後收回）", "誤副露・誤発声（ポン・チー・カン・ロン）"),
        AdjustmentReason.Conduct => L.T("Slow play or conduct", "拖延或行為不當", "遅延行為・マナー違反"),
        AdjustmentReason.ScoreCorrection => L.T("Score correction", "更正分數", "点数の訂正"),
        AdjustmentReason.Other => L.T("Other (explain)", "其他（請說明）", "その他（説明を入力）"),
        _ => reason.ToString(),
    };

    /// <summary>Shorter, for lists: the reason without its explanation in brackets.</summary>
    public static string ShortReason(Lang L, AdjustmentReason reason) => reason switch
    {
        AdjustmentReason.WrongCall => L.T("Wrong call", "錯誤叫牌", "誤副露・誤発声"),
        AdjustmentReason.FalseWin => L.T("Chombo: false win", "錯和：詐糊", "チョンボ：誤ロン・誤ツモ"),
        AdjustmentReason.Other => L.T("Other", "其他", "その他"),
        _ => Reason(L, reason),
    };

    public static string Payment(Lang L, AdjustmentPayment payment) => payment switch
    {
        AdjustmentPayment.PaysEachPlayer => L.T("Pays each other player", "賠給每位其他玩家", "他の3人にそれぞれ支払う"),
        AdjustmentPayment.PaysEachDealerDouble => L.T("Pays each other player, double to or from the dealer", "賠給每位其他玩家，莊家加倍", "他の3人に支払う（親は倍）"),
        AdjustmentPayment.PaysOnePlayer => L.T("Gives points to one player", "賠給一位玩家", "1人に支払う"),
        AdjustmentPayment.LosesPoints => L.T("Subtracts points now", "即時扣分", "今すぐ減点"),
        AdjustmentPayment.GainsPoints => L.T("Adds points now", "即時加分", "今すぐ加点"),
        AdjustmentPayment.DeductAtEnd => L.T("Penalty off the result (table score and place stay)", "從結果扣除（牌桌分數及名次不變）", "結果から減点（卓の点数と順位はそのまま）"),
        AdjustmentPayment.IntoPool => L.T("Riichi sticks into the pool, for the next winner", "放立直棒到供託，由下一位和牌者取得", "供託に出す（次の和了者が獲得）"),
        _ => payment.ToString(),
    };

    /// <summary>A usual way to settle each reason, to pick when the reason is chosen.</summary>
    public static AdjustmentPayment UsualPayment(AdjustmentReason reason, bool riichi) => reason switch
    {
        AdjustmentReason.FalseWin or AdjustmentReason.NotenRiichi or AdjustmentReason.IllegalKanAfterRiichi
            or AdjustmentReason.BrokenWallOrHand => AdjustmentPayment.PaysEachDealerDouble,
        AdjustmentReason.ScoreCorrection => AdjustmentPayment.PaysOnePlayer,
        AdjustmentReason.Conduct => AdjustmentPayment.DeductAtEnd,
        AdjustmentReason.WrongCall when riichi => AdjustmentPayment.IntoPool,
        _ => AdjustmentPayment.LosesPoints,
    };

    /// <summary>A line on how riichi rules usually settle the reason, or null.</summary>
    public static string? Guide(Lang L, AdjustmentReason reason) => reason switch
    {
        AdjustmentReason.FalseWin or AdjustmentReason.NotenRiichi or AdjustmentReason.IllegalKanAfterRiichi or AdjustmentReason.BrokenWallOrHand =>
            L.T("Riichi rules: a mangan to the others (4,000 to the dealer and 2,000 to each other player; a dealer pays 4,000 each), or 20,000 off the result at EMA tournaments. WRC tournaments set their own.",
                "日麻規則：向其他玩家賠滿貫（莊家 4,000，其餘各 2,000；莊家犯規則每人 4,000），EMA 比賽則從結果扣 20,000 分，WRC 比賽由主辦訂定。",
                "リーチ麻雀：他家に満貫払い（親に4,000、子に2,000ずつ。親のチョンボは4,000オール）。EMAの大会では結果から20,000点減点。WRCの大会では主催者が定めます。"),
        AdjustmentReason.WrongCall =>
            L.T("Riichi rules: often a 1,000 stick into the pool, or the caller's hand is dead if tiles were shown. Rules differ, so check yours.",
                "日麻規則：通常放一支 1,000 分棒到供託；如已亮牌，該手牌作廢。各地規則不同，請先確認。",
                "リーチ麻雀：多くは1,000点供託。牌を晒した場合はアガリ放棄。ルールによって違うので確認してください。"),
        _ => null,
    };

    /// <summary>"Ben pays 30 to each player" style summary of an applied adjustment.</summary>
    public static string Describe(Lang L, GameSession s, PointAdjustment a)
    {
        var who = a.Former?.Name ?? s.Players[a.Seat];
        var own = a.Deltas[a.Seat];
        var amount = Math.Abs(own).ToString("N0");
        var receivers = Enumerable.Range(0, s.PlayerCount).Where(seat => seat != a.Seat && a.Deltas[seat] > 0).ToList();
        string what;
        if (a.DeadHand)
        {
            var hand = a.AfterHand < s.Hands.Count || !s.IsOver ? L.Round(s, Math.Min(a.AfterHand, s.Hands.Count)) : null;
            what = L.T($"{who}: dead hand", $"{who}：放棄和牌", $"{who}：アガリ放棄") + (hand is null ? "" : $" · {hand}");
            return a.Note is null ? what : what + " (" + a.Note + ")";
        }
        if (a.Warning)
            what = L.T($"{who}: warning", $"{who}：警告", $"{who}：警告");
        else if (a.AtEnd)
            what = L.T($"{who}: −{amount} off the result", $"{who}：從結果扣 {amount} 分", $"{who}：結果から −{amount}点");
        else if (a.ToPool)
            what = L.T($"{who}: {amount} into the pool", $"{who}：放 {amount} 分到供託", $"{who}：{amount}点を供託");
        else if (receivers.Count == s.PlayerCount - 1)
        {
            var paid = receivers.Select(r => a.Deltas[r]).Distinct().ToList();
            if (paid.Count == 1)
            {
                var each = paid[0].ToString("N0");
                what = L.T($"{who} pays {each} to each player", $"{who} 賠每人 {each} 分", $"{who} が各自に{each}点支払い");
            }
            else
            {
                var dealer = paid.Max().ToString("N0");
                var other = paid.Min().ToString("N0");
                what = L.T($"{who} pays {dealer} to the dealer and {other} to the others", $"{who} 賠莊家 {dealer} 分、其餘每人 {other} 分",
                    $"{who} が親に{dealer}点、子に{other}点ずつ支払い");
            }
        }
        else if (receivers.Count == 1)
            what = L.T($"{who} gives {amount} to {s.Players[receivers[0]]}", $"{who} 賠 {amount} 分給 {s.Players[receivers[0]]}", $"{who} → {s.Players[receivers[0]]} {amount}点");
        else if (own < 0)
            what = L.T($"{who} −{amount}", $"{who} 扣 {amount} 分", $"{who} −{amount}点");
        else
            what = L.T($"{who} +{amount}", $"{who} 加 {amount} 分", $"{who} +{amount}点");

        return what + " (" + Why(L, a.Reason, a.Note) + ")";
    }

    /// <summary>Why a penalty in the organizer's record was given, or null when nothing was said.</summary>
    public static string? Why(Lang L, PenaltyEntry e) =>
        e.Kind == PenaltyKind.DeadHand ? e.Note : e.Reason is { } reason ? Why(L, reason, e.Note) : null;

    /// <summary>The reason with the explanation given, or only that when it says it all.</summary>
    public static string Why(Lang L, AdjustmentReason reason, string? note) =>
        reason == AdjustmentReason.Other && note is not null ? note : ShortReason(L, reason) + (note is null ? "" : $" · {note}");
}
