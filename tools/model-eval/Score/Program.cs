// Scores the app's reading of the sample photos against truth.json: the detections (from detect.mjs) go
// through the app's own HandAssembler, as in the app, and each photo's hand is compared with what it shows.
// Usage: dotnet run --project tools/model-eval/Score -- <detections dir> [truth.json]
using System.Text.Json;
using MahjongSessionKeeper.Domain.Recognition;
using MahjongSessionKeeper.Domain.Rules.ZungJung.Scoring;
using MahjongSessionKeeper.Domain.Tiles;

var dir = args.Length > 0 ? args[0] : throw new ArgumentException("Pass the folder of detection files.");
var truthPath = args.Length > 1 ? args[1] : Path.Combine(AppContext.BaseDirectory, "../../../../truth.json");
var truth = JsonDocument.Parse(File.ReadAllText(truthPath)).RootElement;

int photos = 0, handsRight = 0, tilesRight = 0, tilesAll = 0, review = 0;
foreach (var photo in truth.EnumerateObject().Where(p => !p.Name.StartsWith('_') && !p.Value.TryGetProperty("skip", out _)))
{
    var file = Path.Combine(dir, photo.Name + ".json");
    if (!File.Exists(file)) { Console.WriteLine($"{photo.Name}: no detections"); continue; }
    var read = JsonDocument.Parse(File.ReadAllText(file)).RootElement;
    var detections = read.GetProperty("detections").EnumerateArray()
        .Select(d => new Detection(d.GetProperty("label").GetString()!, d.GetProperty("confidence").GetDouble(),
            d.GetProperty("x").GetDouble(), d.GetProperty("y").GetDouble(), d.GetProperty("width").GetDouble(), d.GetProperty("height").GetDouble()))
        .ToArray();
    var tiles = HandAssembler.Arrange(detections, out _, read.TryGetProperty("height", out var h) ? h.GetDouble() : 0);
    var melds = HandAssembler.FindMelds(detections, tiles);
    var inMelds = melds.SelectMany(m => m.Tiles).ToHashSet();

    // As the app does: a hand one tile off a winning hand takes that tile's guess.
    var guess = HandAssembler.GuessConcealed(tiles, melds);
    var readHand = tiles.Select((t, i) => (t, i)).Where(p => !inMelds.Contains(p.i))
        .Select(p => guess is { } g && g.Index == p.i ? g.Tile.ToString() : p.t.Tile?.ToString() ?? "?").Order().ToList();
    var readMelds = melds.Select(m => Describe(m.Meld)).Order().ToList();
    var wantHand = Tile.ParseMany(photo.Value.GetProperty("hand").GetString()!).Select(t => t.ToString()).Order().ToList();
    var wantMelds = photo.Value.GetProperty("melds").EnumerateArray().Select(m => m.GetString()!).Order().ToList();

    // Tiles: every tile of the hand and its melds, matched as a multiset.
    var want = wantHand.Concat(wantMelds.SelectMany(Expand)).ToList();
    var got = readHand.Concat(melds.SelectMany(m => Expand(Describe(m.Meld)))).ToList();
    var left = got.GroupBy(t => t).ToDictionary(g => g.Key, g => g.Count());
    var right = want.Count(t => left.TryGetValue(t, out var n) && n > 0 && (left[t] = n - 1) >= 0);

    var whole = readHand.SequenceEqual(wantHand) && readMelds.SequenceEqual(wantMelds);
    var unsure = tiles.Count(t => t.NeedsReview) + melds.Sum(m => m.Guessed.Count) + (guess is null ? 0 : 1);
    photos++; handsRight += whole ? 1 : 0; tilesRight += right; tilesAll += want.Count; review += unsure;
    Console.WriteLine($"{photo.Name}: {(whole ? "right" : "WRONG")}  tiles {right}/{want.Count}  to review {unsure}"
        + (whole ? "" : $"\n    read  [{string.Join(" ", readHand)}] {string.Join(", ", readMelds)}\n    shows [{string.Join(" ", wantHand)}] {string.Join(", ", wantMelds)}"));
}
Console.WriteLine($"\nHands read right: {handsRight}/{photos} ({100.0 * handsRight / Math.Max(1, photos):0}%)");
Console.WriteLine($"Tiles read right: {tilesRight}/{tilesAll} ({100.0 * tilesRight / Math.Max(1, tilesAll):0.0}%)");
Console.WriteLine($"Tiles marked for review: {review}");

static string Describe(Meld m) => $"{m.Kind.ToString().ToLowerInvariant()} {m.First}{(m.Concealed ? " concealed" : "")}";

static IEnumerable<string> Expand(string meld)
{
    var parts = meld.Split(' ');
    var first = Tile.Parse(parts[1]);
    return parts[0] switch
    {
        "chow" => Enumerable.Range(0, 3).Select(i => Tile.Parse($"{int.Parse(parts[1][..1]) + i}{parts[1][1]}").ToString()),
        "pung" => Enumerable.Repeat(first.ToString(), 3),
        _ => Enumerable.Repeat(first.ToString(), 4),
    };
}
