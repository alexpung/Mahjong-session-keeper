using MahjongSessionKeeper.Domain.Rules.ZungJung.Scoring;
using MahjongSessionKeeper.Domain.Sessions;
using MahjongSessionKeeper.Domain.Tiles;

namespace MahjongSessionKeeper.Domain.Recognition;

/// <summary>One box found by the tile detector, in photo pixels.</summary>
/// <param name="Label">Model class name such as "5m", "0p" (red five) or "UNKNOWN".</param>
public sealed record Detection(string Label, double Confidence, double X, double Y, double Width, double Height)
{
    public double CenterX => X + Width / 2;
    public double CenterY => Y + Height / 2;
}

/// <summary>A detected tile placed in reading order.</summary>
/// <param name="Tile">The tile, or null when the model couldn't tell (label "UNKNOWN").</param>
/// <param name="Sideways">Wider than tall: often the claimed tile of an exposed meld.</param>
/// <param name="Row">Zero-based row, top to bottom.</param>
/// <param name="DetectionIndex">Index into the original detection list (for highlighting its box).</param>
public sealed record DetectedTile(Tile? Tile, double Confidence, bool Sideways, int Row, int DetectionIndex)
{
    public const double LowConfidence = 0.5;

    public bool NeedsReview => Tile is null || Confidence < LowConfidence;
}

/// <summary>An exposed meld or kong found in the photo.</summary>
/// <param name="Tiles">Indexes into the arranged tile list.</param>
public sealed record MeldGroup(Meld Meld, IReadOnlyList<int> Tiles)
{
    /// <summary>Tiles (indexes into the arranged tiles) read otherwise than the model did to make the meld, and what they are taken for: to review.</summary>
    public IReadOnlyList<(int Index, Tile Tile)> Guessed { get; init; } = [];
}

/// <summary>
/// Puts detector output into reading order (rows top to bottom, tiles left to right) and finds
/// declared melds: groups of 3 or 4 tiles with one tile turned sideways (the claimed tile).
/// </summary>
public static class HandAssembler
{
    /// <summary>
    /// The label the detector gives a tile lying face down (its back, a solid colour), told from a plain
    /// White Dragon face by its colour. Backs mark the ends of a concealed kong and are not tiles of the hand.
    /// </summary>
    public const string FaceDown = "back";

    /// <summary>A tile is sideways when its width-to-height ratio is this much above its neighbours'.</summary>
    public const double SidewaysRatio = 1.3;

    /// <summary>In a run of three set apart from the hand, the claimed tile's box is this much wider than the others.</summary>
    public const double SetApartSideways = 1.15;

    /// <summary>A horizontal gap larger than this fraction of a tile's width separates groups.</summary>
    public const double GroupGap = 0.35;

    /// <summary>
    /// Tiles of a hand touch (gaps under 0.1 of a tile's width): one this far from its neighbours each
    /// side is laid apart, as players lay the tile they won on.
    /// </summary>
    public const double ApartGap = 0.12;

    /// <summary>Detections below this confidence are dropped...</summary>
    public const double MinConfidence = 0.3;

    /// <summary>
    /// ...unless they lie sideways right next to a confident tile: the model is less sure of
    /// rotated tiles, and the claimed tile of a meld is the one that matters most.
    /// </summary>
    public const double MinSidewaysConfidence = 0.15;

    /// <summary>Tiles in one line of the hand may be this many tile widths apart (melds set apart, a tile the model missed).</summary>
    public const double LineGap = 2.5;

    /// <summary>A second row belongs to the hand when it is laid this close (in tile heights) above or below it.</summary>
    public const double StackedRowGap = 1.2;

    /// <summary>Melds may be set this many tile widths apart from the rest of the hand.</summary>
    public const double MeldGap = 3.0;

    /// <summary>Tiles of one hand are photographed at about the same size: a tile this much bigger or smaller is elsewhere.</summary>
    public const double SizeRatio = 1.5;

    /// <summary>
    /// Places the hand's detections in reading order. <see cref="DetectedTile.DetectionIndex"/> refers to
    /// <paramref name="detections"/>; weak detections that are not kept are left out, and so are tiles
    /// away from the hand (see <see cref="Arrange(IReadOnlyList{Detection}, out IReadOnlyList{int})"/>).
    /// </summary>
    public static IReadOnlyList<DetectedTile> Arrange(IReadOnlyList<Detection> detections) => Arrange(detections, out _);

    /// <summary>
    /// The hand is photographed close up, in the bottom or middle of the photo: a row of tiles whose middle
    /// lies in this top share of it (the far side of the table: discards, the walls, other players' melds)
    /// is never taken as the hand. Melds set above the hand can still reach into it.
    /// </summary>
    public const double FarSide = 1.0 / 3;

    /// <summary>
    /// Places the hand's detections in reading order, leaving out tiles elsewhere on the table.
    /// </summary>
    /// <param name="strays">
    /// Detections that are tiles but not part of the hand: discards and other stray tiles in the photo,
    /// away from the line of tiles that makes up the hand.
    /// </param>
    /// <param name="photoHeight">The photo's height, when known: the hand's row is looked for below its top third (see <see cref="FarSide"/>).</param>
    /// <param name="leaveOut">Detections that are not the hand's, such as the dora indicators (<see cref="FindIndicators"/>).</param>
    public static IReadOnlyList<DetectedTile> Arrange(IReadOnlyList<Detection> detections, out IReadOnlyList<int> strays, double photoHeight = 0,
        IReadOnlyCollection<int>? leaveOut = null)
    {
        ArgumentNullException.ThrowIfNull(detections);
        strays = [];
        if (leaveOut is { Count: > 0 })
        {
            // Read as if those boxes weren't there, keeping the indices of the rest.
            var skip = leaveOut.ToHashSet();
            detections = [.. detections.Select((d, i) => skip.Contains(i) ? d with { Confidence = 0 } : d)];
        }
        var confident = Enumerable.Range(0, detections.Count).Where(i => detections[i].Confidence >= MinConfidence).ToList();
        if (confident.Count == 0) return [];

        var unit = TileUnit(confident.Select(i => detections[i]));
        var rowGap = unit * 0.6; // tiles further apart vertically start a new row

        var kept = confident
            .Concat(Enumerable.Range(0, detections.Count).Where(i =>
                detections[i].Confidence is >= MinSidewaysConfidence and < MinConfidence &&
                IsSidewaysBesideConfident(detections, confident, i, unit, rowGap)))
            .ToList();

        // A sliver of a tile lying over a surer box is a second guess at that tile, not another one.
        kept.RemoveAll(i => kept.Any(j => j != i && detections[j].Confidence > detections[i].Confidence
            && Overlap(detections[i], detections[j]) > 0.5 && detections[i].Width < SliverWidth * Math.Min(detections[j].Width, detections[j].Height)));

        var hand = HandOnly(detections, kept, FarSide * photoHeight);
        strays = kept.Where(i => !hand.Contains(i)).Order().ToList();
        kept = kept.Where(hand.Contains).ToList();

        // A tile the model is unsure of, in line with the hand and not a second box on a tile already
        // found, is a hand tile all the same: kept, and marked for review.
        var keptArea = kept.Count == 0 ? 0 : kept.Select(i => Area(detections[i])).Order().ElementAt(kept.Count / 2);
        // ...and a box much narrower than a tile is a piece of one (the model splits a tile it is unsure of)
        var keptWidth = kept.Count == 0 ? 0 : kept.Select(i => Math.Min(detections[i].Width, detections[i].Height)).Order().ElementAt(kept.Count / 2);
        var unsure = Enumerable.Range(0, detections.Count)
            .Where(i => detections[i].Confidence is >= MinSidewaysConfidence and < MinConfidence && !kept.Contains(i))
            .Where(i => kept.Any(h => Beside(detections[i], detections[h])) && kept.All(k => Overlap(detections[k], detections[i]) <= 0.3)
                && Area(detections[i]) <= UnsureSize * keptArea && detections[i].Width >= SliverWidth * keptWidth)
            .ToList();
        kept.AddRange(unsure);
        unit = TileUnit(kept.Select(i => detections[i]));
        rowGap = unit * 0.6;

        var rows = new List<List<int>>();
        var rowCenters = new List<double>();
        foreach (var i in kept.OrderBy(i => detections[i].CenterY))
        {
            var cy = detections[i].CenterY;
            if (rows.Count == 0 || cy - rowCenters[^1] > rowGap)
            {
                rows.Add([]);
                rowCenters.Add(cy);
            }
            var row = rows[^1];
            row.Add(i);
            rowCenters[^1] = row.Average(j => detections[j].CenterY);
        }

        JoinAddedKongTiles(detections, rows, unit);

        // Face-down tiles count only as the ends of a concealed kong (back, tile, tile, back); others are
        // part of the wall or something else lying on the table.
        var loose = new List<int>();
        foreach (var row in rows)
        {
            row.Sort((a, b) => detections[a].CenterX.CompareTo(detections[b].CenterX));
            var ends = KongEnds(detections, row);
            loose.AddRange(row.Where(i => IsFaceDown(detections[i]) && !ends.Contains(i)));
            row.RemoveAll(loose.Contains);
        }
        rows.RemoveAll(r => r.Count == 0);
        if (loose.Count > 0) strays = strays.Concat(loose).Order().ToList();

        var result = new List<DetectedTile>();
        for (var r = 0; r < rows.Count; r++)
        {
            var ordered = rows[r].OrderBy(j => detections[j].CenterX).ToList();
            for (var k = 0; k < ordered.Count; k++)
            {
                var d = detections[ordered[k]];
                Tile? tile = Tile.TryParse(d.Label, out var t) ? t : null;
                result.Add(new DetectedTile(tile, d.Confidence, IsSideways(detections, ordered, k), r, ordered[k]));
            }
        }
        return result;
    }

