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

/// <summary>Puts detector output into reading order: rows top to bottom, tiles left to right.</summary>
public static class HandAssembler
{
    public static IReadOnlyList<DetectedTile> Arrange(IReadOnlyList<Detection> detections)
    {
        ArgumentNullException.ThrowIfNull(detections);
        if (detections.Count == 0) return [];

        var heights = detections.Select(d => Math.Min(d.Width, d.Height)).Order().ToList();
        var rowGap = heights[heights.Count / 2] * 0.6; // tiles further apart vertically start a new row

        var rows = new List<List<int>>();
        var rowCenters = new List<double>();
        foreach (var i in Enumerable.Range(0, detections.Count).OrderBy(i => detections[i].CenterY))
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

        var result = new List<DetectedTile>();
        for (var r = 0; r < rows.Count; r++)
        {
            foreach (var i in rows[r].OrderBy(j => detections[j].CenterX))
            {
                var d = detections[i];
                Tile? tile = Tile.TryParse(d.Label, out var t) ? t : null;
                result.Add(new DetectedTile(tile, d.Confidence, d.Width > d.Height * 1.15, r, i));
            }
        }
        return result;
    }
}
