// Reads the sample photos as riichi hands: the detections (from detect.mjs) go through the app's HandAssembler,
// then the riichi scorer judges the hand; the same is done with what each photo really shows (truth.json).
// A photo passes when both give the same verdict: a winning hand with a yaku, or rejected (and why).
// Usage: dotnet run --project tools/model-eval/RiichiCheck -- <detections dir> <truth.json> [verdicts.json]
using System.Text.Json;
using MahjongSessionKeeper.Domain.Recognition;
using MahjongSessionKeeper.Domain.Rules.Japanese;
using MahjongSessionKeeper.Domain.Rules.Japanese.Scoring;
using MahjongSessionKeeper.Domain.Rules.ZungJung.Scoring;
using MahjongSessionKeeper.Domain.Sessions;
using MahjongSessionKeeper.Domain.Tiles;

var dir = args[0];
var truth = JsonDocument.Parse(File.ReadAllText(args[1])).RootElement;
var rules = JapaneseSettings.Default;
var output = new List<object>();
int photos = 0, agree = 0, readRight = 0;
var tally = new Dictionary<string, int>();

foreach (var photo in truth.EnumerateObject().Where(p => !p.Name.StartsWith('_') && !p.Value.TryGetProperty("skip", out _)))
{
    var file = Path.Combine(dir, photo.Name + ".json");
    if (!File.Exists(file)) continue;
    var read = JsonDocument.Parse(File.ReadAllText(file)).RootElement;
    var detections = read.GetProperty("detections").EnumerateArray()
        .Select(d => new Detection(d.GetProperty("label").GetString()!, d.GetProperty("confidence").GetDouble(),
            d.GetProperty("x").GetDouble(), d.GetProperty("y").GetDouble(), d.GetProperty("width").GetDouble(), d.GetProperty("height").GetDouble()))
        .ToArray();
    // Flower tiles in the hold-out photos are left out (Alex's rule): drop what lies in their boxes.
    if (photo.Value.TryGetProperty("flowers", out var flowers) && read.TryGetProperty("width", out var pw))
    {
        var (w, ht) = (pw.GetDouble(), read.GetProperty("height").GetDouble());
        var boxes = flowers.EnumerateArray().Select(b => b.EnumerateArray().Select(x => x.GetDouble()).ToArray()).ToList();
        detections = [.. detections.Where(d => !boxes.Any(b =>
            (d.X + d.Width / 2) / w is var cx && (d.Y + d.Height / 2) / ht is var cy && cx >= b[0] && cx <= b[2] && cy >= b[1] && cy <= b[3]))];
    }
    var tiles = HandAssembler.Arrange(detections, out _, read.TryGetProperty("height", out var h) ? h.GetDouble() : 0);
    var found = HandAssembler.FindMelds(detections, tiles);
    var inMelds = found.SelectMany(m => m.Tiles).ToHashSet();
    var guess = HandAssembler.GuessConcealed(tiles, found);
    var readTiles = tiles.Select((t, i) => (t, i)).Where(p => !inMelds.Contains(p.i))
        .Select(p => guess is { } g && g.Index == p.i ? g.Tile : p.t.Tile).ToList();
    var readMelds = found.Select(m => m.Meld).ToList();

    var wantTiles = Tile.ParseMany(photo.Value.GetProperty("hand").GetString()!).Select(t => (Tile?)t).ToList();
    var wantMelds = photo.Value.GetProperty("melds").EnumerateArray().Select(m => ParseMeld(m.GetString()!)).ToList();

    var truthVerdict = Judge(wantTiles, wantMelds, rules);
    var readVerdict = Judge(readTiles, readMelds, rules);
    var same = truthVerdict.Kind == readVerdict.Kind && truthVerdict.Points == readVerdict.Points && (truthVerdict.Kind != "ready" || truthVerdict.Text == readVerdict.Text);
    var handRight = readTiles.Select(t => t?.ToString() ?? "?").Order().SequenceEqual(wantTiles.Select(t => t!.ToString()).Order())
        && readMelds.Select(Describe).Order().SequenceEqual(wantMelds.Select(Describe).Order());
    photos++; agree += same ? 1 : 0; readRight += handRight ? 1 : 0;
    tally[truthVerdict.Kind] = tally.GetValueOrDefault(truthVerdict.Kind) + 1;
    Console.WriteLine($"{photo.Name}: {(same ? "same verdict" : "DIFFERENT")}  shows: {truthVerdict.Text}" + (same ? "" : $"\n    read as: {readVerdict.Text}" +
        $"\n    read  [{string.Concat(readTiles.Select(t => t?.ToString() ?? "?"))}] {string.Join(", ", readMelds.Select(Describe))}" +
        $"\n    shows [{photo.Value.GetProperty("hand").GetString()}] {string.Join(", ", wantMelds.Select(Describe))}"));
    output.Add(new { photo = photo.Name, hand = photo.Value.GetProperty("hand").GetString(), melds = wantMelds.Select(Describe), truth = truthVerdict, read = readVerdict });
}
Console.WriteLine($"\nPhotos: {photos}. Same verdict from the photo as from the real hand: {agree}/{photos}. Hand read exactly right: {readRight}/{photos}.");
Console.WriteLine("Real hands: " + string.Join(", ", tally.OrderBy(k => k.Key).Select(k => $"{k.Key} {k.Value}")));
if (args.Length > 2) File.WriteAllText(args[2], JsonSerializer.Serialize(output, new JsonSerializerOptions { WriteIndented = true }));