    private static bool IsFaceDown(Detection d) => d.Label == FaceDown;

    /// <summary>The face-down tiles in a row (left to right) that close a concealed kong: back, X, X, back.</summary>
    private static HashSet<int> KongEnds(IReadOnlyList<Detection> detections, List<int> row)
    {
        var ends = new HashSet<int>();
        for (var k = 0; k + 3 < row.Count; k++)
        {
            var (a, b, c, d) = (detections[row[k]], detections[row[k + 1]], detections[row[k + 2]], detections[row[k + 3]]);
            if (IsFaceDown(a) && IsFaceDown(d) && !IsFaceDown(b) && b.Label == c.Label &&
                Tile.TryParse(b.Label, out _) && Beside(a, b) && Beside(b, c) && Beside(c, d))
            {
                ends.Add(row[k]);
                ends.Add(row[k + 3]);
            }
        }
        return ends;
    }

    /// <summary>
    /// A kong made by adding a tile to an exposed pung has the added tile lying sideways on the pung's
    /// sideways tile. Seen from the far side it hangs below the row instead of straddling it, and starts
    /// a row of its own: a sideways tile with no neighbour beside it in its row, stacked tight on a
    /// sideways tile of another row, goes into that row.
    /// </summary>
    private static void JoinAddedKongTiles(IReadOnlyList<Detection> detections, List<List<int>> rows, double unit)
    {
        static bool Flat(Detection d) => d.Width > 1.15 * d.Height;
        var moved = new HashSet<int>();
        foreach (var row in rows.ToList())
        {
            foreach (var i in row.ToList())
            {
                if (moved.Contains(i)) continue;
                var d = detections[i];
                if (!Flat(d) || row.Any(j => j != i && Beside(d, detections[j]))) continue;
                bool Under(int j)
                {
                    var o = detections[j];
                    var overlapX = Math.Min(d.X + d.Width, o.X + o.Width) - Math.Max(d.X, o.X);
                    var gapY = Math.Max(d.Y, o.Y) - Math.Min(d.Y + d.Height, o.Y + o.Height);
                    return (Flat(o) || CarriesAddedTile(detections, o)) && overlapX >= 0.5 * Math.Min(d.Width, o.Width) && gapY <= 0.3 * unit;
                }
                // Between two rows it touches (melds stacked tight), the one whose sideways tile it matches: an
                // added tile is the same as the pung's.
                var target = rows
                    .Where(other => other != row && other.Any(Under))
                    .OrderByDescending(other => other.Any(j => Under(j) && detections[j].Label == d.Label))
                    .FirstOrDefault();
                if (target is null) continue;
                row.Remove(i);
                target.Add(i);
                moved.Add(i);
            }
        }
        rows.RemoveAll(r => r.Count == 0);
    }

    /// <summary>A box under this share of a hand tile's area is no tile someone could have meant for the hand.</summary>
    public const double TinyStray = 0.4;

    /// <summary>
    /// The strays worth showing: those about as big as the hand's tiles. Much smaller boxes are tiles far off,
    /// or no tiles at all, such as the letters in a screenshot.
    /// </summary>
    public static IReadOnlyList<int> StraysToShow(IReadOnlyList<Detection> detections, IReadOnlyList<DetectedTile> arranged, IReadOnlyList<int> strays)
    {
        ArgumentNullException.ThrowIfNull(detections);
        ArgumentNullException.ThrowIfNull(arranged);
        ArgumentNullException.ThrowIfNull(strays);
        if (arranged.Count == 0) return strays;
        var handTile = arranged.Select(t => Area(detections[t.DetectionIndex])).Order().ElementAt(arranged.Count / 2);
        return [.. strays.Where(i => Area(detections[i]) >= TinyStray * handTile)];
    }

    /// <summary>
    /// Finds declared melds in an arranged hand: around each sideways tile, an exposed kong
    /// (4 identical), pung (3 identical) or chow (3 in sequence); and a separate group of exactly
    /// 4 identical upright tiles as a concealed kong. Three identical tiles in a row of their own, off the
    /// hand's row, are a declared pung whose turned tile wasn't seen.
    /// </summary>
    public static IReadOnlyList<MeldGroup> FindMelds(IReadOnlyList<Detection> detections, IReadOnlyList<DetectedTile> arranged)
    {
        ArgumentNullException.ThrowIfNull(detections);
        ArgumentNullException.ThrowIfNull(arranged);
        if (arranged.Count == 0) return [];

        var unit = TileUnit(arranged.Select(t => detections[t.DetectionIndex]));
        var groups = Groups(detections, arranged, unit);

        var melds = new List<MeldGroup>();
        var used = new bool[arranged.Count];

        // A concealed kong laid with its ends face down: back, two identical tiles, back.
        foreach (var group in groups)
        {
            for (var k = 0; k + 3 < group.Count; k++)
            {
                var window = group.GetRange(k, 4);
                if (window.Any(i => used[i])) continue;
                var (a, b, c, d) = (arranged[window[0]], arranged[window[1]], arranged[window[2]], arranged[window[3]]);
                if (!IsFaceDown(detections[a.DetectionIndex]) || !IsFaceDown(detections[d.DetectionIndex])) continue;
                if (b.Tile is not { } tile || c.Tile != tile) continue;
                melds.Add(new MeldGroup(Meld.Kong(tile) with { Concealed = true }, window));
                foreach (var i in window) used[i] = true;
            }
        }

        foreach (var group in groups)
        {
            for (var p = 0; p < group.Count; p++)
            {
                if (!arranged[group[p]].Sideways || used[group[p]]) continue;
                var found = FindAround(arranged, group, p, used);
                if (found is null || IsWinningTileTurned(groups, group, p, found)) continue;
                melds.Add(found);
                foreach (var i in found.Tiles) used[i] = true;
            }
        }

        // A meld is a chow, a pung or a kong: a group marked as a meld (a tile sideways) that is none of them,
        // but would be with one tile read otherwise, is that meld with that tile guessed and marked for review.
        // 1z 2p 2p is a 2p pung; 5m 6m 1z a 4m-6m or 5m-7m chow: the 7m when it is one (the tile the model is
        // weakest on; an upside-down sideways 7m reads as a 1z, even surely), else the end the odd tile lies at.
        // Only a group set apart on its own (three or four tiles, a gap each side) is guessed at: in the hand's
        // row, any three tiles beside a sideways box would do, fragments of tiles included.
        var biggest = groups.MaxBy(g => g.Count)!;
        foreach (var group in groups)
        {
            if (group.Count is not (3 or 4) || ReferenceEquals(group, biggest) || group.Any(i => used[i])) continue;
            if (!group.Any(i => arranged[i].Sideways) || group.Any(i => IsFaceDown(detections[arranged[i].DetectionIndex]))) continue;
            if (group.Count == 3 && group.Count(i => arranged[i].Sideways) > 1) continue;
            var sizes = group.Select(i => detections[arranged[i].DetectionIndex]).ToList();
            // tiles, not fragments: a sideways tile's box can be half again an upright one's, a fragment is a quarter
            if (sizes.Max(Area) > 2.5 * sizes.Min(Area)) continue;
            if (GuessMeld(arranged, group) is not { } guessed) continue;
            melds.Add(guessed);
            foreach (var i in guessed.Tiles) used[i] = true;
        }

        // Three identical tiles making up a row of their own, off the hand's row: a pung set out above or
        // below the hand is a declared one, its turned tile not seen (blank White Dragons at a slant lose
        // their shape). Concealed tiles stay in the hand's row.
        var mainRow = arranged.GroupBy(t => t.Row).MaxBy(r => r.Count())!.Key;
        foreach (var row in Enumerable.Range(0, arranged.Count).GroupBy(i => arranged[i].Row))
        {
            var own = row.ToList();
            if (row.Key == mainRow || own.Count != 3 || own.Any(i => used[i] || IsFaceDown(detections[arranged[i].DetectionIndex]))) continue;
            if (TryMeld(own.Select(i => arranged[i].Tile).ToList()) is not { Kind: MeldKind.Pung } pung) continue;
            melds.Add(new MeldGroup(pung, own));
            foreach (var i in own) used[i] = true;
        }

        // A run of three set apart from the hand, one of them a little wider than the other two: its claimed
        // tile, upside down and boxed short of its full width. Its 7m may be misread, as above.
        var handGroup = groups.MaxBy(g => g.Count)!;
        foreach (var group in groups)
        {
            if (group.Count != 3 || ReferenceEquals(group, handGroup) || group.Any(i => used[i])) continue;
            var aspects = group.Select(i => detections[arranged[i].DetectionIndex]).Select(d => d.Width / d.Height).ToList();
            var widest = aspects.IndexOf(aspects.Max());
            if (aspects.Max() < SetApartSideways * aspects.Where((_, k) => k != widest).Max()) continue;
            var tiles = group.Select(i => arranged[i].Tile).ToList();
            var meld = TryMeld(tiles);
            if (meld is null && tiles.Where((_, k) => k != widest).ToList() is [{ } x, { } y] && MissingSeven(x, y) is { } seven)
                meld = Meld.Chow(new[] { x, y, seven }.Min());
            if (meld is not { Kind: MeldKind.Chow }) continue;
            melds.Add(new MeldGroup(meld, group));
            foreach (var i in group) used[i] = true;
        }

        // A set of three set apart in a row with melds, beyond one of them (melds are laid out past the hand),
        // is a meld though no tile of it was seen sideways: its claimed tile boxed short, upside down.
        foreach (var group in groups)
        {
            if (group.Count != 3 || ReferenceEquals(group, handGroup) || group.Any(i => used[i])) continue;
            if (group.Any(i => IsFaceDown(detections[arranged[i].DetectionIndex]))) continue;
            var row = arranged[group[0]].Row;
            var left = group.Min(i => detections[arranged[i].DetectionIndex].X);
            var beyondMeld = melds.Any(m => m.Tiles.All(i => arranged[i].Row == row)
                && m.Tiles.Max(i => detections[arranged[i].DetectionIndex].X) < left);
            if (!beyondMeld) continue;
            var found = TryMeld(group.Select(i => arranged[i].Tile).ToList()) is { Kind: not MeldKind.Kong } exact
                ? new MeldGroup(exact, group)
                : GuessMeld(arranged, group);
            if (found is null) continue;
            melds.Add(found);
            foreach (var i in group) used[i] = true;
        }

        // A separate group of exactly four identical upright tiles: a kong laid out face up.
        // The biggest group is the concealed hand itself, so it is never taken as a kong.
        var hand = groups.MaxBy(g => g.Count)!;
        foreach (var group in groups)
        {
            if (group.Count != 4 || ReferenceEquals(group, hand)) continue;
            if (group.Any(i => used[i] || arranged[i].Sideways)) continue;
            if (TryMeld(group.Select(i => arranged[i].Tile).ToList()) is { Kind: MeldKind.Kong } kong)
            {
                melds.Add(new MeldGroup(kong with { Concealed = true }, group));
                foreach (var i in group) used[i] = true;
            }
        }

        // A concealed kong is often laid with its two end tiles face down, and the model can't see tile backs:
        // what shows is two identical tiles standing alone, with a tile's space each side where the backs lie.
        // Take it as a kong only when the hand needs those two tiles to add up (14 tiles, plus one per kong),
        // so a pair set apart isn't mistaken for one.
        var kongs = melds.Count(m => m.Meld.Kind == MeldKind.Kong);
        if (arranged.Count + 2 == 14 + kongs + 1)
        {
            var candidates = groups
                .Where(g => g.Count == 2 && !ReferenceEquals(g, hand) && g.All(i => !used[i] && !arranged[i].Sideways))
                .Where(g => arranged[g[0]].Tile is { } t && arranged[g[1]].Tile == t)
                .Where(g => SpaceEachSide(detections, arranged, g, unit))
                .ToList();
            if (candidates is [var pair])
                melds.Add(new MeldGroup(Meld.Kong(arranged[pair[0]].Tile!.Value) with { Concealed = true }, pair));
        }

        return melds;
    }