// A hand's verdict as a riichi win: on a discard (seat South, round East, no riichi, no dora) with the winning tile that
// scores most; if no tile gives a yaku on a discard, by tsumo; otherwise why it isn't a win.
static Verdict Judge(IReadOnlyList<Tile?> concealed, IReadOnlyList<Meld> melds, JapaneseSettings rules)
{
    if (concealed.Any(t => t is null)) return new("unread", 0, "a tile couldn't be read");
    var tiles = concealed.Select(t => t!.Value).ToList();
    Verdict? Best(bool tsumo)
    {
        Verdict? best = null;
        foreach (var win in tiles.Distinct())
        {
            var hand = new RiichiHand(tiles, melds, win, tsumo, Wind.South, Wind.East, RiichiCall.None, RiichiBonus.None, [], [], 0);
            if (hand.Validate().Count > 0 || !RiichiScorer.IsComplete(hand)) continue;
            var s = RiichiScorer.Score(hand, rules);
            var v = s.IsValid
                ? new Verdict(tsumo ? "win by tsumo only" : "win", s.BasePoints, $"{(tsumo ? "tsumo only: " : "")}{s.Value.Han} han {s.Value.Fu} fu, {string.Join(", ", s.Names)}")
                : new Verdict("no yaku", 0, "complete, but no yaku");
            if (best is null || v.Rank > best.Rank || (v.Rank == best.Rank && v.Points > best.Points)) best = v;
        }
        return best;
    }
    var count = tiles.Count + melds.Count * 3;
    if (count == 13)
    {
        // A ready hand (the photo before the winning tile): the app asks which tile won. Judge each tile it offers.
        var waits = RiichiScorer.WinningTiles(tiles, melds);
        if (waits.Count == 0) return new("not ready", 0, "13 tiles, not one tile from a win");
        var each = waits.Select(w => (w, v: Judge([.. concealed, w], melds, rules))).ToList();
        return new("ready", each.Sum(e => e.v.Points), "ready, waits " + string.Join("; ", each.Select(e => $"{e.w}: {e.v.Text}")));
    }
    if (count != 14) return new("wrong count", 0, $"{count} tiles counting melds as 3, not 14");
    var ron = Best(false);
    if (ron is { Kind: "win" }) return ron;
    var tsumo = Best(true);
    if (tsumo is { Kind: "win by tsumo only" }) return tsumo;
    return ron ?? new("not complete", 0, "not a complete hand");
}

static Meld ParseMeld(string s)
{
    var p = s.Split(' ');
    var t = Tile.Parse(p[1]);
    return p[0] switch { "chow" => Meld.Chow(t), "pung" => Meld.Pung(t), _ => Meld.Kong(t, p.Length > 2) };
}

static string Describe(Meld m) => $"{m.Kind.ToString().ToLowerInvariant()} {m.First}{(m.Concealed ? " concealed" : "")}";

record Verdict(string Kind, int Points, string Text)
{
    public int Rank => Kind switch { "win" => 3, "win by tsumo only" => 2, "no yaku" => 1, _ => 0 };
}