    /// <summary>
    /// The tile laid on its own, apart from the rest of the hand: where players put the tile they won on.
    /// Null unless exactly one kind of tile outside the declared melds stands alone (a gap of
    /// <see cref="ApartGap"/> of a tile's width or more each side of it, or the row's end).
    /// The caller should still check the hand is complete with it, since a tile the model missed
    /// also leaves a gap.
    /// </summary>
    /// <returns>An index into <paramref name="arranged"/>.</returns>
    public static int? SetApartTile(IReadOnlyList<Detection> detections, IReadOnlyList<DetectedTile> arranged, IReadOnlyList<MeldGroup> melds)
    {
        ArgumentNullException.ThrowIfNull(detections);
        ArgumentNullException.ThrowIfNull(arranged);
        ArgumentNullException.ThrowIfNull(melds);
        var inMeld = melds.SelectMany(m => m.Tiles).ToHashSet();
        var rest = Enumerable.Range(0, arranged.Count).Where(i => !inMeld.Contains(i)).ToList();
        if (rest.Count < 2) return null;

        var unit = TileUnit(arranged.Select(t => detections[t.DetectionIndex]));
        var alone = Groups(detections, arranged, unit, ApartGap)
            .Select(g => g.Where(i => !inMeld.Contains(i)).ToList())
            .Where(g => g.Count == 1 && g.Count != rest.Count)
            .Select(g => g[0])
            .Where(i => arranged[i].Tile is not null && !IsFaceDown(detections[arranged[i].DetectionIndex]))
            .ToList();
        // A tile that only looks alone because a meld beside it was taken out isn't set apart: it must
        // stand clear of every tile in its row, melds included.
        alone = alone.Where(i => Clear(i, i - 1) && Clear(i, i + 1)).ToList();
        // Two alone are fine when they are the same tile (the pair waited on, laid apart): either will do.
        return alone.Count > 0 && alone.All(i => arranged[i].Tile == arranged[alone[0]].Tile) ? alone[^1] : null;

        bool Clear(int i, int j)
        {
            if (j < 0 || j >= arranged.Count || arranged[j].Row != arranged[i].Row) return true;
            var a = detections[arranged[i].DetectionIndex];
            var b = detections[arranged[j].DetectionIndex];
            return Math.Max(a.X, b.X) - Math.Min(a.X + a.Width, b.X + b.Width) > ApartGap * unit;
        }
    }

    /// <summary>Runs of tiles in a row with no gap wider than <paramref name="gap"/> of a tile: indexes into <paramref name="arranged"/>.</summary>
    private static List<List<int>> Groups(IReadOnlyList<Detection> detections, IReadOnlyList<DetectedTile> arranged, double unit, double gap = GroupGap)
    {
        var groups = new List<List<int>> { new() { 0 } };
        for (var i = 1; i < arranged.Count; i++)
        {
            var prev = detections[arranged[i - 1].DetectionIndex];
            var cur = detections[arranged[i].DetectionIndex];
            if (arranged[i].Row != arranged[i - 1].Row || cur.X - (prev.X + prev.Width) > gap * unit) groups.Add([]);
            groups[^1].Add(i);
        }
        return groups;
    }

    /// <summary>Room for a tile (a face-down one the model can't see) on each side of a group, or the row's end.</summary>
    private static bool SpaceEachSide(IReadOnlyList<Detection> detections, IReadOnlyList<DetectedTile> arranged, List<int> group, double unit)
    {
        var first = group[0];
        var last = group[^1];
        bool Room(int from, int to) // from: the group's end tile; to: its neighbour in the row, or -1
        {
            if (to < 0 || to >= arranged.Count || arranged[to].Row != arranged[from].Row) return true;
            var a = detections[arranged[from].DetectionIndex];
            var b = detections[arranged[to].DetectionIndex];
            var gap = Math.Max(a.X, b.X) - Math.Min(a.X + a.Width, b.X + b.Width);
            return gap >= 0.9 * unit;
        }
        return Room(first, first - 1) && Room(last, last + 1);
    }

    /// <summary>
    /// Players often turn the tile they won on sideways and lay it tight at the right end of the hand's row:
    /// that tile is the hand's, not a meld's claimed tile. A chow is claimed from the player on the left, and
    /// its claimed tile is laid on the left; a sideways tile on the right is a pung's or kong's, claimed from
    /// the right. So a sideways tile closing the hand's own row (the longest run of tiles) that would only
    /// make a chow with the two tiles before it is the winning tile.
    /// </summary>
    private static bool IsWinningTileTurned(List<List<int>> groups, List<int> group, int p, MeldGroup meld) =>
        ReferenceEquals(group, groups.MaxBy(g => g.Count)) && group.Count >= 5 && p == group.Count - 1
        && meld.Meld.Kind == MeldKind.Chow && meld.Tiles[^1] == group[p];

    private static MeldGroup? FindAround(IReadOnlyList<DetectedTile> arranged, List<int> group, int p, bool[] used)
    {
        foreach (var length in new[] { 4, 3 })
        {
            for (var start = Math.Max(0, p - length + 1); start <= p && start + length <= group.Count; start++)
            {
                var window = group.GetRange(start, length);
                if (window.Any(i => used[i])) continue;
                var meld = TryMeld(window.Select(i => arranged[i].Tile).ToList());
                // Two sideways tiles in three make one meld only when it's a pung (some lay a pung that way);
                // otherwise they are the claimed tiles of two melds side by side.
                if (window.Count(i => arranged[i].Sideways) > 1 && length == 3 && meld?.Kind != MeldKind.Pung) continue;
                if (meld is not null && (length == 4) == (meld.Kind == MeldKind.Kong))
                    return new MeldGroup(meld, window);
            }
        }
        return null;
    }

    /// <summary>
    /// A hand of the right count that isn't a winning hand, but would be with one concealed tile read
    /// otherwise: that tile (an index into <paramref name="arranged"/>) and what it is taken for, to review.
    /// Tried from the tile the model named least surely (an unnamed one first). Null when the hand is
    /// complete, short or over, or no one change completes it. Meld tiles guessed by <see cref="FindMelds"/>
    /// count as guessed.
    /// </summary>
    public static (int Index, Tile Tile)? GuessConcealed(IReadOnlyList<DetectedTile> arranged, IReadOnlyList<MeldGroup> melds)
    {
        ArgumentNullException.ThrowIfNull(arranged);
        ArgumentNullException.ThrowIfNull(melds);
        var inMelds = melds.SelectMany(m => m.Tiles).ToHashSet();
        var concealed = Enumerable.Range(0, arranged.Count).Where(i => !inMelds.Contains(i)).ToList();
        if (concealed.Count != 14 - 3 * melds.Count || concealed.Count(i => arranged[i].Tile is null) > 1) return null;
        var meldList = melds.Select(m => m.Meld).ToList();
        bool Complete(List<Tile> tiles) =>
            ZungJungScorer.IsComplete(new WinningHand(tiles, meldList, tiles[^1], false, Wind.East));
        if (concealed.All(i => arranged[i].Tile is not null) && Complete(concealed.Select(i => arranged[i].Tile!.Value).ToList()))
            return null;

        var held = arranged.Where((_, i) => !inMelds.Contains(i)).Select(t => t.Tile).OfType<Tile>()
            .Concat(meldList.SelectMany(m => m.Tiles)).ToList();
        foreach (var odd in concealed.OrderBy(i => arranged[i].Tile is null ? -1 : arranged[i].Confidence))
        {
            var rest = concealed.Where(i => i != odd).Select(i => arranged[i].Tile).ToList();
            if (rest.Any(t => t is null)) continue;
            foreach (var t in Tile.All)
            {
                if (t == arranged[odd].Tile || held.Count(h => h == t) - (arranged[odd].Tile == t ? 1 : 0) >= 4) continue;
                if (Complete([.. rest.Select(x => x!.Value), t])) return (odd, t);
            }
        }
        return null;
    }

    /// <summary>
    /// The meld a window of tiles makes with one tile read otherwise, or null: the tile changed is the first,
    /// sideways ones then the least sure, whose change makes one.
    /// </summary>
    private static MeldGroup? GuessMeld(IReadOnlyList<DetectedTile> arranged, List<int> window)
    {
        var tiles = window.Select(i => arranged[i].Tile).ToList();
        if (TryMeld(tiles) is not null) return null; // nothing to guess
        var order = Enumerable.Range(0, window.Count)
            .OrderByDescending(k => arranged[window[k]].Sideways)
            .ThenBy(k => arranged[window[k]].Confidence);
        foreach (var odd in order)
        {
            var others = tiles.Where((_, k) => k != odd).ToList();
            if (others.Any(t => t is null)) continue;
            var rest = others.Select(t => t!.Value).Order().ToList();
            Tile? guess = null;
            if (rest.All(t => t == rest[0])) guess = rest[0]; // pung, or kong
            else if (window.Count == 3 && rest[0].IsNumber && rest[1].Suit == rest[0].Suit)
            {
                var (low, high) = (rest[0], rest[1]);
                var ends = new List<Tile>();
                if (high.Index - low.Index == 2) ends.Add(new Tile(low.Index + 1));
                else if (high.Index - low.Index == 1)
                {
                    if (low.Rank > 1) ends.Add(new Tile(low.Index - 1));
                    if (high.Rank < 9) ends.Add(new Tile(high.Index + 1));
                }
                if (ends.Count > 0)
                {
                    // the 7m first; else the end on the odd tile's side of the others
                    var sevens = ends.Where(t => t.ToString() == "7m").ToList();
                    guess = sevens.Count > 0 ? sevens[0]
                        : ends.Count == 1 ? ends[0]
                        : odd == 0 ? ends[0] : odd == window.Count - 1 ? ends[^1] : null;
                }
            }
            if (guess is null) continue;
            var meld = TryMeld(others.Append(guess).ToList());
            if (meld is null) continue;
            return new MeldGroup(meld, window) { Guessed = [(window[odd], guess.Value)] };
        }
        return null;
    }

    /// <summary>7m, when it is what two characters tiles need to make a run (5m 6m, 6m 8m or 8m 9m).</summary>
    private static Tile? MissingSeven(Tile a, Tile b)
    {
        if (!Tile.TryParse("7m", out var seven) || a.Suit != seven.Suit || b.Suit != seven.Suit || a == b) return null;
        var (low, high) = a.Index < b.Index ? (a, b) : (b, a);
        var run = high.Index - low.Index == 1
            ? new[] { low.Index - 1, high.Index + 1 }
            : high.Index - low.Index == 2 ? new[] { low.Index + 1 } : [];
        return run.Contains(seven.Index) ? seven : null;
    }

    private static Meld? TryMeld(IReadOnlyList<Tile?> tiles)
    {
        if (tiles.Any(t => t is null)) return null;
        var sorted = tiles.Select(t => t!.Value).Order().ToList();
        if (sorted.All(t => t == sorted[0]))
            return sorted.Count switch { 3 => Meld.Pung(sorted[0]), 4 => Meld.Kong(sorted[0]), _ => null };
        if (sorted.Count == 3 && sorted[0].IsNumber && sorted[2].Suit == sorted[0].Suit &&
            sorted[1].Index == sorted[0].Index + 1 && sorted[2].Index == sorted[0].Index + 2)
            return Meld.Chow(sorted[0]);
        return null;
    }

    /// <summary>
    /// The hand among the tiles in a photo. Players lay the winning hand out in a row, so the hand is the
    /// longest straight line of tiles side by side at about the same size. Discards and the walls are
    /// heaped or in short rows: a heap packs tiles together, but not into one long line. Melds set a
    /// little apart, beside the hand or stacked above or below it, belong to it too.
    /// </summary>
    /// <summary>
    /// Dora indicators laid out apart from the hand, for riichi: two tiles side by side (the left one the dora
    /// indicator, the right one the ura-dora indicator), or two rows of one to five tiles, one above the other
    /// (the top row dora indicators, the bottom row ura-dora). A hand won without riichi has no ura-dora: its
    /// indicators are one tile, or one row of them, all dora (two side by side are still returned as one of each:
    /// the caller knows whether riichi was declared, see <see cref="InOneRow"/>). The group stands on its own: upright tiles of the
    /// hand's size, touching each other and at least <see cref="IndicatorApart"/> tile lengths from every other
    /// tile. Nothing is found when no such group, or more than one, is in the photo, when there is no hand beside it, or
    /// when other tiles lie about (discards or walls: a photo of the whole table).
    /// </summary>
    /// <returns>Detection indices of the dora and ura-dora indicators, left to right; empty when none were found.</returns>
    public static (IReadOnlyList<int> Dora, IReadOnlyList<int> Ura) FindIndicators(IReadOnlyList<Detection> detections, double photoHeight = 0)
    {
        ArgumentNullException.ThrowIfNull(detections);
        var hand = Arrange(detections, out var strays, photoHeight).Select(t => t.DetectionIndex).ToList();
        var tiles = hand.Concat(strays).Distinct().ToList();
        if (hand.Count == 0) return ([], []);
        var handSize = hand.Select(i => Long(detections[i])).Order().ElementAt(hand.Count / 2);

        // Groups of touching tiles.
        var groups = new List<List<int>>();
        foreach (var i in tiles)
        {
            var touching = groups.Where(g => g.Any(j => Apart(detections[i], detections[j]) <= IndicatorTouch)).ToList();
            var merged = touching.SelectMany(g => g).Append(i).ToList();
            groups.RemoveAll(touching.Contains);
            groups.Add(merged);
        }

        var found = new List<(List<int> Dora, List<int> Ura)>();
        var doraOnly = new List<List<int>>();
        foreach (var g in groups)
        {
            if (g.Count > 10 || g.Any(i => IsFaceDown(detections[i]) || Aspect(detections[i]) > 1.0
                || detections[i].Confidence < MinConfidence || !Tile.TryParse(detections[i].Label, out _))) continue;
            if (g.Any(i => Math.Abs(Long(detections[i]) - handSize) > (SizeRatio - 1) * handSize)) continue;
            // the rest of the hand is still a hand without it
            if (hand.Count(i => !g.Contains(i)) < IndicatorHandTiles) continue;
            // a close-up of the hand: with discards or walls about, two tiles apart are as likely theirs
            if (strays.Count(i => !g.Contains(i)) > IndicatorOtherTiles) continue;
            if (!tiles.Where(j => !g.Contains(j)).All(j => g.All(i => Apart(detections[i], detections[j]) >= IndicatorApart))) continue;

            var rows = g.GroupBy(i => g.Count(j => detections[j].CenterY < detections[i].CenterY - 0.5 * Long(detections[i])) > 0 ? 1 : 0)
                .OrderBy(r => r.Key).Select(r => r.OrderBy(i => detections[i].CenterX).ToList()).ToList();
            if (rows.Count == 1 && rows[0].Count == 2 && Beside(detections[rows[0][0]], detections[rows[0][1]]))
                found.Add(([rows[0][0]], [rows[0][1]]));
            else if (rows.Count == 2 && rows[0].Count == rows[1].Count && rows[0].Count <= 5
                && rows[0].Zip(rows[1]).All(p => Stacked(detections[p.First], detections[p.Second])))
                found.Add((rows[0], rows[1]));
            else if (rows.Count == 1 && g.Count <= 5 && IsDoraRow(detections, rows[0], hand, photoHeight))
                doraOnly.Add(rows[0]);
        }
        if (found.Count == 0 && doraOnly.Count == 1) return (doraOnly[0], []);
        return found.Count == 1 ? (found[0].Dora, found[0].Ura) : ([], []);
    }

    /// <summary>
    /// One tile, or a row of three to five, apart from the hand is taken for dora indicators only when it can be
    /// nothing else: off the hand's rows, and the hand has its full count without it (13 tiles, or 14 with the
    /// winning one; a kong counts as three), so it is no meld and no tile of the hand laid aside. With 13, one
    /// tile that completes the hand is the winning tile.
    /// </summary>
    private static bool IsDoraRow(IReadOnlyList<Detection> detections, List<int> row, List<int> hand, double photoHeight)
    {
        // cut off by the photo's edge: the wall or a discard, not something laid out to be read
        if (row.Any(i => detections[i].X < 1 || detections[i].Y < 1)) return false;
        if (row.Zip(row.Skip(1)).Any(p => !Beside(detections[p.First], detections[p.Second]))) return false;
        if (row.Any(i => hand.Any(h => !row.Contains(h) &&
            Math.Abs(detections[h].CenterY - detections[i].CenterY) < 0.5 * Long(detections[i])))) return false;

        var (count, concealed, melds) = Without(detections, row, photoHeight);
        if (count == 14) return true;
        if (count != 13) return false;
        if (row.Count > 1 || concealed.Any(t => t is null)) return row.Count > 1;
        var last = Tile.Parse(detections[row[0]].Label);
        return !Completes(concealed, melds, last);
    }

    /// <summary>
    /// Three-player riichi: the Norths set aside as dora, laid in line with the hand or its melds but clear of the other
    /// tiles. They count as set aside only when the hand is whole without them (13 tiles, or 14 with the winning one; a kong
    /// counts as three). With 13, a North on its own that completes the hand is the winning tile instead. A North off the
    /// hand's rows is left to <see cref="FindIndicators"/>, and a pung with a tile turned sideways is a meld.
    /// </summary>
    /// <returns>Detection indices, left to right.</returns>
    public static IReadOnlyList<int> FindNorthsSetAside(IReadOnlyList<Detection> detections, double photoHeight = 0)
    {
        ArgumentNullException.ThrowIfNull(detections);
        var north = Tile.Wind(4);
        var hand = Arrange(detections, out var strays, photoHeight).Select(t => t.DetectionIndex).ToList();
        var tiles = hand.Concat(strays).Distinct().ToList();
        var groups = new List<List<int>>();
        foreach (var i in tiles.Where(i => detections[i].Label == north.ToString() && detections[i].Confidence >= MinConfidence))
        {
            var touching = groups.Where(g => g.Any(j => Apart(detections[i], detections[j]) <= NorthApart)).ToList();
            var merged = touching.SelectMany(g => g).Append(i).ToList();
            groups.RemoveAll(touching.Contains);
            groups.Add(merged);
        }
        groups.RemoveAll(g => (g.Count > 2 && g.Any(i => Aspect(detections[i]) > 1.0))
            || tiles.Any(j => !g.Contains(j) && g.Any(i => Apart(detections[i], detections[j]) <= NorthApart)));
        var others = hand.Where(i => !groups.Any(g => g.Contains(i))).ToList();
        groups.RemoveAll(g => !g.Any(i => others.Any(h => Math.Abs(detections[h].CenterY - detections[i].CenterY) < 0.5 * Long(detections[i]))));
        var norths = groups.SelectMany(g => g).ToList();
        if (norths.Count is 0 or > 4) return [];

        var (count, concealed, melds) = Without(detections, norths, photoHeight);
        if (count is not (13 or 14)) return [];
        if (count == 13 && groups.FirstOrDefault(g => g.Count == 1) is { } alone && Completes(concealed, melds, north)) norths.Remove(alone[0]);
        return [.. norths.OrderBy(i => detections[i].CenterX)];
    }

    /// <summary>The hand when some tiles are left out of it, and its count with every meld as three.</summary>
    private static (int Count, List<Tile?> Concealed, List<Meld> Melds) Without(IReadOnlyList<Detection> detections, List<int> leaveOut, double photoHeight)
    {
        var rest = Arrange(detections, out _, photoHeight, leaveOut);
        var melds = FindMelds(detections, rest);
        var inMelds = melds.SelectMany(m => m.Tiles).ToHashSet();
        var concealed = rest.Where((_, i) => !inMelds.Contains(i)).Select(t => t.Tile).ToList();
        return (concealed.Count + 3 * melds.Count, concealed, [.. melds.Select(m => m.Meld)]);
    }

    private static bool Completes(List<Tile?> concealed, List<Meld> melds, Tile last) => concealed.All(t => t is not null)
        && ZungJungScorer.IsComplete(new WinningHand([.. concealed.Select(t => t!.Value), last], melds, last, false, Wind.East));

    /// <summary>Norths set aside are more than this share of a tile length from the other tiles.</summary>
    private const double NorthApart = 0.2;

    /// <summary>Two tiles lie side by side, not one above the other.</summary>
    public static bool InOneRow(Detection a, Detection b)
    {
        ArgumentNullException.ThrowIfNull(a);
        ArgumentNullException.ThrowIfNull(b);
        return Beside(a, b);
    }

    /// <summary>Tiles of the indicators' group touch: gaps under this share of a tile length.</summary>
    public const double IndicatorTouch = 0.3;

    /// <summary>The indicators are laid at least this many tile lengths from any other tile.</summary>
    public const double IndicatorApart = 0.5;

    /// <summary>A hand left beside the indicators has at least this many tiles (a ready hand with four melds aside).</summary>
    private const int IndicatorHandTiles = 8;

    /// <summary>At most this many other tiles may lie about the photo, away from the hand and the indicators.</summary>
    private const int IndicatorOtherTiles = 2;

    private static HashSet<int> HandOnly(IReadOnlyList<Detection> detections, List<int> kept, double farEdge = 0)
    {
        // Each tile links to the nearest tile to its right in line with it, and each tile takes one link
        // from its left (the closest): lines, never heaps.
        var byX = kept.OrderBy(i => detections[i].CenterX).ToList();
        var links = new List<(int From, int To, double Cost)>();
        foreach (var i in byX)
        {
            var next = byX
                .Where(j => detections[j].CenterX > detections[i].CenterX && Beside(detections[i], detections[j]))
                .Select(j => (To: j, Cost: LinkCost(detections[i], detections[j])))
                .OrderBy(c => c.Cost)
                .FirstOrDefault((To: -1, Cost: 0));
            if (next.To >= 0) links.Add((i, next.To, next.Cost));
        }
        var right = new Dictionary<int, int>();
        var hasLeft = new HashSet<int>();
        foreach (var (from, to, _) in links.OrderBy(l => l.Cost))
        {
            if (hasLeft.Contains(to)) continue;
            right[from] = to;
            hasLeft.Add(to);
        }
        var lines = byX.Where(i => !hasLeft.Contains(i)).Select(start =>
        {
            var line = new List<int> { start };
            while (right.TryGetValue(line[^1], out var next)) line.Add(next);
            return line;
        }).ToList();

        // Start from the longest line; between equals, the one with bigger tiles: the hand is what the photo
        // is of. A line in the heap of the wall or the discards grows past any hand once its neighbours join
        // (a hand is 18 tiles at most, four kongs), so the next line is tried. A line on the far side of the
        // table (top of the photo) is never the hand, unless nothing else is there.
        var near = lines.Where(l => l.Average(i => detections[i].CenterY) >= farEdge).ToList();
        var seeds = (near.Count > 0 ? near : lines)
            .OrderByDescending(l => l.Count)
            // a concealed hand stands upright: between lines of a length, one with no tile sideways or face
            // down (a meld's marks) is the hand
            .ThenBy(l => Enumerable.Range(0, l.Count).Any(k => IsSideways(detections, l, k) || IsFaceDown(detections[l[k]])))
            .ThenByDescending(l => l.Average(i => detections[i].Width * detections[i].Height))
            .ToList();
        HashSet<int>? first = null;
        foreach (var seed in seeds)
        {
            var hand = Grow(detections, lines, seed);
            if (hand.Count <= MaxHandTiles) return Complete(detections, lines, hand);
            first ??= hand;
        }
        return first ?? [];
    }

    /// <summary>An unsure box narrower than this share of the hand's usual tile width is a piece of a tile, not one.</summary>
    public const double SliverWidth = 0.7;

    /// <summary>An unsure box this many times the hand's usual tile area is a guess spread over the table, not a tile.</summary>
    public const double UnsureSize = 1.5;

    private const int MaxHandTiles = 18;
    private const int MinHandTiles = 14;

    /// <summary>
    /// How far off a short line may lie and still be taken into a hand short of tiles: in tile lengths, the
    /// gap between the nearest two boxes.
    /// </summary>
    public const double CompleteReach = 1.5;

    /// <summary>
    /// A hand is 14 tiles at least: one that came out short left part of itself behind, a meld set further
    /// off than <see cref="Grow"/> takes (a pung a little apart, its tiles boxed at odd sizes). The nearest
    /// short lines marked as melds and standing on their own are taken in until it is whole, while within
    /// <see cref="CompleteReach"/> and 18 tiles.
    /// </summary>
    private static HashSet<int> Complete(IReadOnlyList<Detection> detections, List<List<int>> lines, HashSet<int> hand)
    {
        while (hand.Count < MinHandTiles)
        {
            var next = lines
                .Where(l => !hand.Contains(l[0]) && l.Count <= 4 && hand.Count + l.Count <= MaxHandTiles && !l.All(i => IsFaceDown(detections[i])))
                // a meld, marked by a tile turned sideways or face down (discards lie upright)...
                // (in the line, or a hand tile level with it: its claimed tile, boxed at another size)...
                .Where(l => Enumerable.Range(0, l.Count).Any(k => IsSideways(detections, l, k) || IsFaceDown(detections[l[k]]))
                    || hand.Any(h => (Aspect(detections[h]) > 1.15 || IsFaceDown(detections[h])) && l.Any(i =>
                        Math.Abs(detections[i].CenterY - detections[h].CenterY) <= 0.5 * Long(detections[i]) && Apart(detections[i], detections[h]) <= 0.5)))
                // ...on its own: a line in a heap has other tiles about it (other melds aside: they are laid together)
                .Where(l => lines.Where(o => o != l && !hand.Contains(o[0]) && !IsMeldLine(detections, o)).SelectMany(o => o)
                    .All(j => l.All(i => Apart(detections[i], detections[j]) > CompleteReach)))
                // tiles of a hand tile's size, not fragments
                .Where(l => l.All(i => hand.Any(h => SameSize(detections[i], detections[h]))))
                .Select(l => (Line: l, Reach: l.Min(i => hand.Min(h => Apart(detections[i], detections[h])))))
                .OrderBy(c => c.Reach)
                .FirstOrDefault();
            if (next.Line is null || next.Reach > MeldReach) break;
            hand.UnionWith(next.Line);
        }
        return hand;
    }

    private static double Aspect(Detection d) => d.Width / d.Height;

    /// <summary>A short line marked as a meld: three or four tiles, one of them sideways or face down.</summary>
    private static bool IsMeldLine(IReadOnlyList<Detection> detections, List<int> line) =>
        line.Count is 3 or 4 && Enumerable.Range(0, line.Count).Any(k => IsSideways(detections, line, k) || IsFaceDown(detections[line[k]]));

    /// <summary>How far off (in tile lengths) a meld may be laid from a hand short of tiles and still be taken in.</summary>
    public const double MeldReach = 3.0;

    /// <summary>The gap between two boxes, across or up and down, in tile lengths.</summary>
    private static double Apart(Detection a, Detection b)
    {
        var dx = Math.Max(0, Math.Max(a.X, b.X) - Math.Min(a.X + a.Width, b.X + b.Width));
        var dy = Math.Max(0, Math.Max(a.Y, b.Y) - Math.Min(a.Y + a.Height, b.Y + b.Height));
        return Math.Max(dx, dy) / Math.Min(Long(a), Long(b));
    }

    // Melds set to one side of the hand or stacked against it: lines next to the hand, or melds tight above
    // or below it.
    private static HashSet<int> Grow(IReadOnlyList<Detection> detections, List<List<int>> lines, List<int> seed)
    {
        var hand = Grow(detections, lines, seed.ToHashSet(), strict: true);
        return hand.Count < MinHandTiles ? Grow(detections, lines, hand, strict: false) : hand;
    }

    private static HashSet<int> Grow(IReadOnlyList<Detection> detections, List<List<int>> lines, HashSet<int> hand, bool strict)
    {
        var added = true;
        while (added)
        {
            added = false;
            foreach (var line in lines.Where(l => !hand.Contains(l[0])))
            {
                // Tiles all face down are the wall behind the hand, not a meld: a concealed kong shows two faces.
                if (line.All(i => IsFaceDown(detections[i]))) continue;
                // A meld stacked against the hand is a kong at most, and a longer row of melds has a sideways
                // tile in each, or a concealed kong's two backs: discards are laid in longer rows, upright.
                var marks = Enumerable.Range(0, line.Count).Count(k => IsSideways(detections, line, k))
                    + (line.Count(i => IsFaceDown(detections[i])) + 1) / 2; // one back seen of a kong's two will do
                // (one or two tiles stacked against a hand already whole are a meld only when marked: a pung or
                // kong shows three, so they are heap tiles behind it)
                var stacks = (line.Count <= 4 || marks * 4 >= line.Count) && (line.Count >= 3 || marks > 0 || !strict);
                if (!line.Any(i => hand.Any(h => NextTo(detections[i], detections[h]) || (stacks && Stacked(detections[i], detections[h])))) &&
                    !(line.Count == 1 && BesideRows(detections[line[0]], hand.Select(h => detections[h]).ToList()))) continue;
                hand.UnionWith(line);
                added = true;
            }
        }
        return hand;
    }

    /// <summary>How far apart two tiles in a line are: the gap between them, and any step up or down, in tile widths.</summary>
    private static double LinkCost(Detection a, Detection b)
    {
        var width = Math.Min(Math.Min(a.Width, a.Height), Math.Min(b.Width, b.Height));
        var gap = Math.Max(0, Math.Max(a.X, b.X) - Math.Min(a.X + a.Width, b.X + b.Width));
        return (gap + 2 * Math.Abs(a.CenterY - b.CenterY)) / width;
    }

    /// <summary>The long side of a box: an upright tile's height, a sideways tile's width.</summary>
    private static double Long(Detection d) => Math.Max(d.Width, d.Height);

    private static bool SameSize(Detection a, Detection b) =>
        Math.Max(Long(a), Long(b)) <= SizeRatio * Math.Min(Long(a), Long(b)) &&
        // and about as much of it: a sideways tile covers what an upright one does, a sliver doesn't
        Math.Max(Area(a), Area(b)) <= SizeRatio * SizeRatio * Math.Min(Area(a), Area(b));

    private static double Area(Detection d) => d.Width * d.Height;

    /// <summary>Next to each other in a line: level, of a size, and close enough sideways.</summary>
    private static bool Beside(Detection a, Detection b)
    {
        if (!SameSize(a, b)) return false;
        var size = Math.Min(Long(a), Long(b));
        // Level: a sideways tile lies a little lower than its upright neighbours, and an angled
        // photo tilts the row, but the next row of a heap is further off.
        if (Math.Abs(a.CenterY - b.CenterY) > 0.4 * size) return false;
        var gap = Math.Max(a.X, b.X) - Math.Min(a.X + a.Width, b.X + b.Width);
        var width = Math.Min(Math.Min(a.Width, a.Height), Math.Min(b.Width, b.Height));
        return gap <= LineGap * width;
    }

    /// <summary>Beside each other at overlapping heights, close enough sideways, though maybe not level.</summary>
    private static bool NextTo(Detection a, Detection b)
    {
        if (!SameSize(a, b)) return false;
        var overlapY = Math.Min(a.Y + a.Height, b.Y + b.Height) - Math.Max(a.Y, b.Y);
        if (overlapY < 0.3 * Math.Min(a.Height, b.Height)) return false;
        var gap = Math.Max(a.X, b.X) - Math.Min(a.X + a.Width, b.X + b.Width);
        // In upright tiles' widths: a sideways tile's short side is shorter than an upright tile is wide.
        var width = Math.Max(Math.Min(a.Width, a.Height), Math.Min(b.Width, b.Height));
        return gap <= MeldGap * width;
    }

    /// <summary>
    /// A lone tile set a little apart from a hand laid in two rows (the winning tile, say), level with
    /// neither row but within the rows' height: as close as a meld set apart may be to the nearest tile.
    /// </summary>
    private static bool BesideRows(Detection d, List<Detection> hand)
    {
        if (hand.Count < 2 || d.CenterY < hand.Min(h => h.Y) || d.CenterY > hand.Max(h => h.Y + h.Height)) return false;
        return hand.Any(h =>
        {
            if (!SameSize(d, h)) return false;
            var gap = Math.Max(d.X, h.X) - Math.Min(d.X + d.Width, h.X + h.Width);
            var width = Math.Max(Math.Min(d.Width, d.Height), Math.Min(h.Width, h.Height));
            return gap <= MeldGap * width && Math.Abs(d.CenterY - h.CenterY) <= Long(d) + Long(h);
        });
    }

    /// <summary>One right above the other, with little or no space between.</summary>
    private static bool Stacked(Detection a, Detection b)
    {
        if (!SameSize(a, b)) return false;
        var overlapX = Math.Min(a.X + a.Width, b.X + b.Width) - Math.Max(a.X, b.X);
        if (overlapX <= 0) return false;
        var gap = Math.Max(a.Y, b.Y) - Math.Min(a.Y + a.Height, b.Y + b.Height);
        return gap <= StackedRowGap * Math.Min(Long(a), Long(b));
    }

    /// <summary>Typical tile width: the median short side of the boxes.</summary>
    private static double TileUnit(IEnumerable<Detection> detections)
    {
        var sides = detections.Select(d => Math.Min(d.Width, d.Height)).Order().ToList();
        return sides[sides.Count / 2];
    }

    /// <summary>
    /// A weak detection is worth keeping when it is clearly wider than the confident tiles in its
    /// row and touches one of them, as the claimed tile of a meld does.
    /// </summary>
    private static bool IsSidewaysBesideConfident(IReadOnlyList<Detection> detections, List<int> confident, int i, double unit, double rowGap)
    {
        var d = detections[i];
        var row = confident.Where(j => Math.Abs(detections[j].CenterY - d.CenterY) <= rowGap).ToList();
        if (row.Count < 3) return false; // a meld is photographed with the hand, so its row has tiles

        // A tile lying sideways is about as tall as an upright tile is wide and wider than one:
        // tiny boxes (fragments of other tiles) don't qualify.
        static double Median(IEnumerable<double> values) { var v = values.Order().ToList(); return v[v.Count / 2]; }
        if (d.Height < 0.5 * Median(row.Select(j => detections[j].Height)) ||
            d.Width < 0.9 * Median(row.Select(j => detections[j].Width)))
            return false;

        // Overlapping a confident tile means it's a duplicate or a fragment, not another tile.
        if (row.Any(j => Overlap(detections[j], d) > 0.3)) return false;

        var touches = row.Any(j =>
        {
            var o = detections[j];
            var gap = Math.Max(o.X, d.X) - Math.Min(o.X + o.Width, d.X + d.Width);
            return gap <= GroupGap * unit;
        });
        if (!touches) return false;

        var aspects = row.Select(j => detections[j].Width / detections[j].Height).Order().ToList();
        return d.Width / d.Height >= aspects[aspects.Count / 2] * SidewaysRatio;
    }

    /// <summary>The share of the smaller box covered by the other.</summary>
    private static double Overlap(Detection a, Detection b)
    {
        var w = Math.Min(a.X + a.Width, b.X + b.Width) - Math.Max(a.X, b.X);
        var h = Math.Min(a.Y + a.Height, b.Y + b.Height) - Math.Max(a.Y, b.Y);
        if (w <= 0 || h <= 0) return 0;
        return w * h / Math.Min(a.Width * a.Height, b.Width * b.Height);
    }

    /// <summary>
    /// Compares a tile's width/height with up to three neighbours on each side in its row, so
    /// perspective (tiles near the edge of a photo look wider) doesn't count as sideways.
    /// </summary>
    /// <summary>
    /// Under the tile added to a pung to make a kong: a box that a clearly sideways tile lies right on, over
    /// most of its width. Only a sideways tile carries one, though its box, partly hidden, can look square.
    /// </summary>
    private static bool CarriesAddedTile(IReadOnlyList<Detection> detections, Detection d) =>
        d.Width >= d.Height && detections.Any(o =>
            !ReferenceEquals(o, d) && o.Confidence >= MinConfidence && o.Width > 1.3 * o.Height && o.CenterY < d.CenterY &&
            Math.Min(d.X + d.Width, o.X + o.Width) - Math.Max(d.X, o.X) >= 0.6 * Math.Min(d.Width, o.Width) &&
            Math.Max(d.Y, o.Y) - Math.Min(d.Y + d.Height, o.Y + o.Height) <= 0.2 * d.Height);

    private static bool IsSideways(IReadOnlyList<Detection> detections, List<int> row, int k)
    {
        static double Aspect(Detection d) => d.Width / d.Height;

        var neighbours = Enumerable.Range(Math.Max(0, k - 3), Math.Min(row.Count, k + 4) - Math.Max(0, k - 3))
            .Where(j => j != k)
            .Select(j => Aspect(detections[row[j]]))
            .Order()
            .ToList();
        var own = Aspect(detections[row[k]]);
        if (CarriesAddedTile(detections, detections[row[k]])) return true;
        if (neighbours.Count < 2) return own > 1.15; // too few tiles to compare: wider than tall
        var typical = neighbours[neighbours.Count / 2];
        return own >= typical * SidewaysRatio;
    }
}
